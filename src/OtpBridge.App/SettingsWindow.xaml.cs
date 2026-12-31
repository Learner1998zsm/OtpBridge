using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace OtpBridge.App;

public partial class SettingsWindow : Window
{
    private readonly App _app;
    private bool _loading;

    public SettingsWindow(App app)
    {
        _app = app;
        InitializeComponent();
        VersionTextBlock.Text = $"当前版本 {AppVersion.Display}";
        _app.HistoryChanged += OnHistoryChanged;
        _app.StatusChanged += OnStatusChanged;
        Closed += OnClosed;
        LoadFromConfig(_app.CurrentConfig);
        RefreshHistory();
        RefreshStatus();
    }

    public void LoadFromConfig(AppConfig config)
    {
        _loading = true;
        LanEnabledCheckBox.IsChecked = config.LanEnabled;
        LanPortTextBox.Text = config.LanPort.ToString();
        LanTokenTextBox.Text = config.LanToken;
        RelayEnabledCheckBox.IsChecked = config.RelayEnabled;
        RelayBaseUrlTextBox.Text = config.RelayBaseUrl;
        RelayTopicTextBox.Text = config.RelayTopic;
        RelayTokenPasswordBox.Password = config.RelayToken;
        RelayInitialSinceTextBox.Text = config.RelayInitialSince;
        AutoClearCheckBox.IsChecked = config.AutoClearClipboard;
        ClipboardClearSecondsTextBox.Text = config.ClipboardClearSeconds.ToString();
        StartWithWindowsCheckBox.IsChecked = config.StartWithWindows;
        AutoCheckUpdatesCheckBox.IsChecked = config.AutoCheckUpdates;
        _loading = false;
        RefreshStatus();
    }

    public void RefreshStatus()
    {
        LanStatusTextBlock.Text = "状态：" + _app.LanStatus;
        RelayStatusTextBlock.Text = "状态：" + _app.RelayStatus;

        var paused = DateTimeOffset.Now < _app.PausedUntil;
        var notificationReady = string.Equals(_app.NotificationStatus, "已注册", StringComparison.Ordinal);

        HeaderStatusTextBlock.Text = paused ? "已暂停通知" : notificationReady ? "通知已注册" : "通知未就绪";
        var pillBackground = (System.Windows.Media.Brush)FindResource(
            paused ? "AccentSoftBrush" : notificationReady ? "SuccessSoftBrush" : "InputBackgroundBrush");
        var pillForeground = (System.Windows.Media.Brush)FindResource(
            paused ? "AccentBrush" : notificationReady ? "SuccessBrush" : "TextSecondaryBrush");
        HeaderStatusPill.Background = pillBackground;
        HeaderStatusTextBlock.Foreground = pillForeground;
        HeaderStatusDot.Fill = pillForeground;
        PauseButton.Content = paused ? "恢复通知" : "暂停通知 1 小时";

        if (string.IsNullOrEmpty(_app.KnownUpdateVersion))
        {
            UpdateHintTextBlock.Visibility = Visibility.Collapsed;
        }
        else
        {
            UpdateHintTextBlock.Text = $"发现新版本 v{_app.KnownUpdateVersion}";
            UpdateHintTextBlock.Visibility = Visibility.Visible;
        }

        OverallStatusTextBlock.Text =
            $"通知：{_app.NotificationStatus}\n局域网：{_app.LanStatus}\n中继：{_app.RelayStatus}" +
            (paused ? "\n已暂停通知" : string.Empty);

        UpdateLanUrlPreview();
    }

    private void UpdateLanUrlPreview()
    {
        if (LanUrlTextBlock is null)
        {
            return;
        }

        if (!int.TryParse(LanPortTextBox.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            LanUrlTextBlock.Text = "端口无效";
            return;
        }

        var urls = NetworkHelper.GetLanUrls(port);
        if (urls.Count == 0)
        {
            LanUrlTextBlock.Text = "未检测到可用局域网地址（请确认已连接 Wi-Fi 或以太网）";
            return;
        }

        var display = string.Join("\n", urls.Take(2));
        if (urls.Count > 2)
        {
            display += $"\n… 另有 {urls.Count - 2} 个地址";
        }

        LanUrlTextBlock.Text = display;
    }

    private void OnHistoryChanged(object? sender, EventArgs e)
    {
        _ = Dispatcher.BeginInvoke(RefreshHistory);
    }

    private void RefreshHistory()
    {
        var history = _app.GetHistory();
        HistoryListBox.ItemsSource = history;
        HistoryEmptyPanel.Visibility = history.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnStatusChanged(object? sender, EventArgs e)
    {
        _ = Dispatcher.BeginInvoke(RefreshStatus);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _app.HistoryChanged -= OnHistoryChanged;
        _app.StatusChanged -= OnStatusChanged;
    }

    private void OnPortTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_loading && LanUrlTextBlock is not null)
        {
            UpdateLanUrlPreview();
        }
    }

    private void OnRegenerateTokenClick(object sender, RoutedEventArgs e)
    {
        LanTokenTextBox.Text = AppConfig.GenerateToken();
    }

    private void OnCopyLanTokenClick(object sender, RoutedEventArgs e)
    {
        var token = LanTokenTextBox.Text.Trim();
        if (string.IsNullOrEmpty(token))
        {
            ShowError("LAN Token 为空。");
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(token);
            OverallStatusTextBlock.Text = "已复制 LAN Token。";
        }
        catch (Exception exception)
        {
            ShowError($"复制失败：{exception.Message}");
        }
    }

    private void OnPauseClick(object sender, RoutedEventArgs e)
    {
        _app.TogglePause();
        RefreshStatus();
    }

    private void OnCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        _app.ShowUpdateWindow();
    }

    private void OnTitleBarMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void OnCopyLanUrlClick(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(LanPortTextBox.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            ShowError("监听端口无效。");
            return;
        }

        var url = NetworkHelper.GetLanUrls(port).FirstOrDefault();
        if (url is null)
        {
            ShowError("未检测到局域网 IPv4 地址。");
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(url);
            OverallStatusTextBlock.Text = $"已复制：{url}";
        }
        catch (Exception exception)
        {
            ShowError($"复制失败：{exception.Message}");
        }
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (!TryBuildConfig(out var config, out var error))
        {
            ShowError(error!);
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            await _app.ApplyConfigAsync(config!).ConfigureAwait(true);
            LoadFromConfig(_app.CurrentConfig);
            OverallStatusTextBlock.Text = "已保存并应用。";
        }
        catch (Exception exception)
        {
            ShowError($"保存失败：{exception.Message}");
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void OnTestClick(object sender, RoutedEventArgs e)
    {
        _app.ShowTestNotification();
    }

    private void OnHideClick(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!_app.IsExiting)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private bool TryBuildConfig(out AppConfig? config, out string? error)
    {
        config = null;
        error = null;

        if (!int.TryParse(LanPortTextBox.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            error = "监听端口必须是 1-65535 的整数。";
            return false;
        }

        var lanEnabled = LanEnabledCheckBox.IsChecked == true;
        if (lanEnabled && string.IsNullOrWhiteSpace(LanTokenTextBox.Text))
        {
            error = "启用局域网时 LAN Token 不能为空。";
            return false;
        }

        if (!int.TryParse(ClipboardClearSecondsTextBox.Text.Trim(), out var clearSeconds) ||
            clearSeconds is < 0 or > 3600)
        {
            error = "剪贴板清除延迟必须是 0-3600 的整数（0 表示不自动清除）。";
            return false;
        }

        var relayEnabled = RelayEnabledCheckBox.IsChecked == true;
        var relayBaseUrl = RelayBaseUrlTextBox.Text.Trim();
        if (relayEnabled)
        {
            if (!Uri.TryCreate(relayBaseUrl, UriKind.Absolute, out var baseUri) ||
                (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
            {
                error = "中继地址必须是 http/https 绝对地址，例如 https://ntfy.example.com。";
                return false;
            }

            if (string.IsNullOrWhiteSpace(RelayTopicTextBox.Text))
            {
                error = "启用中继时主题不能为空。";
                return false;
            }

            if (string.IsNullOrWhiteSpace(RelayTokenPasswordBox.Password))
            {
                error = "启用中继时 Token 不能为空。";
                return false;
            }
        }

        config = new AppConfig
        {
            LanEnabled = lanEnabled,
            LanPort = port,
            LanToken = LanTokenTextBox.Text.Trim(),
            RelayEnabled = relayEnabled,
            RelayBaseUrl = relayBaseUrl,
            RelayTopic = RelayTopicTextBox.Text.Trim(),
            RelayToken = RelayTokenPasswordBox.Password.Trim(),
            RelayInitialSince = RelayInitialSinceTextBox.Text.Trim(),
            AutoClearClipboard = AutoClearCheckBox.IsChecked == true,
            ClipboardClearSeconds = clearSeconds,
            StartWithWindows = StartWithWindowsCheckBox.IsChecked == true,
            AutoCheckUpdates = AutoCheckUpdatesCheckBox.IsChecked == true
        };
        return true;
    }

    private void ShowError(string message)
    {
        System.Windows.MessageBox.Show(
            this,
            message,
            "OtpBridge",
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Warning);
    }
}
