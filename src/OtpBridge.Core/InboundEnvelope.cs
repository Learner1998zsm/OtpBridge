namespace OtpBridge.Core;

public enum IngressSource
{
    Lan,
    Relay
}

public enum InboundKind
{
    Sms,
    Clipboard
}

/// <summary>
/// 归一化后的入站内容。局域网 / 中继两条通道、短信 / 剪贴板两种内容类型都转换成这个模型后进入同一条处理管线。
/// </summary>
public sealed record InboundEnvelope
{
    public required string Text { get; init; }

    public string? Sender { get; init; }

    public DateTimeOffset SentAt { get; init; }

    public DateTimeOffset ReceivedAt { get; init; }

    /// <summary>传输通道；剪贴板同样可以经局域网或中继到达，因此不在这里区分内容类型。</summary>
    public IngressSource Source { get; init; }

    /// <summary>内容类型；缺省为短信，兼容旧入口与旧消息。</summary>
    public InboundKind Kind { get; init; } = InboundKind.Sms;

    public string? SourceMessageId { get; init; }
}
