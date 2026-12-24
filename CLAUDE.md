# Dogear

Fast, lightweight sticky notes for Windows 10 and 11 (WinUI 3, C#).

## Commands

- Run: `$env:DOGEAR_DATA = "$env:TEMP\DogearDev"; dotnet run`
- Build as CI does (warnings are errors): `dotnet build -c Release -warnaserror`
- All UI tests: `.\tests\run.ps1`
- Some UI tests: `.\tests\run.ps1 tray sort`
- Installer and portable zip, into `dist\` (needs Inno Setup 6): `installer\build.ps1`

Building the app and running the tests needs the .NET 10 SDK.

## Project notes

- Always set `DOGEAR_DATA` when running the app from source. Without it, the app opens the user's real notes in `%LOCALAPPDATA%\Dogear`.
- A copy of Dogear running from `bin\` locks the exe and makes a build fail. It may be the user's own copy, so ask before closing it.
- The UI tests open windows on the desktop while they run.
- A new UI test must be added to `$tests` in `tests/run.ps1` and to a group in `.github/workflows/build.yml`, or CI won't run it. It must print `failures: 0` when it passes.
- `tests/run.ps1` patches `CardButtons` in `Controls/NoteCard.xaml` and `NoteCard.xaml.cs` by regex for the trash test. Update those patterns if that code changes.
- In a UI test, wait for a window to be gone before closing the next one. Windows App SDK 2.7 drops a close request sent to another window in the few milliseconds after a note that UI Automation has inspected is closed.
- `tests/ci/upgrade.ps1` installs and replaces Dogear, so it only runs on a GitHub runner.
- Installed copies update themselves from the latest GitHub release. Keep the asset names `Dogear-Setup-<version>.exe` and `SHA256SUMS.txt`, and keep the `AppId` in `installer/Dogear.iss` the same as `UninstallKey` in `Services/Updater.cs`.
- The Release workflow only writes download instructions in the release notes. Add what's new by hand.
