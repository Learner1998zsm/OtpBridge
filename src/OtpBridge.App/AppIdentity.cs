using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OtpBridge.App;

/// <summary>
/// 必须在首次接触 AppNotificationManager 之前设置进程 AUMID，否则 Windows App SDK 会用 exe 路径生成 AUMID。
/// </summary>
internal static class AppIdentity
{
    public const string AppUserModelId = "OtpBridge.Desktop";

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appUserModelId);

    public static int Initialize()
    {
        var hr = SetCurrentProcessExplicitAppUserModelID(AppUserModelId);

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppUserModelId}");
            key.SetValue("DisplayName", "OtpBridge");
            var executablePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(executablePath))
            {
                key.SetValue("IconUri", executablePath);
            }
        }
        catch
        {
        }

        return hr;
    }
}
