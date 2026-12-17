#define MyAppName "حسابداری قرض‌الحسنه"
#define MyAppVersion "1.0.1"
#define MyAppPublisher "QardAccounting"
#define MyAppExeName "Accounting.Wpf.exe"
#define PublishDir "C:\Users\Farano\Desktop\QardAccounting\publish\win-x64"
#define OutputDirPath "C:\Users\Farano\Desktop\QardAccounting\installer"

[Setup]
AppId={{8F4E7C12-9B31-4A6D-B2D5-6C1E90A4F312}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\QardAccounting
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir={#OutputDirPath}
OutputBaseFilename=QardAccounting-Setup-{#MyAppVersion}-win-x64
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=yes
UninstallDisplayIcon={app}\{#MyAppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "ایجاد میانبر در دسکتاپ (Desktop)"; GroupDescription: "میانبرها:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "createdump.exe"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "اجرای {#MyAppName}"; Flags: nowait postinstall skipifsilent