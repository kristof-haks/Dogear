; Inno Setup script for Sticky Notes. Built by installer\build.ps1, which passes the version and folders:
;   ISCC /DAppVersion=1.0.0 /DSourceDir=<published app> /DOutputDir=<dist> StickyNotes.iss
; Installs for the current user only (no admin prompt) into %LOCALAPPDATA%\Programs\Sticky Notes.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
; Never change AppId: Windows uses it to recognise upgrades and the uninstaller.
AppId={{6F2C3B4E-8E1D-4C55-9C1B-5A7B2E9D41F3}
AppName=Sticky Notes
AppVersion={#AppVersion}
AppVerName=Sticky Notes {#AppVersion}
AppPublisher=kristof-haks
AppPublisherURL=https://github.com/kristof-haks/StickyNotes
AppSupportURL=https://github.com/kristof-haks/StickyNotes/issues
DefaultDirName={localappdata}\Programs\Sticky Notes
DefaultGroupName=Sticky Notes
DisableProgramGroupPage=yes
DisableDirPage=yes
DisableReadyPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir={#OutputDir}
OutputBaseFilename=StickyNotes-Setup-{#AppVersion}
SetupIconFile=..\Assets\StickyNotes.ico
UninstallDisplayIcon={app}\StickyNotes.exe
UninstallDisplayName=Sticky Notes
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; Updating while the app runs: close it first (and offer to start it again after).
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
Name: "{autoprograms}\Sticky Notes"; Filename: "{app}\StickyNotes.exe"
Name: "{autodesktop}\Sticky Notes"; Filename: "{app}\StickyNotes.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\StickyNotes.exe"; Description: "Open Sticky Notes"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Close the app so its files can be removed (notes in %LOCALAPPDATA%\StickyNotes are kept).
; Only the copy installed here, never another StickyNotes.exe (e.g. one built from source).
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -Command ""Get-Process StickyNotes -ErrorAction SilentlyContinue | Where-Object {{ $_.Path -like '{app}\*' } | Stop-Process -Force; Start-Sleep -Milliseconds 500"""; Flags: runhidden; RunOnceId: "CloseApp"

[UninstallDelete]
Type: dirifempty; Name: "{app}"

[Code]
const RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

// The app's "Start when I sign in to Windows" setting writes a Run value. Remove it on uninstall, but only when it
// starts this installed copy (not, say, a copy built from source that uses the same value name).
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var Command: String;
begin
  if (CurUninstallStep = usUninstall) and RegQueryStringValue(HKCU, RunKey, 'StickyNotes', Command) then
    if Pos(Lowercase(ExpandConstant('{app}\StickyNotes.exe')), Lowercase(Command)) > 0 then
      RegDeleteValue(HKCU, RunKey, 'StickyNotes');
end;
