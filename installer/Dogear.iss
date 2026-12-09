; Inno Setup script for Dogear. Built by installer\build.ps1, which passes the version and folders:
;   ISCC /DAppVersion=1.0.0 /DSourceDir=<published app> /DOutputDir=<dist> Dogear.iss
; Installs for the current user only (no admin prompt) into %LOCALAPPDATA%\Programs\Dogear.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
; Never change AppId: Windows uses it to recognise upgrades and the uninstaller.
AppId={{305247FD-F005-4AEC-8F0D-D311876FC7C3}
AppName=Dogear
AppVersion={#AppVersion}
AppVerName=Dogear {#AppVersion}
AppPublisher=Christopher Hakker
AppPublisherURL=https://github.com/kristof-haks/Dogear
AppSupportURL=https://github.com/kristof-haks/Dogear/issues
DefaultDirName={localappdata}\Programs\Dogear
DefaultGroupName=Dogear
DisableProgramGroupPage=yes
DisableDirPage=yes
DisableReadyPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir={#OutputDir}
OutputBaseFilename=Dogear-Setup-{#AppVersion}
SetupIconFile=..\Assets\Dogear.ico
UninstallDisplayIcon={app}\Dogear.exe
UninstallDisplayName=Dogear
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; Updating while the app runs: close it first (the last page offers to open it again).
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; An update replaces the whole app folder (old files from a previous version must not linger).
Type: filesandordirs; Name: "{app}\*"

[Icons]
Name: "{autoprograms}\Dogear"; Filename: "{app}\Dogear.exe"
Name: "{autodesktop}\Dogear"; Filename: "{app}\Dogear.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Dogear.exe"; Description: "Open Dogear"; Flags: nowait postinstall skipifsilent
; Started by Dogear's own "Update" (silently, with /FROMAPP): open Dogear again once the update is in.
Filename: "{app}\Dogear.exe"; Flags: nowait; Check: StartedFromApp

[UninstallRun]
; Close the app so its files can be removed (notes in %LOCALAPPDATA%\Dogear are kept).
; Only the copy installed here, never another Dogear.exe (e.g. one built from source).
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -Command ""Get-Process Dogear -ErrorAction SilentlyContinue | Where-Object {{ $_.Path -like '{app}\*' } | Stop-Process -Force; Start-Sleep -Milliseconds 500"""; Flags: runhidden; RunOnceId: "CloseApp"

[UninstallDelete]
Type: dirifempty; Name: "{app}"

[Code]
const RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

// True when Dogear started this installer to update itself (see Services\Updater.cs).
function StartedFromApp: Boolean;
var I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/FROMAPP') = 0 then Result := True;
end;

// The app's "Start when I sign in to Windows" setting writes a Run value. Remove it on uninstall, but only when it
// starts this installed copy (not, say, a copy built from source that uses the same value name).
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var Command: String;
begin
  if (CurUninstallStep = usUninstall) and RegQueryStringValue(HKCU, RunKey, 'Dogear', Command) then
    if Pos(Lowercase(ExpandConstant('{app}\Dogear.exe')), Lowercase(Command)) > 0 then
      RegDeleteValue(HKCU, RunKey, 'Dogear');
end;
