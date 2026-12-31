using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace OtpBridge.Notifications;

/// <summary>
/// 在 UI 线程写入剪贴板，并在指定时间后仅清除“仍然是这条验证码”的内容。
/// </summary>
public sealed class ClipboardService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly object _gate = new();
    private CancellationTokenSource? _clearCts;
    private TimeSpan? _autoClearAfter;

    public ClipboardService(Dispatcher dispatcher, TimeSpan? autoClearAfter = null)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _autoClearAfter = autoClearAfter;
    }

    public TimeSpan? AutoClearAfter
    {
        get => _autoClearAfter;
        set => _autoClearAfter = value;
    }

    public void SetText(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);

        RunOnDispatcher(() => SetClipboardText(text));
        ScheduleClear(text);
    }

    public void Dispose()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _clearCts;
            _clearCts = null;
        }

        cts?.Cancel();
        cts?.Dispose();
    }

    private void SetClipboardText(string text)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                return;
            }
            catch (COMException) when (attempt < 4)
            {
                Thread.Sleep(50);
            }
        }
    }

    private void ScheduleClear(string text)
    {
        CancellationTokenSource? previous;
        lock (_gate)
        {
            previous = _clearCts;
            _clearCts = null;
        }

        previous?.Cancel();
        previous?.Dispose();

        var delay = AutoClearAfter;
        if (delay is not { } clearAfter || clearAfter <= TimeSpan.Zero)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        lock (_gate)
        {
            _clearCts = cts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(clearAfter, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
            {
                return;
            }

            try
            {
                _ = _dispatcher.BeginInvoke(() =>
                {
                    if (cts.IsCancellationRequested)
                    {
                        return;
                    }

                    try
                    {
                        if (Clipboard.ContainsText() && Clipboard.GetText() == text)
                        {
                            Clipboard.Clear();
                        }
                    }
                    catch (COMException)
                    {
                    }
                });
            }
            catch (TaskCanceledException)
            {
            }
        });
    }

    private void RunOnDispatcher(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _dispatcher.Invoke(action);
        }
    }
}
