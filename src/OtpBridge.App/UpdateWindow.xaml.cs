using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using OtpBridge.Updates;

namespace OtpBridge.App;

public partial class UpdateWindow : Window
{
    private const int ErrorCancelled = 1223;

    private readonly App _app;
    private readonly CancellationTokenSource _windowCts = new();
    private CancellationTokenSource? _downloadCts;
    private UpdateCheckResult? _result;
    private Func<Task>? _primaryAction;
    private bool _installedCopy;
    private bool _checkStarted;
    private bool _closed;

    public UpdateWindow(App app)
    {
        _app = app;
        InitializeComponent();
        CurrentVersionTextBlock.Text = AppVersion.Display;
        Closed += OnClosed;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_checkStarted)
        {
            return;
        }

        _checkStarted = true;
        await RunCheckAsync();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _downloadCts?.Cancel();
        _windowCts.Cancel();
    }

    private async Task RunCheckAsync()
    {
        if (_closed)
        {
            return;
        }

        ShowPanel(CheckingPanel);
        PrimaryButton.Visibility = Visibility.Collapsed;
        SecondaryButton.Visibility = Visibility.Collapsed;
        CancelDownloadButton.Visibility = Visibility.Collapsed;
        _primaryAction = null;

        try
        {
            var result = await _app.UpdateChecker.CheckAsync(AppVersion.Current, _windowCts.Token);
            if (_closed)
            {
                return;
            }

            _result = result;
            _app.ReportUpdateCheckResult(result);
            ApplyResult(result);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            DiagnosticLog.Write($"UpdateWindow check failed: {exception}");
            if (!_closed)
            {
                ShowError($"检查更新失败：{exception.Message}", RunCheckAsync, "重试");
            }
        }
    }

    private void ApplyResult(UpdateCheckResult result)
    {
        if (result.IsFailed)
        {
            ShowError(result.ErrorMessage ?? "检查更新失败。", RunCheckAsync, "重试");
            return;
        }

        if (result.IsUpToDate)
        {
            ShowPanel(UpToDatePanel);
            UpToDateDetailTextBlock.Text = result.LatestVersion is null
                ? "无需更新。"
                : $"最新版本：v{result.LatestVersion}";
            PrimaryButton.Visibility = Visibility.Collapsed;
            SecondaryButton.Visibility = Visibility.Collapsed;
            CancelDownloadButton.Visibility = Visibility.Collapsed;
            _primaryAction = null;
            return;
        }

        var release = result.Release!;
        AvailableTitleTextBlock.Text = $"发现新版本 v{result.LatestVersion}";
        PublishedTextBlock.Text = release.PublishedAt is { } published
            ? $"发布于 {published.ToLocalTime():yyyy-MM-dd}"
            : string.Empty;
        ReleaseNotesTextBlock.Text = string.IsNullOrWhiteSpace(release.Body)
            ? "（该版本没有提供更新说明）"
            : release.Body.Trim();

        _installedCopy = InstallationInfo.IsInstalledCopy();
        var installer = release.FindInstallerAsset();

        ShowPanel(AvailablePanel);
        CancelDownloadButton.Visibility = Visibility.Collapsed;

        if (_installedCopy && installer is not null)
        {
            PortableNoteTextBlock.Visibility = Visibility.Collapsed;
            PrimaryButton.Content = "下载并安装";
            PrimaryButton.Visibility = Visibility.Visible;
            SecondaryButton.Content = "打开发布页面";
            SecondaryButton.Visibility = Visibility.Visible;
            _primaryAction = () => StartDownloadAsync(release);
        }
        else
        {
            PortableNoteTextBlock.Text = _installedCopy
                ? "该版本未提供安装程序，请打开下载页面手动下载。"
                : "当前为便携版：打开下载页面获取新版压缩包，解压覆盖即可。";
            PortableNoteTextBlock.Visibility = Visibility.Visible;
            PrimaryButton.Content = "打开发布页面";
            PrimaryButton.Visibility = Visibility.Visible;
            SecondaryButton.Visibility = Visibility.Collapsed;
            _primaryAction = () =>
            {
                OpenReleasePage();
                return Task.CompletedTask;
            };
        }
    }

    private async Task StartDownloadAsync(ReleaseInfo release)
    {
        if (_closed)
        {
            return;
        }

        var asset = release.FindInstallerAsset();
        if (asset is null)
        {
            ShowError("该版本未提供安装程序，请打开发布页面手动下载。", RunCheckAsync, "重试");
            return;
        }

        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OtpBridge",
            "updates");
        var destination = Path.Combine(directory, Path.GetFileName(asset.Name));

        _downloadCts?.Cancel();
        _downloadCts = CancellationTokenSource.CreateLinkedTokenSource(_windowCts.Token);

        ShowPanel(DownloadingPanel);
        DownloadStatusTextBlock.Text = $"正在下载 {asset.Name}";
        DownloadPercentTextBlock.Text = "0%";
        DownloadProgressBar.Value = 0;
        DownloadDetailTextBlock.Text = asset.SizeBytes > 0
            ? $"0.0 / {FormatMegabytes(asset.SizeBytes)} MB"
            : string.Empty;
        PrimaryButton.Visibility = Visibility.Collapsed;
        SecondaryButton.Visibility = Visibility.Collapsed;
        CancelDownloadButton.IsEnabled = true;
        CancelDownloadButton.Visibility = Visibility.Visible;
        _primaryAction = null;

        var progress = new Progress<UpdateDownloadProgress>(UpdateDownloadProgressUi);
        try
        {
            var downloadedPath = await _app.UpdateChecker.DownloadAssetAsync(
                asset,
                destination,
                progress,
                _downloadCts.Token);
            if (_closed)
            {
                return;
            }

            ShowPanel(LaunchingPanel);
            LaunchingTextBlock.Text = $"下载完成，正在启动安装程序…\n{downloadedPath}";
            CancelDownloadButton.Visibility = Visibility.Collapsed;
            LaunchInstaller(downloadedPath);
        }
        catch (OperationCanceledException) when (!_windowCts.IsCancellationRequested)
        {
            if (!_closed && _result is not null)
            {
                ApplyResult(_result);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            DiagnosticLog.Write($"Update download failed: {exception}");
            if (!_closed)
            {
                ShowError($"下载失败：{exception.Message}", () => StartDownloadAsync(release), "重试下载");
            }
        }
    }

    private void UpdateDownloadProgressUi(UpdateDownloadProgress progress)
    {
        if (_closed)
        {
            return;
        }

        var percent = progress.TotalBytes > 0
            ? Math.Clamp(progress.BytesReceived * 100.0 / progress.TotalBytes, 0, 100)
            : 0;
        DownloadProgressBar.Value = percent;
        DownloadPercentTextBlock.Text = progress.TotalBytes > 0 ? $"{percent:0}%" : "下载中";
        DownloadDetailTextBlock.Text = progress.TotalBytes > 0
            ? $"{FormatMegabytes(progress.BytesReceived)} / {FormatMegabytes(progress.TotalBytes)} MB"
            : $"{FormatMegabytes(progress.BytesReceived)} MB";
    }

    private void LaunchInstaller(string installerPath)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = installerPath,
                UseShellExecute = true
            });
            DiagnosticLog.Write($"Update installer launched: {installerPath}");
            _app.ExitApp();
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == ErrorCancelled)
        {
            ShowError(
                "已取消安装（需要管理员权限）。安装包已下载，可点击“重新安装”再次启动，或手动运行安装程序。",
                () =>
                {
                    LaunchInstaller(installerPath);
                    return Task.CompletedTask;
                },
                "重新安装");
        }
        catch (Exception exception)
        {
            DiagnosticLog.Write($"Update installer launch failed: {exception}");
            ShowError(
                $"启动安装程序失败：{exception.Message}",
                () =>
                {
                    LaunchInstaller(installerPath);
                    return Task.CompletedTask;
                },
                "重试");
        }
    }

    private void ShowError(string message, Func<Task> retryAction, string retryText)
    {
        ErrorTextBlock.Text = message;
        ShowPanel(ErrorPanel);
        CancelDownloadButton.Visibility = Visibility.Collapsed;
        SecondaryButton.Content = "打开发布页面";
        SecondaryButton.Visibility = Visibility.Visible;
        PrimaryButton.Content = retryText;
        PrimaryButton.Visibility = Visibility.Visible;
        _primaryAction = retryAction;
    }

    private void ShowPanel(FrameworkElement visiblePanel)
    {
        CheckingPanel.Visibility = ReferenceEquals(CheckingPanel, visiblePanel) ? Visibility.Visible : Visibility.Collapsed;
        UpToDatePanel.Visibility = ReferenceEquals(UpToDatePanel, visiblePanel) ? Visibility.Visible : Visibility.Collapsed;
        AvailablePanel.Visibility = ReferenceEquals(AvailablePanel, visiblePanel) ? Visibility.Visible : Visibility.Collapsed;
        DownloadingPanel.Visibility = ReferenceEquals(DownloadingPanel, visiblePanel) ? Visibility.Visible : Visibility.Collapsed;
        ErrorPanel.Visibility = ReferenceEquals(ErrorPanel, visiblePanel) ? Visibility.Visible : Visibility.Collapsed;
        LaunchingPanel.Visibility = ReferenceEquals(LaunchingPanel, visiblePanel) ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        var action = _primaryAction;
        if (action is null)
        {
            return;
        }

        await action();
    }

    private void OnSecondaryClick(object sender, RoutedEventArgs e)
    {
        OpenReleasePage();
    }

    private void OnCancelDownloadClick(object sender, RoutedEventArgs e)
    {
        CancelDownloadButton.IsEnabled = false;
        _downloadCts?.Cancel();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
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

    private void OpenReleasePage()
    {
        var uri = _result?.Release?.HtmlUrl ?? UpdateChecker.DefaultReleasesPageUri;
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
        {
            uri = UpdateChecker.DefaultReleasesPageUri;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            System.Windows.MessageBox.Show(
                this,
                $"无法打开浏览器：{exception.Message}\n{uri.AbsoluteUri}",
                "OtpBridge",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
        }
    }

    private static string FormatMegabytes(long bytes) =>
        (bytes / 1024.0 / 1024.0).ToString("0.0", CultureInfo.InvariantCulture);
}
