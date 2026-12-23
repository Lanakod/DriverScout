# Changelog

This project follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.1.0]

### Added

- Read-only Windows PnP scans with Device Manager codes, hardware IDs and driver details.
- Russian and English WinForms interface, system, light and dark themes, filters and manual ID lookup.
- Six built-in search providers, configurable HTTPS providers and offline TXT, CSV, JSON and HTML export.
- Single-file Windows x64 Portable and Lite builds with SHA256 checksums.

### Security

- Instance IDs are excluded from reports by default.
- Search links require explicit user action and use HTTPS. Exports escape HTML and guard CSV text against spreadsheet formulas.

[Unreleased]: https://github.com/Lanakod/DriverScout/compare/v0.1.0...master
[0.1.0]: https://github.com/Lanakod/DriverScout/releases/tag/v0.1.0
