using System.Text.Json.Serialization;
using OtpBridge.Core;

namespace OtpBridge.Ingress;

/// <summary>
/// iPhone 快捷指令与 ntfy 中继共用的入站 JSON 载荷（短信 / 剪贴板）。
/// </summary>
public sealed record SmsPayload
{
    public const int MaxTextLength = 4000;
    public const string SmsType = "sms";
    public const string ClipboardType = "clipboard";

    /// <summary>内容类型：sms（缺省，兼容旧快捷指令）或 clipboard。</summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    [JsonPropertyName("text")]
    public string? Text { get; init; }

    [JsonPropertyName("sender")]
    public string? Sender { get; init; }

    [JsonPropertyName("ts")]
    public DateTimeOffset? Timestamp { get; init; }

    [JsonPropertyName("id")]
    public string? Id { get; init; }

    public bool TryToEnvelope(
        IngressSource source,
        DateTimeOffset receivedAt,
        out InboundEnvelope? envelope,
        out string? error,
        InboundKind defaultKind = InboundKind.Sms)
    {
        envelope = null;
        error = null;

        if (!TryResolveKind(Type, defaultKind, out var kind, out error))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(Text))
        {
            error = "text is required";
            return false;
        }

        var text = Text.Trim();
        if (text.Length > MaxTextLength)
        {
            error = $"text is too long (max {MaxTextLength} characters)";
            return false;
        }

        envelope = new InboundEnvelope
        {
            Text = text,
            // 剪贴板没有发件人；即使载荷带了 sender 也忽略，避免影响去重与展示。
            Sender = kind == InboundKind.Clipboard
                ? null
                : string.IsNullOrWhiteSpace(Sender) ? null : Sender.Trim(),
            SentAt = Timestamp is { } timestamp && timestamp != default ? timestamp : receivedAt,
            ReceivedAt = receivedAt,
            Source = source,
            Kind = kind,
            SourceMessageId = string.IsNullOrWhiteSpace(Id) ? null : Id.Trim()
        };
        return true;
    }

    private static bool TryResolveKind(
        string? type,
        InboundKind defaultKind,
        out InboundKind kind,
        out string? error)
    {
        kind = defaultKind;
        error = null;

        if (string.IsNullOrWhiteSpace(type))
        {
            return true;
        }

        var trimmed = type.Trim();
        if (string.Equals(trimmed, SmsType, StringComparison.OrdinalIgnoreCase))
        {
            kind = InboundKind.Sms;
            return true;
        }

        if (string.Equals(trimmed, ClipboardType, StringComparison.OrdinalIgnoreCase))
        {
            kind = InboundKind.Clipboard;
            return true;
        }

        error = "unsupported type (expected \"sms\" or \"clipboard\")";
        return false;
    }
}

internal static class IngressJson
{
    public static readonly System.Text.Json.JsonSerializerOptions Options =
        new(System.Text.Json.JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = true
        };
}
