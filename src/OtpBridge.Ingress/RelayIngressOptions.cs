namespace OtpBridge.Ingress;

public sealed record RelayIngressOptions
{
    public required Uri BaseUri { get; init; }

    public required string Topic { get; init; }

    public required string Token { get; init; }

    /// <summary>
    /// 首次连接时向 ntfy 请求补发的历史范围（例如 "12h"）；之后重连使用最后一条消息 ID。
    /// </summary>
    public string? InitialSince { get; init; } = "12h";

    public TimeSpan ReconnectMinDelay { get; init; } = TimeSpan.FromSeconds(1);

    public TimeSpan ReconnectMaxDelay { get; init; } = TimeSpan.FromSeconds(30);
}
