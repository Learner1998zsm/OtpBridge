namespace OtpBridge.App;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // AUMID 必须在任何 WPF / Windows App SDK 初始化之前设置。
        var hr = AppIdentity.Initialize();
        DiagnosticLog.Write($"AUMID init hr=0x{hr:X8} aumid={AppIdentity.AppUserModelId}");

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
