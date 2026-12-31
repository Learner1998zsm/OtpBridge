namespace OtpBridge.Core;

public enum IngressSource
{
    Lan,
    Relay
}

/// <summary>
/// 归一化后的入站短信。两条入口（局域网 / 中继）都转换成这个模型后进入同一条处理管线。
/// </summary>
public sealed record InboundEnvelope
{
    public required string Text { get; init; }

    public string? Sender { get; init; }

    public DateTimeOffset SentAt { get; init; }

    public DateTimeOffset ReceivedAt { get; init; }

    public IngressSource Source { get; init; }

    public string? SourceMessageId { get; init; }
}
