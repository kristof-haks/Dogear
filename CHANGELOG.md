# Changelog

All notable changes to this project are listed here. The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and version numbers follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [1.3.1] - 2026-12-24

### Changed

- A note deleted for good on one PC stays in the Trash on your other synced PCs until its 7 days are up.

### Fixed

- A synced note saved with a date far in the future, for example while a PC's clock was wrong, no longer blocks later edits.

### Security

- Links in pasted and synced notes become plain text, because a link can show one address and open another.

## [1.3.0] - 2026-12-24

### Changed

- Dogear now runs on .NET 10 and Windows App SDK 2.7, which still get security fixes.

## [1.2.2] - 2026-12-09

### Fixed

- With more than one monitor, the docked notes list comes back on the monitor it was docked on.

## [1.2.1] - 2026-12-09

### Fixed

- Minimizing the docked notes list works from the Minimize button, the taskbar icon and Win+Down.

## [1.2.0] - 2026-12-09

### Added

- A daily check for a newer version, which can be turned off in Settings. Dogear installs the update when you click **Update**.
- The version number and a **Check for updates** link in Settings → About.

## [1.1.0] - 2026-12-09

### Added

- Checklists.
- A tray icon, which can be turned off in Settings.
- Ctrl+Alt+N opens a new note from anywhere in Windows.
- Export notes as Markdown files.

### Fixed

- Card animations no longer stop after the docked list is resized.
- Installing an update closes a running Dogear cleanly.

## [1.0.0] - 2026-12-08

First release.

[Unreleased]: https://github.com/kristof-haks/Dogear/compare/v1.3.1...HEAD
[1.3.1]: https://github.com/kristof-haks/Dogear/compare/v1.3.0...v1.3.1
[1.3.0]: https://github.com/kristof-haks/Dogear/compare/v1.2.2...v1.3.0
[1.2.2]: https://github.com/kristof-haks/Dogear/compare/v1.2.1...v1.2.2
[1.2.1]: https://github.com/kristof-haks/Dogear/compare/v1.2.0...v1.2.1
[1.2.0]: https://github.com/kristof-haks/Dogear/compare/v1.1.0...v1.2.0
[1.1.0]: https://github.com/kristof-haks/Dogear/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/kristof-haks/Dogear/releases/tag/v1.0.0
