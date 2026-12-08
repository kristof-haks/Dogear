# Sticky Notes

A desktop sticky notes app for Windows 11: lightweight colored notes that stay where you put them, plus a notes list you can search, edit in, and dock to the side of the screen. WinUI 3 / Windows App SDK 1.6, C#, .NET 8, unpackaged.

An independent app, not affiliated with Microsoft or its Sticky Notes app. MIT licensed (see [LICENSE](LICENSE)).

## Install

1. Open the [latest release](https://github.com/kristof-haks/StickyNotes/releases/latest) and download `StickyNotes-Setup-<version>.exe`.
2. Run it. If Windows says *"Windows protected your PC"*, click **More info**, then **Run anyway**. The installer isn't code-signed yet, so Windows doesn't recognise it.
3. That's it: it installs for your account only (no admin needed), adds **Sticky Notes** to the Start menu, and opens it.

Nothing else is needed: .NET and the Windows App SDK are included. Requires 64-bit Windows 10 (version 2004 or later) or Windows 11.

**Without installing:** download `StickyNotes-<version>-portable.zip` instead, unzip it anywhere and run `StickyNotes.exe`.

**Updating:** run the newer installer; it replaces the old version and keeps your notes.

**Uninstalling:** Settings → Apps → Installed apps → Sticky Notes → Uninstall. Your notes stay in `%LOCALAPPDATA%\StickyNotes` (delete that folder to remove them too).

## Build and run

Requires the .NET 8 SDK (`winget install Microsoft.DotNet.SDK.8`). Visual Studio is not needed.

```powershell
git clone https://github.com/kristof-haks/StickyNotes
cd StickyNotes
dotnet build
dotnet run
```

Or launch the built exe directly:
`bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\StickyNotes.exe`

Close the app before rebuilding; a running copy locks the exe.

## Features

- **Notes**: borderless colored windows. When focused, the header shows `+` (new note), pin (keep on top), `…` (color, notes list, delete) and `✕`. When unfocused, the header shrinks to a thin color strip. Notes autosave as you type and reopen where they were. Closing an empty note throws it away.
- **Formatting**: bold, italic, underline, strikethrough, bullets, images and screenshots. Pasted text keeps that formatting but takes on the note's font, size and color. Pasted images (e.g. from Win+Shift+S) go in as pictures.
- **Colors**: yellow, green, pink, purple, blue, gray, charcoal. There is a pastel light mode and a dark mode; Settings → Color chooses Light, Dark or your Windows mode.
- **Notes list**: one card per note. The sort button orders them by last edited (the default), date created, or your own order (drag cards to rearrange). The search box filters notes and highlights matches. A folded corner marks notes that are open on the desktop.
- **Editing in the list**: click a card (or `+`) to edit it right in the list. The mini toolbar has formatting, image, screenshot and ✓. A card's `…` button, or right-clicking it, gives color, open/close, select and delete; ↗ opens the note on the desktop. Edits sync live with the desktop note. Turn off Settings → "Edit notes right in this list" to have clicks open desktop notes instead.
- **Select several**: Ctrl+click, Shift+click, or Select from a card's menu; Ctrl+A or Select all selects every card. The bar at the bottom deletes the selection, and right-clicking a selected card recolors them all.
- **Trash**: deleting a note (menu, Ctrl+D, or a selection) moves it to the Trash, the bin button next to Sort. Notes there can be restored for 7 days, then are deleted for good. Settings → "Confirm before deleting" asks first.
- **Screenshot**: the camera button in the list makes a new note from a snip; the camera button in a note inserts one. It uses Windows' snipping overlay, so the snip also lands on the clipboard.
- **Dock**: the dock button docks the list to the left or right edge of its monitor. Other windows make room for it. The dock is remembered across restarts, and undocking returns the list to its floating spot.
- **Keep on top**: the pin in a note's header. Outline means off, filled means on.
- **Sync** (optional, off by default): Settings → Sync keeps notes the same on every PC that syncs with the same OneDrive folder (or any folder another sync app keeps in step). Each note is a small file there; the newest change wins. Where notes sit on the desktop stays per PC.
- **Start with Windows**: Settings → "Start when I sign in to Windows".
- **Keyboard**: Ctrl+N new note, Ctrl+W close, Ctrl+D delete, Ctrl+B/I/U, Ctrl+T strikethrough, Ctrl+Shift+L bullets, Ctrl+F search in the list, Ctrl+A select all cards, Esc clear the selection.

## Data

Notes are stored on your PC in `%LOCALAPPDATA%\StickyNotes\`, and nowhere else unless you turn on Sync:
- `notes.db`: SQLite (notes as RTF + plain text, color, window bounds, open/pinned state, trash; settings)
- `error.log`: unhandled errors, if any

With Sync on, each note is also saved as a `.json` file in the sync folder you chose.

Delete the folder to start fresh. Set the `STICKYNOTES_DATA` environment variable to use a different folder (handy for testing without touching your real notes); that copy runs as its own instance.

The app icon is generated by `tools\make-icon.ps1`.

## Releasing

1. Set `<Version>` in `StickyNotes.csproj` (e.g. `1.1.0`) and commit.
2. Tag and push: `git tag v1.1.0` then `git push origin v1.1.0`.

The Release workflow (`.github/workflows/release.yml`) builds the installer and portable zip and publishes them as a GitHub release. To check the build first without publishing, run the workflow by hand (Actions → Release → Run workflow) and download its artifact. To build them locally instead, install Inno Setup (`winget install JRSoftware.InnoSetup`) and run `installer\build.ps1`; the files land in `dist\`.
