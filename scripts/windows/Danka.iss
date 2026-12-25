#define AppExe "Danka.NET.UI.WinUI.exe"
#define AppIcon "..\..\src\Danka.NET.UI.WinUI\Assets\AppIcon.ico"

[Setup]
AppId=Htkym.Danka.NET
AppName=Danka.NET
AppVersion={#AppSemVer}
AppPublisher=Htkym
AppSupportURL=https://htkym.github.io/danka.net/
AppUpdatesURL=https://github.com/Htkym/danka.net/releases
VersionInfoVersion={#NumericVersion}
VersionInfoTextVersion={#AppSemVer}
SetupIconFile={#AppIcon}
SetupArchitecture=x64
MinVersion=10.0.17763
PrivilegesRequired=lowest
DefaultDirName={userpf}\Danka.NET
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#AppExe}
WizardStyle=modern dynamic
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "{#AppIcon}"; DestDir: "{app}\Assets"; Flags: ignoreversion
Source: "..\..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "ThirdPartyNotices.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Danka.NET"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,Danka.NET}"; Flags: nowait postinstall skipifsilent
