; NPS Pilot installer for Inno Setup 6+
; Build: iscc.exe installer\NpsPilot.iss
; The app must be published to dist\NpsPilot first (see README).

#define MyAppName "NPS Pilot"
#define MyAppVersion "1.4.6"
#define MyAppPublisher "宇梦科技"
#define MyAppExeName "NpsPilot.exe"
#define ProjectRoot ".."

[Setup]
AppId={{6A4E0E3B-7A78-4F35-B37B-0AA7F9C1C120}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL=https://blog.yumeng-kj.com/
AppSupportURL=https://d-jy.net/docs/nps/#/
DefaultDirName={autopf}\NPS Pilot
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#ProjectRoot}\dist
OutputBaseFilename=NpsPilot-Setup-{#MyAppVersion}
SetupIconFile={#ProjectRoot}\src\NpsPilot\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
ChangesAssociations=no

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："; Flags: unchecked

[Files]
Source: "{#ProjectRoot}\dist\NpsPilot\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{commonprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{commondesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "启动 NPS Pilot"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\core\npc.exe"; Parameters: "uninstall"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveNpcService"

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
function IsDotNet8DesktopInstalled: Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetSubkeyNames(HKLM, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if Pos('8.', Names[I]) = 1 then
        Result := True;
end;

function InitializeSetup: Boolean;
begin
  Result := True;
  if not IsDotNet8DesktopInstalled then
  begin
    if MsgBox('未检测到 .NET 8 Desktop Runtime。' + #13#10 +
              'NPS Pilot 需要该运行时才能启动。是否现在打开微软官方下载页面？',
              mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet/8.0', '', '', SW_SHOWNORMAL, ewNoWait, Result);
    Result := False;
  end;
end;
