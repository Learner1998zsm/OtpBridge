using System.IO;
using Microsoft.Win32;

namespace OtpBridge.App;

/// <summary>
/// 判断当前进程是否由 Inno Setup 安装到 Program Files；便携版与开发运行都视为便携模式。
/// </summary>
internal static class InstallationInfo
{
    private const string UninstallKeyPath =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{A7C1E6B8-2F4D-4B7A-9C3E-6D5F8A1B2C3D}_is1";

    public static bool IsInstalledCopy()
    {
        var exeDirectory = NormalizeDirectory(Path.GetDirectoryName(Environment.ProcessPath ?? string.Empty));
        if (exeDirectory.Length == 0)
        {
            return false;
        }

        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var key = baseKey.OpenSubKey(UninstallKeyPath);
                    if (key?.GetValue("InstallLocation") is string location)
                    {
                        var installDirectory = NormalizeDirectory(location);
                        if (installDirectory.Length > 0 &&
                            string.Equals(installDirectory, exeDirectory, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
                catch
                {
                }
            }
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (string.IsNullOrEmpty(programFiles))
        {
            return false;
        }

        var defaultInstallDirectory = NormalizeDirectory(Path.Combine(programFiles, "OtpBridge"));
        return string.Equals(exeDirectory, defaultInstallDirectory, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim().Trim('"')));
        }
        catch
        {
            return string.Empty;
        }
    }
}
