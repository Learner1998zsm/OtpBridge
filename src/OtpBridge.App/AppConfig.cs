using System.Security.Cryptography;

namespace OtpBridge.App;

public sealed class AppConfig
{
    public bool LanEnabled { get; set; } = true;

    public int LanPort { get; set; } = 8765;

    public string LanToken { get; set; } = GenerateToken();

    public bool RelayEnabled { get; set; }

    public string RelayBaseUrl { get; set; } = string.Empty;

    public string RelayTopic { get; set; } = string.Empty;

    public string RelayToken { get; set; } = string.Empty;

    public string RelayInitialSince { get; set; } = "12h";

    public bool AutoClearClipboard { get; set; } = true;

    public int ClipboardClearSeconds { get; set; } = 60;

    public bool StartWithWindows { get; set; }

    public bool AutoCheckUpdates { get; set; } = true;

    public static AppConfig CreateDefault() => new();

    public static string GenerateToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    public AppConfig Clone() => (AppConfig)MemberwiseClone();
}
