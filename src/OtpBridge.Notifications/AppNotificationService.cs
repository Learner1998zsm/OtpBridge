using System.Collections.Concurrent;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using OtpBridge.Core;

namespace OtpBridge.Notifications;

public sealed record NotificationActionEventArgs(
    string Action,
    string? Code,
    string? Text,
    string? NotificationId);

/// <summary>
/// Windows App SDK 原生通知：高置信给一个复制按钮，歧义给两个候选按钮，无验证码给“复制全文”。
/// </summary>
public sealed class AppNotificationService : IDisposable
{
    private readonly ClipboardService _clipboard;
    private readonly ConcurrentDictionary<string, NotificationRecord> _records = new(StringComparer.Ordinal);
    private bool _registered;
    private bool _disposed;

    public AppNotificationService(ClipboardService clipboard)
    {
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
    }

    public event EventHandler<NotificationActionEventArgs>? ActionInvoked;

    public void Register()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_registered)
        {
            return;
        }

        var manager = AppNotificationManager.Default;
        manager.NotificationInvoked += OnNotificationInvoked;
        manager.Register();
        _registered = true;
    }

    public void Show(ProcessedSms processed)
    {
        ArgumentNullException.ThrowIfNull(processed);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (processed.Kind is ProcessedKind.Duplicate or ProcessedKind.Expired)
        {
            return;
        }

        var id = Guid.NewGuid().ToString("N");
        _records[id] = new NotificationRecord(id, processed.Envelope.Text, DateTimeOffset.UtcNow);
        PruneRecords();

        var excerpt = MakeExcerpt(processed.Envelope.Text, 90);
        var serviceName = processed.Parse.ServiceName;
        var isClipboard = processed.Envelope.Kind == InboundKind.Clipboard;
        var builder = new AppNotificationBuilder().AddArgument("id", id);

        switch (processed.Kind)
        {
            case ProcessedKind.HighConfidence when processed.Parse.PrimaryCode is { } code:
                builder.AddText(BuildHighConfidenceTitle(code, serviceName, isClipboard));
                if (!isClipboard)
                {
                    builder.AddText(excerpt);
                }

                builder.AddButton(new AppNotificationButton($"复制 {code}")
                    .AddArgument("action", "copy")
                    .AddArgument("code", code)
                    .AddArgument("id", id));
                break;

            case ProcessedKind.Ambiguous:
                var candidates = processed.Parse.Candidates.Take(2).ToArray();
                var ambiguousTitle = candidates.Length == 1 ? "可能是验证码" : $"找到 {candidates.Length} 个候选验证码";
                if (isClipboard)
                {
                    ambiguousTitle += " · 来自剪贴板";
                }

                builder.AddText(ambiguousTitle);
                if (!isClipboard)
                {
                    builder.AddText(excerpt);
                }

                foreach (var candidate in candidates)
                {
                    builder.AddButton(new AppNotificationButton($"复制 {candidate.Code}")
                        .AddArgument("action", "copy")
                        .AddArgument("code", candidate.Code)
                        .AddArgument("id", id));
                }

                break;

            default:
                if (isClipboard)
                {
                    // 剪贴板可能包含密码等敏感内容：不展示原文摘录，只告知字数，由用户决定是否复制全文。
                    builder.AddText("剪贴板内容");
                    builder.AddText($"已接收剪贴板文本（{processed.Envelope.Text.Length} 字）");
                }
                else
                {
                    builder.AddText(serviceName is null ? "新短信" : $"新短信 · {serviceName}");
                    builder.AddText(excerpt);
                }

                builder.AddButton(new AppNotificationButton("复制全文")
                    .AddArgument("action", "copy-text")
                    .AddArgument("id", id));
                break;
        }

        builder.AddButton(new AppNotificationButton("忽略")
            .AddArgument("action", "dismiss")
            .AddArgument("id", id));

        AppNotificationManager.Default.Show(builder.BuildNotification());
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_registered)
        {
            try
            {
                var manager = AppNotificationManager.Default;
                manager.NotificationInvoked -= OnNotificationInvoked;
                manager.Unregister();
            }
            catch
            {
                // 退出阶段不阻塞应用关闭。
            }

            _registered = false;
        }

        _records.Clear();
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        try
        {
            var arguments = args.Arguments;
            arguments.TryGetValue("action", out var action);
            action ??= "open";
            arguments.TryGetValue("code", out var code);
            arguments.TryGetValue("id", out var notificationId);

            string? copiedText = null;
            if (string.Equals(action, "copy", StringComparison.OrdinalIgnoreCase) && IsValidCode(code))
            {
                _clipboard.SetText(code!);
            }
            else if (string.Equals(action, "copy-text", StringComparison.OrdinalIgnoreCase) &&
                     notificationId is not null &&
                     _records.TryGetValue(notificationId, out var record))
            {
                _clipboard.SetText(record.Text);
                copiedText = record.Text;
            }

            ActionInvoked?.Invoke(this, new NotificationActionEventArgs(action, code, copiedText, notificationId));
        }
        catch
        {
            // 通知回调来自系统线程，异常不能抛回通知平台。
        }
    }

    private void PruneRecords()
    {
        if (_records.Count <= 100)
        {
            return;
        }

        var cutoff = DateTimeOffset.UtcNow.AddHours(-1);
        foreach (var pair in _records)
        {
            if (pair.Value.CreatedAt < cutoff)
            {
                _records.TryRemove(pair.Key, out _);
            }
        }
    }

    private static string BuildHighConfidenceTitle(string code, string? serviceName, bool isClipboard)
    {
        if (!isClipboard)
        {
            return serviceName is null ? $"验证码 {code}" : $"验证码 {code} · {serviceName}";
        }

        return serviceName is null
            ? $"验证码 {code} · 来自剪贴板"
            : $"验证码 {code} · {serviceName}（剪贴板）";
    }

    private static bool IsValidCode(string? code) =>
        code is { Length: >= 4 and <= 8 } && code.All(char.IsAsciiDigit);

    private static string MakeExcerpt(string text, int maxLength)
    {
        var collapsed = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return collapsed.Length <= maxLength ? collapsed : collapsed[..maxLength] + "…";
    }

    private sealed record NotificationRecord(string Id, string Text, DateTimeOffset CreatedAt);
}
