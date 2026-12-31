using System.Security.Cryptography;
using System.Text;

namespace OtpBridge.Core;

/// <summary>
/// 对同一短信做短时间窗口去重：局域网与中继同时到达、快捷指令重复触发时只保留第一条。
/// </summary>
public sealed class MessageDeduplicator
{
    private readonly Dictionary<string, DateTimeOffset> _lastSeen = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly TimeSpan _window;

    public MessageDeduplicator(TimeSpan? window = null)
    {
        _window = window ?? TimeSpan.FromMinutes(2);
        if (_window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), "去重窗口必须大于 0。");
        }
    }

    public bool IsDuplicate(InboundEnvelope envelope, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        var key = ComputeKey(envelope);
        lock (_gate)
        {
            Prune(now);

            if (_lastSeen.TryGetValue(key, out var lastSeen) && now - lastSeen <= _window)
            {
                return true;
            }

            _lastSeen[key] = now;
            return false;
        }
    }

    public static string ComputeKey(InboundEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        var normalizedText = CollapseWhitespace(envelope.Text).ToLowerInvariant();
        var normalizedSender = (envelope.Sender ?? string.Empty).Trim().ToLowerInvariant();
        var bytes = Encoding.UTF8.GetBytes($"{normalizedSender}\n{normalizedText}");
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private void Prune(DateTimeOffset now)
    {
        if (_lastSeen.Count < 64)
        {
            return;
        }

        List<string>? expired = null;
        foreach (var pair in _lastSeen)
        {
            if (now - pair.Value > _window)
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
