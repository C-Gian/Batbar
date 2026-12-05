; batbar installer (Inno Setup 6). Built by .github/workflows/release.yml.
; Per-user install: no administrator rights needed.
;
; Build by hand:  ISCC.exe /DAppVersion=0.1.0 /DPublishDir=..\publish installer\batbar.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish"
#endif

#define AppName "batbar"
#define AppExe "batbar.exe"

[Setup]
AppId={{6F3D2A9B-4C1E-4B8E-9A57-2D0C6B1E7A43}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=C-Gian
AppPublisherURL=https://github.com/C-Gian/Batbar
AppSupportURL=https://github.com/C-Gian/Batbar/issues
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=batbar-setup-{#AppVersion}
SetupIconFile=..\src\Batbar.App\Assets\batbar.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
CloseApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"

[CustomMessages]
en.AutoStart=Start batbar when Windows starts
it.AutoStart=Avvia batbar all'avvio di Windows
en.LaunchNow=Start batbar now
it.LaunchNow=Avvia batbar adesso

[Tasks]
Name: "autostart"; Description: "{cm:AutoStart}"

[Files]
Source: "{#PublishDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"

[Registry]
; Same value the app's "Start with Windows" option uses, removed on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "batbar"; ValueData: """{app}\{#AppExe}"""; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchNow}"; Flags: nowait postinstall skipifsilent
; In-app update: batbar runs this setup with /VERYSILENT /relaunch=1, then this starts the new version.
Filename: "{app}\{#AppExe}"; Parameters: "--after-update"; Flags: nowait; Check: ShouldRelaunch

[UninstallRun]
; Close the running batbar cleanly (it gives the taskbar space back) before removing files.
Filename: "{app}\{#AppExe}"; Parameters: "--exit"; Flags: runhidden waituntilterminated; RunOnceId: "ExitBatbar"

[Code]
// True when started by batbar's in-app updater ("/relaunch=1").
function ShouldRelaunch: Boolean;
begin
  Result := ExpandConstant('{param:relaunch|0}') = '1';
end;

// Before installing/updating: close the running batbar cleanly.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  Exe: String;
begin
  Result := '';
  Exe := ExpandConstant('{app}\{#AppExe}');
  if FileExists(Exe) then
    Exec(Exe, '--exit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

// After uninstalling: remove the "Start with Windows" value even if it was set from the app's menu.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'batbar');
end;
