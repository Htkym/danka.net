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
CloseApplications=yes
RestartApplications=no
DefaultDirName={userpf}\Danka.NET
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#AppExe}
WizardStyle=modern dynamic
Compression=lzma2
SolidCompression=yes
#ifdef SignRelease
SignTool=danka
SignedUninstaller=yes
#endif

[Languages]
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Excludes: "{#AppExe}"; Flags: ignoreversion recursesubdirs
#ifdef SignRelease
Source: "{#Payload}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion signonce
#else
Source: "{#Payload}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
#endif
Source: "{#AppIcon}"; DestDir: "{app}\Assets"; Flags: ignoreversion
Source: "..\..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "ThirdPartyNotices.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion

[Icons]
Name: "{userdesktop}\Danka.NET"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{userprograms}\Danka.NET"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,Danka.NET}"; Flags: nowait postinstall skipifsilent

[Code]
var
  Previous: TStringList;
  Legacy: AnsiString;

function FileDigest(List: TStringList; Name: String): String;
var
  I, Prefix: Integer;
begin
  Result := '';
  Prefix := Length(Name) + 1;
  for I := 0 to List.Count - 1 do
    if CompareText(Copy(List[I], 1, Prefix), Name + '=') = 0 then
    begin
      Result := Copy(List[I], Prefix + 1, 64);
      Exit;
    end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Folder, Path, Digest: String;
  Current: TStringList;
  Entry: TFindRec;
begin
  Folder := ExpandConstant('{app}\');
  if (CurStep = ssInstall) and FileExists(Folder + '{#AppExe}') then
  begin
    Previous := TStringList.Create;
    if FileExists(Folder + 'Danka.NET.binaries') then
      Previous.LoadFromFile(Folder + 'Danka.NET.binaries')
    else
      LoadStringFromFile(Folder + 'Danka.NET.UI.WinUI.deps.json', Legacy);
  end;
  if (CurStep <> ssPostInstall) or (Previous = nil) then Exit;
  Current := TStringList.Create;
  try
    Current.LoadFromFile(Folder + 'Danka.NET.binaries');
    if FindFirst(Folder + '*.dll', Entry) then
    try
      repeat
        Path := Folder + Entry.Name;
        if ((Entry.Attributes and (FILE_ATTRIBUTE_DIRECTORY or FILE_ATTRIBUTE_REPARSE_POINT)) = 0)
          and (FileDigest(Current, Entry.Name) = '') then
        begin
          Digest := FileDigest(Previous, Entry.Name);
          if ((Digest <> '') and (CompareText(Digest, GetSHA256OfFile(Path)) = 0))
            or (Pos('"' + Entry.Name + '":', String(Legacy)) > 0)
            or (Pos('/' + Entry.Name + '":', String(Legacy)) > 0) then
            if not DeleteFile(Path) then RaiseException('旧版のファイルを削除できませんでした。' + Path);
        end;
      until not FindNext(Entry);
    finally
      FindClose(Entry);
    end;
  finally
    Current.Free;
    Previous.Free;
  end;
end;
