namespace OtpBridge.Ingress;

public sealed record LanIngressOptions
{
    /// <summary>
    /// 监听地址。默认监听所有网卡；是否可从外网访问由 Windows 防火墙（仅专用网络）决定。
    /// </summary>
    public string BindAddress { get; init; } = "0.0.0.0";

    public int Port { get; init; } = 8765;

    public required string Token { get; init; }

    public int MaxBodyBytes { get; init; } = 8192;

    public int RateLimitPerMinute { get; init; } = 30;
}
