using System.Net.Http;
using System.Threading.Channels;
using System.Windows.Threading;
using OtpBridge.Core;
using OtpBridge.Ingress;
using OtpBridge.Notifications;
using OtpBridge.Updates;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace OtpBridge.App;

public partial class App : System.Windows.Application
{
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly object _historyGate = new();
    private readonly List<string> _history = [];
    private readonly ConfigStore _configStore = new();
    private readonly HttpClient _updateHttpClient = new() { Timeout = Timeout.InfiniteTimeSpan };

    private Mutex? _mutex;
    private WinForms.NotifyIcon? _trayIcon;
    private Drawing.Icon? _trayIconImage;
    private WinForms.ToolStripMenuItem? _pauseMenuItem;
    private SettingsWindow? _settingsWindow;
    private UpdateWindow? _updateWindow;
    private UpdateChecker? _updateChecker;
    private DispatcherTimer? _autoUpdateTimer;
    private string? _knownUpdateVersion;
    private Channel<InboundEnvelope>? _channel;
    private Task? _pipelineTask;
    private ClipboardService? _clipboard;
    private AppNotificationService? _notifications;
    private LanIngress? _lanIngress;
    private RelayIngress? _relayIngress;
    private DispatcherTimer? _pauseTimer;
    private AppConfig _config = AppConfig.CreateDefault();
    private DateTimeOffset _pausedUntil;
    private string _lanStatus = "未启用";
    private string _relayStatus = "未启用";
    private string _notificationStatus = "未注册";
    private bool _isExiting;

    public AppConfig CurrentConfig => _config.Clone();

    public bool IsExiting => _isExiting;

    public string LanStatus => _lanStatus;

    public string RelayStatus => _relayStatus;

    public string NotificationStatus => _notificationStatus;

    public DateTimeOffset PausedUntil => _pausedUntil;

    public UpdateChecker UpdateChecker => _updateChecker ??= new UpdateChecker(_updateHttpClient);

    public string? KnownUpdateVersion => _knownUpdateVersion;

    public event EventHandler? HistoryChanged;

    public event EventHandler? StatusChanged;

    protected override async void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, @"Local\OtpBridge.SingleInstance", out var createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "OtpBridge 已在运行，请在系统托盘中查看。",
                "OtpBridge",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            Shutdown();
            return;
        }

        try
        {
            var firstRun = !_configStore.Exists;
            _config = _configStore.Load();

            InitializeTray();
            InitializePipeline();
            await ApplyConfigCoreAsync(_config, persist: false, showErrors: false).ConfigureAwait(true);

            if (e.Args.Any(argument => string.Equals(argument, "--test-notification", StringComparison.OrdinalIgnoreCase)))
            {
                var testTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                testTimer.Tick += (_, _) =>
                {
                    testTimer.Stop();
                    ShowTestNotification();
                };
                testTimer.Start();
            }

            if (firstRun ||
                e.Args.Any(argument => string.Equals(argument, "--show-settings", StringComparison.OrdinalIgnoreCase)))
            {
                if (firstRun)
                {
                    _configStore.Save(_config);
                    StartupManager.SetEnabled(_config.StartWithWindows);
                }

                ShowSettings();
            }

            if (e.Args.Any(argument => string.Equals(argument, "--show-update", StringComparison.OrdinalIgnoreCase)))
            {
                ShowUpdateWindow();
            }

            if (_config.AutoCheckUpdates)
            {
                _autoUpdateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                _autoUpdateTimer.Tick += async (_, _) =>
                {
                    _autoUpdateTimer?.Stop();
                    await RunBackgroundUpdateCheckAsync().ConfigureAwait(true);
                };
                _autoUpdateTimer.Start();
            }
        }
        catch (Exception exception)
        {
            DiagnosticLog.Write($"Startup failed: {exception}");
            System.Windows.MessageBox.Show(
                $"OtpBridge 启动失败：{exception.Message}",
                "OtpBridge",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
            ExitApp();
        }
    }

    public IReadOnlyList<string> GetHistory()
    {
        lock (_historyGate)
        {
            return _history.ToArray();
        }
    }

    public void ShowSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(this);
        }

        _settingsWindow.LoadFromConfig(CurrentConfig);
        if (!_settingsWindow.IsVisible)
        {
            _settingsWindow.Show();
        }

        if (_settingsWindow.WindowState == System.Windows.WindowState.Minimized)
        {
            _settingsWindow.WindowState = System.Windows.WindowState.Normal;
        }

        _settingsWindow.Activate();
    }

    public void ShowUpdateWindow()
    {
        if (_updateWindow is null)
        {
            _updateWindow = new UpdateWindow(this);
            _updateWindow.Closed += (_, _) => _updateWindow = null;
        }

        if (!_updateWindow.IsVisible)
        {
            _updateWindow.Show();
        }

        if (_updateWindow.WindowState == System.Windows.WindowState.Minimized)
        {
            _updateWindow.WindowState = System.Windows.WindowState.Normal;
        }

        _updateWindow.Activate();
    }

    public void ReportUpdateCheckResult(UpdateCheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var latest = result.IsUpdateAvailable ? result.LatestVersion?.ToString() : null;
        if (string.Equals(_knownUpdateVersion, latest, StringComparison.Ordinal))
        {
            return;
        }

        _knownUpdateVersion = latest;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task RunBackgroundUpdateCheckAsync()
    {
        try
        {
            var result = await UpdateChecker.CheckAsync(AppVersion.Current, _lifetimeCts.Token).ConfigureAwait(true);
            if (_isExiting)
            {
                return;
            }

            DiagnosticLog.Write($"Background update check: {result.Status}" +
                (result.LatestVersion is null ? string.Empty : $" latest={result.LatestVersion}"));
            ReportUpdateCheckResult(result);

            if (result.IsUpdateAvailable && result.LatestVersion is not null)
            {
                _trayIcon?.ShowBalloonTip(
                    6000,
                    "发现新版本",
                    $"OtpBridge v{result.LatestVersion} 已发布，点击查看更新。",
                    WinForms.ToolTipIcon.Info);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            DiagnosticLog.Write($"Background update check failed: {exception.Message}");
        }
    }

    public async Task ApplyConfigAsync(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        await ApplyConfigCoreAsync(config, persist: true, showErrors: true).ConfigureAwait(true);
    }

    public void ShowTestNotification()
    {
        if (_notifications is null)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        var envelope = new InboundEnvelope
        {
            Text = "【测试】验证码 482913，5分钟内有效，请勿泄露。",
            Sender = "Test",
            SentAt = now,
            ReceivedAt = now,
            Source = IngressSource.Lan
        };
        var processed = new ProcessedSms(
            ProcessedKind.HighConfidence,
            envelope,
            OtpParser.Parse(envelope.Text),
            now);

        try
        {
            DiagnosticLog.Write("ShowTestNotification: calling AppNotificationService.Show");
            _notifications.Show(processed);
            DiagnosticLog.Write("ShowTestNotification: Show returned without exception");
        }
        catch (Exception exception)
        {
            DiagnosticLog.Write($"ShowTestNotification failed: {exception}");
            System.Windows.MessageBox.Show(
                $"发送测试通知失败：{exception.Message}",
                "OtpBridge",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
        }
    }

    public void ExitApp()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        _ = ExitAsync();
    }

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        _lifetimeCts.Cancel();
        _pauseTimer?.Stop();
        _autoUpdateTimer?.Stop();
        _notifications?.Dispose();
        _clipboard?.Dispose();
        _trayIcon?.Dispose();
        _trayIconImage?.Dispose();
        _trayIconImage = null;
        _updateHttpClient.Dispose();
        base.OnExit(e);
    }

    private static Drawing.Icon LoadAppIcon()
    {
        try
        {
            var executablePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(executablePath))
            {
                var icon = Drawing.Icon.ExtractAssociatedIcon(executablePath);
                if (icon is not null)
                {
                    return icon;
                }
            }
        }
        catch
        {
        }

        return (Drawing.Icon)Drawing.SystemIcons.Application.Clone();
    }

    private void InitializeTray()
    {
        _trayIconImage = LoadAppIcon();
        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = _trayIconImage,
            Text = "OtpBridge",
            Visible = true
        };

        var menu = new WinForms.ContextMenuStrip();
        var settingsItem = new WinForms.ToolStripMenuItem("设置...");
        settingsItem.Click += (_, _) => Dispatcher.Invoke(ShowSettings);

        var testItem = new WinForms.ToolStripMenuItem("发送测试通知");
        testItem.Click += (_, _) => Dispatcher.Invoke(ShowTestNotification);

        _pauseMenuItem = new WinForms.ToolStripMenuItem("暂停通知 1 小时");
        _pauseMenuItem.Click += (_, _) => Dispatcher.Invoke(TogglePause);

        var updateItem = new WinForms.ToolStripMenuItem("检查更新...");
        updateItem.Click += (_, _) => Dispatcher.Invoke(ShowUpdateWindow);

        var exitItem = new WinForms.ToolStripMenuItem("退出");
        exitItem.Click += (_, _) => Dispatcher.Invoke(ExitApp);

        menu.Items.AddRange(new WinForms.ToolStripItem[]
        {
            settingsItem,
            testItem,
            _pauseMenuItem,
            updateItem,
            new WinForms.ToolStripSeparator(),
            exitItem
        });

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowSettings);
        _trayIcon.BalloonTipClicked += (_, _) => Dispatcher.Invoke(ShowUpdateWindow);

        _pauseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _pauseTimer.Tick += (_, _) => CheckPauseExpired();
        _pauseTimer.Start();

        UpdateTrayStatus();
    }

    private void InitializePipeline()
    {
        _clipboard = new ClipboardService(Dispatcher, GetClipboardClearDelay(_config));
        _notifications = new AppNotificationService(_clipboard);
        _notifications.ActionInvoked += (_, args) =>
        {
            if (string.Equals(args.Action, "copy", StringComparison.OrdinalIgnoreCase) && args.Code is not null)
            {
                AddHistory($"已复制 {args.Code}");
            }
        };

        try
        {
            _notifications.Register();
            _notificationStatus = "已注册";
            DiagnosticLog.Write("NotificationManager.Register succeeded");
        }
        catch (Exception exception)
        {
            _notificationStatus = $"注册失败：{exception.Message}";
            DiagnosticLog.Write($"NotificationManager.Register failed: {exception}");
        }

        _channel = Channel.CreateUnbounded<InboundEnvelope>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
        var runner = new OtpPipelineRunner(new OtpPipeline());
        _pipelineTask = Task.Run(() => runner.RunAsync(_channel.Reader, OnProcessedAsync, _lifetimeCts.Token));
    }

    private async Task ApplyConfigCoreAsync(AppConfig config, bool persist, bool showErrors)
    {
        await StopIngressAsync().ConfigureAwait(true);
        _config = config.Clone();

        if (_clipboard is not null)
        {
            _clipboard.AutoClearAfter = GetClipboardClearDelay(_config);
        }

        if (_config.LanEnabled)
        {
            try
            {
                var options = new LanIngressOptions
                {
                    BindAddress = "0.0.0.0",
                    Port = _config.LanPort,
                    Token = _config.LanToken
                };
                var ingress = new LanIngress(options, _channel!.Writer);
                await ingress.StartAsync().ConfigureAwait(true);
                _lanIngress = ingress;
                _lanStatus = $"运行中 · 端口 {_config.LanPort}";
            }
            catch (Exception exception)
            {
                _lanStatus = $"启动失败：{exception.Message}";
                if (showErrors)
                {
                    System.Windows.MessageBox.Show(
                        $"局域网入口启动失败：{exception.Message}",
                        "OtpBridge",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                }
            }
        }
        else
        {
            _lanStatus = "未启用";
        }

        if (_config.RelayEnabled)
        {
            try
            {
                if (!Uri.TryCreate(_config.RelayBaseUrl.Trim(), UriKind.Absolute, out var baseUri) ||
                    (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
                {
                    throw new InvalidOperationException("中继地址必须是 http/https 绝对地址。");
                }

                if (string.IsNullOrWhiteSpace(_config.RelayTopic))
                {
                    throw new InvalidOperationException("中继主题不能为空。");
                }

                if (string.IsNullOrWhiteSpace(_config.RelayToken))
                {
                    throw new InvalidOperationException("中继 Token 不能为空。");
                }

                var options = new RelayIngressOptions
                {
                    BaseUri = baseUri,
                    Topic = _config.RelayTopic.Trim(),
                    Token = _config.RelayToken.Trim(),
                    InitialSince = string.IsNullOrWhiteSpace(_config.RelayInitialSince)
                        ? null
                        : _config.RelayInitialSince.Trim()
                };
                var ingress = new RelayIngress(options, _channel!.Writer);
                ingress.Start();
                _relayIngress = ingress;
                _relayStatus = "已启动（自动重连）";
            }
            catch (Exception exception)
            {
                _relayStatus = $"启动失败：{exception.Message}";
                if (showErrors)
                {
                    System.Windows.MessageBox.Show(
                        $"中继入口启动失败：{exception.Message}",
                        "OtpBridge",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                }
            }
        }
        else
        {
            _relayStatus = "未启用";
        }

        if (persist)
        {
            try
            {
                _configStore.Save(_config);
                StartupManager.SetEnabled(_config.StartWithWindows);
            }
            catch (Exception exception)
            {
                if (showErrors)
                {
                    System.Windows.MessageBox.Show(
                        $"保存配置失败：{exception.Message}",
                        "OtpBridge",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                }
            }
        }

        UpdateTrayStatus();
        StatusChanged?.Invoke(this, EventArgs.Empty);
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.RefreshStatus();
        }
    }

    private async Task StopIngressAsync()
    {
        if (_lanIngress is not null)
        {
            try
            {
                await _lanIngress.DisposeAsync().ConfigureAwait(true);
            }
            catch
            {
            }

            _lanIngress = null;
        }

        if (_relayIngress is not null)
        {
            try
            {
                await _relayIngress.DisposeAsync().ConfigureAwait(true);
            }
            catch
            {
            }

            _relayIngress = null;
        }

        _lanStatus = "未启用";
        _relayStatus = "未启用";
    }

    private ValueTask OnProcessedAsync(ProcessedSms processed, CancellationToken cancellationToken)
    {
        var paused = DateTimeOffset.Now < _pausedUntil;
        AddHistory(FormatHistory(processed, paused));

        if (processed.Kind == ProcessedKind.Expired || paused)
        {
            return ValueTask.CompletedTask;
        }

        try
        {
            _notifications?.Show(processed);
        }
        catch (Exception exception)
        {
            AddHistory($"通知失败：{exception.Message}");
        }

        return ValueTask.CompletedTask;
    }

    private void AddHistory(string entry)
    {
        lock (_historyGate)
        {
            _history.Insert(0, entry);
            if (_history.Count > 20)
            {
                _history.RemoveRange(20, _history.Count - 20);
            }
        }

        if (_isExiting || Dispatcher.HasShutdownStarted)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(() => HistoryChanged?.Invoke(this, EventArgs.Empty));
    }

    public void TogglePause()
    {
        var now = DateTimeOffset.Now;
        _pausedUntil = now < _pausedUntil ? DateTimeOffset.MinValue : now.AddHours(1);
        UpdatePauseMenuText();
        AddHistory(now < _pausedUntil ? "已暂停通知 1 小时" : "已恢复通知");
        UpdateTrayStatus();
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CheckPauseExpired()
    {
        if (_pausedUntil == DateTimeOffset.MinValue || DateTimeOffset.Now < _pausedUntil)
        {
            return;
        }

        _pausedUntil = DateTimeOffset.MinValue;
        UpdatePauseMenuText();
        UpdateTrayStatus();
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdatePauseMenuText()
    {
        if (_pauseMenuItem is not null)
        {
            _pauseMenuItem.Text = DateTimeOffset.Now < _pausedUntil ? "恢复通知" : "暂停通知 1 小时";
        }
    }

    private void UpdateTrayStatus()
    {
        if (_trayIcon is null)
        {
            return;
        }

        var tooltip = DateTimeOffset.Now < _pausedUntil
            ? "OtpBridge · 已暂停通知"
            : $"OtpBridge · 局域网：{_lanStatus} · 中继：{_relayStatus}";
        _trayIcon.Text = tooltip.Length > 120 ? tooltip[..120] : tooltip;
    }

    private async Task ExitAsync()
    {
        try
        {
            await StopIngressAsync().ConfigureAwait(true);
        }
        catch
        {
        }

        _lifetimeCts.Cancel();
        if (_pipelineTask is not null)
        {
            await Task.WhenAny(_pipelineTask, Task.Delay(1500)).ConfigureAwait(true);
        }

        _pauseTimer?.Stop();
        _notifications?.Dispose();
        _clipboard?.Dispose();

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _trayIconImage?.Dispose();
        _trayIconImage = null;

        _autoUpdateTimer?.Stop();
        _updateWindow?.Close();
        _settingsWindow?.Close();

        try
        {
            _mutex?.ReleaseMutex();
        }
        catch
        {
        }

        _mutex?.Dispose();
        _mutex = null;
        Shutdown();
    }

    private static string FormatHistory(ProcessedSms processed, bool paused)
    {
        var time = processed.ProcessedAt.ToLocalTime().ToString("HH:mm");
        var service = processed.Parse.ServiceName;
        var suffix = service is null ? string.Empty : $" · {service}";
        var isClipboard = processed.Envelope.Kind == InboundKind.Clipboard;
        var text = processed.Kind switch
        {
            ProcessedKind.HighConfidence => isClipboard
                ? $"剪贴板验证码 {processed.Parse.PrimaryCode}{suffix}"
                : $"验证码 {processed.Parse.PrimaryCode}{suffix}",
            ProcessedKind.Ambiguous => isClipboard
                ? $"剪贴板：找到 {processed.Parse.Candidates.Count} 个候选{suffix}"
                : $"找到 {processed.Parse.Candidates.Count} 个候选{suffix}",
            ProcessedKind.NoCode => isClipboard ? $"剪贴板内容{suffix}" : $"新短信{suffix}",
            ProcessedKind.Expired => isClipboard
                ? $"剪贴板内容已过期（不弹窗）{suffix}"
                : $"已过期（不弹窗）{suffix}",
            _ => "重复消息"
        };

        if (paused && processed.Kind != ProcessedKind.Expired)
        {
            text += "（暂停中）";
        }

        return $"{time}  {text}";
    }

    private static TimeSpan? GetClipboardClearDelay(AppConfig config) =>
        config.AutoClearClipboard && config.ClipboardClearSeconds > 0
            ? TimeSpan.FromSeconds(config.ClipboardClearSeconds)
            : null;
}
