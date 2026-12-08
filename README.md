# Sticky Notes

[![Latest release](https://img.shields.io/github/v/release/kristof-haks/StickyNotes)](https://github.com/kristof-haks/StickyNotes/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Windows 10 | 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)

Fast, lightweight sticky notes for Windows. Notes stay right where you put them on the desktop, and a searchable notes list keeps everything in one place. You can edit notes in the list, dock it to the side of the screen, and optionally sync notes between PCs with OneDrive.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshot-dark.png">
  <img alt="The notes list next to two sticky notes on the desktop" src="docs/screenshot-light.png" width="800">
</picture>

## Download

Get the installer from the [latest release](https://github.com/kristof-haks/StickyNotes/releases/latest):

| File | Use it to |
| --- | --- |
| `StickyNotes-Setup-<version>.exe` | Install for your account. No admin rights are needed, and it adds Sticky Notes to the Start menu. |
| `StickyNotes-<version>-portable.zip` | Run without installing: unzip it anywhere and open `StickyNotes.exe`. |

Requires 64-bit Windows 10 (version 2004 or later) or Windows 11. Everything else is included.

To update, run the newer installer; your notes are kept. To uninstall, go to **Settings → Apps → Installed apps → Sticky Notes**. Uninstalling leaves your notes in `%LOCALAPPDATA%\StickyNotes`; delete that folder to remove them as well.

## Features

**Notes on your desktop**
- Borderless notes in seven colors, with light and dark themes that follow Windows or your choice.
- Autosave as you type, and reopen in the same place.
- Keep any note on top of other windows.
- Rich text: bold, italic, underline, strikethrough, bullet lists, images, and screenshots taken straight into a note.

**One list for everything**
- Search all notes, with matches highlighted.
- Sort by last edited, date created, or your own drag-and-drop order.
- Edit notes right in the list; changes appear live in the desktop note.
- Dock the list to the left or right edge of the screen, and other windows make room for it.

**Organize and recover**
- Select several notes with Ctrl+click, Shift+click or Select all to recolor or delete them together.
- Deleted notes go to the Trash and can be restored for 7 days.

**Sync between PCs (optional)**
- Turn on Sync to keep notes the same on every PC that uses the same OneDrive folder, or any folder another sync service keeps up to date.
- The newest edit wins, and each PC keeps its own window positions.

### Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| Ctrl+N | New note |
| Ctrl+W | Close note |
| Ctrl+D | Delete note (moves it to the Trash) |
| Ctrl+B / Ctrl+I / Ctrl+U | Bold / italic / underline |
| Ctrl+T | Strikethrough |
| Ctrl+Shift+L | Bullet list |
| Ctrl+F | Search the notes list |
| Ctrl+A | Select all cards in the list |
| Esc | Clear the selection |

## Privacy

Notes are stored only on your PC, in `%LOCALAPPDATA%\StickyNotes\notes.db`. The app has no accounts, telemetry or network access of its own. If you turn on Sync, each note is also written as a small `.json` file to the folder you choose, and your sync service (such as OneDrive) handles the rest.

## Building from source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (`winget install Microsoft.DotNet.SDK.8`). Visual Studio isn't needed.

```powershell
git clone https://github.com/kristof-haks/StickyNotes
cd StickyNotes
dotnet run
```

The app is built with WinUI 3 (Windows App SDK 1.6) and C#, and runs unpackaged. Close any running copy before rebuilding, because it locks the exe.

To test without touching your real notes, set the `STICKYNOTES_DATA` environment variable to another folder; that copy runs as its own instance.

### Releasing

Set `<Version>` in `StickyNotes.csproj`, commit, then push a matching tag (for example `git tag v1.1.0` and `git push origin v1.1.0`). The [Release workflow](.github/workflows/release.yml) builds the installer and portable zip and publishes them as a GitHub release. To build them locally, install [Inno Setup](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`) and run `installer\build.ps1`; the files are written to `dist\`.

## License

[MIT](LICENSE). Sticky Notes is an independent project and is not affiliated with Microsoft.
