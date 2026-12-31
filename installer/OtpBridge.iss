; OtpBridge Inno Setup script
; Build with: ISCC.exe /DMyAppVersion=0.1.2 OtpBridge.iss
; Or run scripts\build-installer.ps1

#define MyAppName "OtpBridge"
#define MyAppExeName "OtpBridge.App.exe"
#ifndef MyAppVersion
  #define MyAppVersion "0.1.2"
#endif
#ifndef MyAppPublisher
  #define MyAppPublisher "Learner1998zsm"
#endif
#ifndef MyAppURL
  #define MyAppURL "https://github.com/Learner1998zsm/OtpBridge"
#endif
#ifndef MyAppPublishDir
  #define MyAppPublishDir "..\artifacts\publish\win-x64"
#endif
#ifndef MyAppOutputDir
  #define MyAppOutputDir "..\artifacts"
#endif

[Setup]
AppId={{A7C1E6B8-2F4D-4B7A-9C3E-6D5F8A1B2C3D}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
VersionInfoVersion={#MyAppVersion}.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoProductName={#MyAppName}
VersionInfoDescription=OtpBridge Setup
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
AllowNoIcons=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir={#MyAppOutputDir}
OutputBaseFilename=OtpBridge-Setup-{#MyAppVersion}-win-x64
SetupIconFile=..\src\OtpBridge.App\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
LicenseFile=..\LICENSE
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
AppMutex=Local\OtpBridge.SingleInstance
SetupLogging=yes
DisableWelcomePage=no

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "firewall"; Description: "添加 Windows 防火墙规则（局域网直连需要，仅专用网络）"; GroupDescription: "网络与集成："; Flags: checkedonce
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#MyAppPublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Comment: "iPhone 短信验证码同步到 Windows"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Comment: "iPhone 短信验证码同步到 Windows"; Tasks: desktopicon

[Run]
Filename: "netsh.exe"; Parameters: "advfirewall firewall add rule name=""OtpBridge LAN"" dir=in action=allow program=""{app}\{#MyAppExeName}"" profile=private enable=yes"; StatusMsg: "正在添加局域网防火墙规则..."; Flags: runhidden waituntilterminated; Tasks: firewall
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "netsh.exe"; Parameters: "advfirewall firewall delete rule name=""OtpBridge LAN"""; Flags: runhidden waituntilterminated; RunOnceId: "RemoveOtpBridgeFirewallRule"
