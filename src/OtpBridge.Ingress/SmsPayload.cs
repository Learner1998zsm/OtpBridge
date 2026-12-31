using System.Text.Json.Serialization;
using OtpBridge.Core;

namespace OtpBridge.Ingress;

/// <summary>
/// iPhone 快捷指令与 ntfy 中继共用的短信 JSON 载荷。
/// </summary>
public sealed record SmsPayload
{
    public const int MaxTextLength = 4000;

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
        out string? error)
    {
        if (string.IsNullOrWhiteSpace(Text))
        {
            envelope = null;
            error = "text is required";
            return false;
        }

        var text = Text.Trim();
        if (text.Length > MaxTextLength)
        {
            envelope = null;
            error = $"text is too long (max {MaxTextLength} characters)";
            return false;
        }

        envelope = new InboundEnvelope
        {
            Text = text,
            Sender = string.IsNullOrWhiteSpace(Sender) ? null : Sender.Trim(),
            SentAt = Timestamp is { } timestamp && timestamp != default ? timestamp : receivedAt,
            ReceivedAt = receivedAt,
            Source = source,
            SourceMessageId = string.IsNullOrWhiteSpace(Id) ? null : Id.Trim()
        };
        error = null;
        return true;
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
