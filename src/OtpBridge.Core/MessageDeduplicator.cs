using System.Security.Cryptography;
using System.Text;

namespace OtpBridge.Core;

/// <summary>
/// 对同一内容做短时间窗口去重：局域网与中继同时到达、快捷指令重复触发时只保留第一条。
/// 剪贴板使用更长的窗口（默认 30 分钟），并支持“剪贴板与最近通知过的短信同码”去重。
/// </summary>
public sealed class MessageDeduplicator
{
    private static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan DefaultClipboardWindow = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan DefaultRecentCodeWindow = TimeSpan.FromMinutes(2);

    private readonly Dictionary<string, DateTimeOffset> _lastSeen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _recentCodes = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly TimeSpan _window;
    private readonly TimeSpan _clipboardWindow;
    private readonly TimeSpan _recentCodeWindow;

    public MessageDeduplicator(
        TimeSpan? window = null,
        TimeSpan? clipboardWindow = null,
        TimeSpan? recentCodeWindow = null)
    {
        _window = window ?? DefaultWindow;
        if (_window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), "去重窗口必须大于 0。");
        }

        _clipboardWindow = clipboardWindow ?? DefaultClipboardWindow;
        if (_clipboardWindow <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(clipboardWindow), "剪贴板去重窗口必须大于 0。");
        }

        _recentCodeWindow = recentCodeWindow ?? DefaultRecentCodeWindow;
        if (_recentCodeWindow <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(recentCodeWindow), "验证码去重窗口必须大于 0。");
        }
    }

    public bool IsDuplicate(InboundEnvelope envelope, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        var key = ComputeKey(envelope);
        var window = envelope.Kind == InboundKind.Clipboard ? _clipboardWindow : _window;
        lock (_gate)
        {
            Prune(now);

            if (_lastSeen.TryGetValue(key, out var lastSeen) && now - lastSeen <= window)
            {
                return true;
            }

            _lastSeen[key] = now;
            return false;
        }
    }

    /// <summary>
    /// 剪贴板解析出的验证码与最近通知过的短信验证码相同时视为重复。
    /// 仅对剪贴板调用，短信现有行为保持不变。
    /// </summary>
    public bool IsRecentCodeDuplicate(string code, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);

        lock (_gate)
        {
            PruneRecentCodes(now);
            return _recentCodes.TryGetValue(code, out var lastSeen) && now - lastSeen <= _recentCodeWindow;
        }
    }

    public void RememberRecentCode(string code, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);

        lock (_gate)
        {
            PruneRecentCodes(now);
            _recentCodes[code] = now;
        }
    }

    public static string ComputeKey(InboundEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        var normalizedText = CollapseWhitespace(envelope.Text).ToLowerInvariant();
        var normalizedSender = envelope.Kind == InboundKind.Clipboard
            ? string.Empty
            : (envelope.Sender ?? string.Empty).Trim().ToLowerInvariant();
        var bytes = Encoding.UTF8.GetBytes($"{normalizedSender}\n{normalizedText}");
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private void Prune(DateTimeOffset now)
    {
        if (_lastSeen.Count < 64)
        {
            return;
        }

        var maxWindow = _clipboardWindow > _window ? _clipboardWindow : _window;
        List<string>? expired = null;
        foreach (var pair in _lastSeen)
        {
            if (now - pair.Value > maxWindow)
            {
                expired ??= [];
                expired.Add(pair.Key);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (var key in expired)
        {
            _lastSeen.Remove(key);
        }
    }

    private void PruneRecentCodes(DateTimeOffset now)
    {
        if (_recentCodes.Count < 64)
        {
            return;
        }

        List<string>? expired = null;
        foreach (var pair in _recentCodes)
        {
            if (now - pair.Value > _recentCodeWindow)
            {
                expired ??= [];
                expired.Add(pair.Key);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (var key in expired)
        {
            _recentCodes.Remove(key);
        }
    }

    private static string CollapseWhitespace(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var character in text.Trim())
        {
            if (char.IsWhiteSpace(character))
            {
                pendingSpace = true;
                continue;
            }

            if (pendingSpace && builder.Length > 0)
            {
                builder.Append(' ');
            }

            pendingSpace = false;
            builder.Append(character);
        }

        return builder.ToString();
    }
}
