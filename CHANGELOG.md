# Changelog

This project follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.1.4]

The comparison points to the development branch until `v0.1.4` is tagged.

### Added

- Open legacy and current JSON reports through the toolbar, Ctrl+O, drag-and-drop or a launch argument.
- Compare local scans or two reports, retain a baseline in memory and export the changes.
- Group matching hardware and queue selected devices for manual search.
- Ship an x64 CLI for scanning, search URLs, report inspection and comparison.

### Changed

- JSON schema 3 preserves snapshot coverage and provenance when reports are re-exported. The importer accepts unversioned reports and schema 2.

## [0.1.3]

### Added

- Offline PCI and USB ID databases with model and exact PCI subsystem matches, source metadata, and official component and OEM support links.
- HDAUDIO and HID query variants, model search, and optional Windows version and architecture in manual lookup.
- Export scopes, JSON schema 2, grouped HTML links, and scan metadata in all report formats.
- About dialog with developer profile, build details, copyable diagnostics, and bundled license notices.

### Changed

- Separate unavailable device status from driver problems and expose failed property reads in device diagnostics.
- Distinguish Ethernet and Wi-Fi with separate icons and tighten search panel spacing.

## [0.1.2]

### Added

- Local troubleshooting hints for Device Manager codes 10, 22, 28, 43 and 52 and USB descriptor failures.

### Changed

- Combined ID selection, copying and provider links in one compact panel above technical details.
- Narrowed the default device pane, moved About into More actions and fit the toolbar to its available width.
- Unified selection colors and improved status-bar contrast while using system colors in High Contrast.

## [0.1.1]

### Changed

- Redesigned the main window with interactive statistics, a color-coded device list and a scrollable structured device pane.
- Added direct hardware ID selection, compact query variants, per-provider link copying and clipboard confirmation.
- Unified light, dark and high-contrast styling across the main window and dialogs.

### Fixed

- Preserved the device, filter and search query on rescans. Text fields retain their standard copy shortcut when text is selected.

## [0.1.0]

### Added

- Read-only Windows PnP scans with Device Manager codes, hardware IDs and driver details.
- Russian and English WinForms interface, system, light and dark themes, filters and manual ID lookup.
- Six built-in search providers, configurable HTTPS providers and offline TXT, CSV, JSON and HTML export.
- Single-file Windows x64 Portable and Lite builds with SHA256 checksums.

### Security

- Instance IDs are excluded from reports by default.
- Search links require explicit user action and use HTTPS. Exports escape HTML and guard CSV text against spreadsheet formulas.

[Unreleased]: https://github.com/Lanakod/DriverScout/compare/v0.1.3...master
[0.1.4]: https://github.com/Lanakod/DriverScout/compare/v0.1.3...feat/remote-diagnostics
[0.1.3]: https://github.com/Lanakod/DriverScout/compare/v0.1.2...v0.1.3
[0.1.2]: https://github.com/Lanakod/DriverScout/compare/v0.1.1...v0.1.2
[0.1.1]: https://github.com/Lanakod/DriverScout/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/Lanakod/DriverScout/releases/tag/v0.1.0
