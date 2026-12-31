using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OtpBridge.App;

/// <summary>
/// 配置存放在 %LocalAppData%\OtpBridge\config.json；两个 Token 用 DPAPI（当前用户）加密后保存。
/// </summary>
public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OtpBridge",
        "config.json");

    public bool Exists => File.Exists(FilePath);

    public AppConfig Load()
    {
        if (!File.Exists(FilePath))
        {
            return AppConfig.CreateDefault();
        }

        try
        {
            var dto = JsonSerializer.Deserialize<ConfigDto>(File.ReadAllText(FilePath)) ?? new ConfigDto();
            return dto.ToConfig();
        }
        catch
        {
            return AppConfig.CreateDefault();
        }
    }

    public void Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(FilePath, JsonSerializer.Serialize(ConfigDto.FromConfig(config), JsonOptions));
    }

    private static string Protect(string? plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return string.Empty;
        }

        var bytes = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(plainText),
            optionalEntropy: null,
            DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(bytes);
    }

    private static string Unprotect(string? protectedText)
    {
        if (string.IsNullOrEmpty(protectedText))
        {
            return string.Empty;
        }

        try
        {
            var bytes = ProtectedData.Unprotect(
                Convert.FromBase64String(protectedText),
                optionalEntropy: null,
                DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return string.Empty;
        }
    }

    private sealed class ConfigDto
    {
        public bool LanEnabled { get; set; } = true;

        public int LanPort { get; set; } = 8765;

        public string LanTokenProtected { get; set; } = string.Empty;

        public bool RelayEnabled { get; set; }

        public string RelayBaseUrl { get; set; } = string.Empty;

        public string RelayTopic { get; set; } = string.Empty;

        public string RelayTokenProtected { get; set; } = string.Empty;

        public string RelayInitialSince { get; set; } = "12h";

        public bool AutoClearClipboard { get; set; } = true;

        public int ClipboardClearSeconds { get; set; } = 60;

        public bool StartWithWindows { get; set; }

        public bool AutoCheckUpdates { get; set; } = true;

        public static ConfigDto FromConfig(AppConfig config) => new()
        {
            LanEnabled = config.LanEnabled,
            LanPort = config.LanPort,
            LanTokenProtected = Protect(config.LanToken),
            RelayEnabled = config.RelayEnabled,
            RelayBaseUrl = config.RelayBaseUrl,
            RelayTopic = config.RelayTopic,
            RelayTokenProtected = Protect(config.RelayToken),
            RelayInitialSince = config.RelayInitialSince,
            AutoClearClipboard = config.AutoClearClipboard,
            ClipboardClearSeconds = config.ClipboardClearSeconds,
            StartWithWindows = config.StartWithWindows,
            AutoCheckUpdates = config.AutoCheckUpdates
        };

        public AppConfig ToConfig() => new()
        {
            LanEnabled = LanEnabled,
            LanPort = LanPort is >= 1 and <= 65535 ? LanPort : 8765,
            LanToken = Unprotect(LanTokenProtected),
            RelayEnabled = RelayEnabled,
            RelayBaseUrl = RelayBaseUrl ?? string.Empty,
            RelayTopic = RelayTopic ?? string.Empty,
            RelayToken = Unprotect(RelayTokenProtected),
            RelayInitialSince = string.IsNullOrWhiteSpace(RelayInitialSince) ? "12h" : RelayInitialSince,
            AutoClearClipboard = AutoClearClipboard,
            ClipboardClearSeconds = ClipboardClearSeconds is >= 0 and <= 3600 ? ClipboardClearSeconds : 60,
            StartWithWindows = StartWithWindows,
            AutoCheckUpdates = AutoCheckUpdates
        };
    }
}
