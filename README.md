# Dogear

[![Latest release](https://img.shields.io/github/v/release/kristof-haks/Dogear)](https://github.com/kristof-haks/Dogear/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Windows 10 | 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)

Fast, lightweight sticky notes for Windows. Notes stay right where you put them on the desktop, and a searchable notes list keeps everything in one place. You can edit notes in the list, dock it to the side of the screen, and optionally sync notes between PCs with OneDrive.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshot-dark.png">
  <img alt="The notes list next to two sticky notes on the desktop" src="docs/screenshot-light.png" width="800">
</picture>

## Requirements

64-bit Windows 10 (version 2004 or later) or Windows 11. Everything else is included.

## Installation

Get the installer from the [latest release](https://github.com/kristof-haks/Dogear/releases/latest):

| File | Use it to |
| --- | --- |
| `Dogear-Setup-<version>.exe` | Install for your account. No admin rights are needed, and it adds Dogear to the Start menu. |
| `Dogear-<version>-portable.zip` | Run without installing: unzip it anywhere and open `Dogear.exe`. |

When a newer version is out, Dogear offers it in the notes list, in Settings and in the tray icon's menu. Click **Update** to install it, or run the newer installer yourself; your notes are kept. The portable version opens the download page instead. To uninstall, go to **Settings → Apps → Installed apps → Dogear**. Uninstalling leaves your notes in `%LOCALAPPDATA%\Dogear`; delete that folder to remove them as well.

## Features

**Notes on your desktop**
- Borderless notes in seven colors, with light and dark themes that follow Windows or your choice.
- Autosave as you type, and reopen in the same place.
- Keep any note on top of other windows.
- Rich text: bold, italic, underline, strikethrough, bullet lists, images, and screenshots taken straight into a note.
- Checklists: press the bullet button again to turn bullets into tickable boxes; ticked items are struck through.
- Press Ctrl+Alt+N anywhere in Windows for a new note.

**One list for everything**
- Search all notes, with matches highlighted.
- Sort by last edited, date created, or your own drag-and-drop order.
- Edit notes right in the list; changes appear live in the desktop note.
- Dock the list to the left or right edge of the screen, and other windows make room for it.
- A tray icon keeps Dogear one click away, even with every window closed (you can turn it off in Settings).

**Organize and recover**
- Select several notes with Ctrl+click, Shift+click or Select all to recolor, export or delete them together.
- Export notes as Markdown files, one per note, with their bullets, checklists and formatting.
- Deleted notes go to the Trash and can be restored for 7 days.

**Sync between PCs (optional)**
- Turn on Sync to keep notes the same on every PC that uses the same OneDrive folder, or any folder another sync service keeps up to date.
- The newest edit wins, and each PC keeps its own window positions.
- A note deleted for good on one PC stays in the Trash on the others until its 7 days are up.

## Usage

Open Dogear from the Start menu, or run `Dogear.exe` from the portable zip. Press Ctrl+Alt+N for a new note.

### Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| Ctrl+Alt+N | New note from anywhere (while Dogear is running) |
| Ctrl+N | New note |
| Ctrl+W | Close note |
| Ctrl+D | Delete note (moves it to the Trash) |
| Ctrl+B / Ctrl+I / Ctrl+U | Bold / italic / underline |
| Ctrl+T | Strikethrough |
| Ctrl+Shift+L | Bullet list, then checklist, then plain text |
| Ctrl+F | Search the notes list |
| Ctrl+A | Select all cards in the list |
| Esc | Clear the selection |

## Privacy

Notes are stored only on your PC, in `%LOCALAPPDATA%\Dogear\notes.db`. The app has no accounts or telemetry.

Once a day, Dogear asks GitHub which version is the newest, and it downloads an update only when you click **Update**. Nothing about you or your notes is sent. To stop the daily check, turn off **Check for updates automatically** in Settings.

If you turn on Sync, each note is also written as a small `.json` file to the folder you choose, and your sync service (such as OneDrive) handles the rest.

## Development

### Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`winget install Microsoft.DotNet.SDK.10`). Visual Studio isn't needed.

```powershell
git clone https://github.com/kristof-haks/Dogear
cd Dogear
dotnet run
```

The app is built with WinUI 3 (Windows App SDK 2.7) and C#, and runs unpackaged. Close any running copy before rebuilding, because it locks the exe.

To test without touching your real notes, set the `DOGEAR_DATA` environment variable to another folder; that copy runs as its own instance.

### Running the tests

`.\tests\run.ps1` builds the app into a temp folder and runs the UI tests against it (`.\tests\run.ps1 tray sort` runs just those). Each test uses its own data folder, so your notes are never touched, and drives the app through UI Automation, so its windows appear on screen while it runs. GitHub runs the same build and tests on every pull request, except when only documentation changed.

### Releasing

Set `<Version>` in `Dogear.csproj`, move the `Unreleased` entries in `CHANGELOG.md` under that version, and merge both to `main` through a pull request. Then push a matching tag from the updated `main` (for example `git tag v1.1.0` and `git push origin v1.1.0`). The [Release workflow](.github/workflows/release.yml) builds the installer and portable zip and publishes them as a GitHub release. To build them locally, install [Inno Setup](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`) and run `installer\build.ps1`; the files are written to `dist\`.

## License

[MIT](LICENSE).
