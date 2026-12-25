# Changelog

This project follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.1.7] - Hardware Topology & Performance

### Русский

- Дерево PnP, сведения о подключении и отдельные режимы присутствия. Переключение таблицы и дерева, переход к родителю, охват и журнал доступны с панели.
- Уведомления PnP помечают локальные данные устаревшими. Автосканирование включается отдельно. При импорте события локального ПК не меняют отчёт.
- Команда topology строит дерево из снимка или локального сканирования. Ограничивайте глубину и выбирайте ветвь по номеру или имени.
- Отчёты и сравнение показывают охват и актуальность. Повторный экспорт сохраняет частичный охват. Поиск по большим таблицам объединяет быстрый ввод.
- Владелец Portable v0.1.7 (b544403) подтвердил физическое подключение и отключение USB и проверил перенос окна между мониторами с разным DPI. [Подробности](docs/RELEASE-0.1.7.md).

### English

- Use the keyboard-accessible toolbar to switch views, choose presence, navigate to the parent or open events. Keep the current row through searches and rescans when possible.
- Print a bounded topology tree from a local scan or report. Inspect coverage, freshness and connection context across report formats. Partial snapshots cannot prove fixes.
- Coalesce rapid search edits on large inventories. See docs/PERFORMANCE.md for results and limitations.
- The owner confirmed physical USB connection and disconnection and tested moving the window between monitors with different DPI settings in Portable v0.1.7 (b544403).

- Distinguish device presence from driver status. Browse registered devices explicitly and keep absent entries out of actionable counts.
- Track local PnP changes with a bounded in-memory journal, snapshot warnings and optional debounced rescans.
- Add presence evidence, coverage and freshness to schema 3. Compare different scan populations conservatively. Add scan --include-non-present and inspect counts.

- Browse Windows PnP connections with filtered ancestors, parent navigation and subtree issue counts. Show optional bus and location properties in advanced details.
- Preserve in-scope links in schema 3 JSON using report-local numbers. Include private connection details only with the instance ID option.

## [0.1.6] - Release Attestation Fix

- Generate distinct UUID URNs for all three CycloneDX inventories. Reject missing, malformed or duplicate serial numbers before attestation.
- GitHub Actions rejected the 0.1.5 SBOMs because they omitted serialNumber, an optional CycloneDX 1.6 field required by actions/attest. Publication stopped before a release was created.

## [0.1.5] - Unpublished

- Inspect native problem status, driver matches and bounded SetupAPI history offline.
- Decode IDs, preview search destinations and prepare support cards. Sort groups and suppress settings writes per session.
- Extend optional schema 3 data and CLI commands. Batch device rows to speed up large views.
- Lock build inputs, generate CycloneDX inventories and configure tag-only provenance and SBOM attestations.

## [0.1.4]

### Added

- Open legacy and current JSON reports through the toolbar, Ctrl+O, drag-and-drop or a launch argument.
- Compare local scans or two reports, retain a baseline in memory and export the changes.
- Group matching hardware and queue selected devices for manual search.
- Ship an x64 CLI for scanning, search URLs, report inspection and comparison.

### Changed

- JSON schema 3 preserves optional native and driver diagnostics, coverage, provenance and failed rescan metadata. The importer accepts unversioned reports and schema 2.
- The sharing profile excludes instance identifiers, driver keys and custom search URLs unless explicitly selected.

### Fixed

- Unknown device status has a count and a direct filter action. A failed rescan leaves the previous snapshot visible with its timestamp and failure reason.
- Component support checks subsequent hardware IDs and distinguishes driver catalogs, support pages and manufacturer contacts.
- Imported matches remain uncertain even when Instance IDs match.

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

[Unreleased]: https://github.com/Lanakod/DriverScout/compare/v0.1.7...dev
[0.1.7]: https://github.com/Lanakod/DriverScout/compare/v0.1.6...v0.1.7
[0.1.6]: https://github.com/Lanakod/DriverScout/compare/v0.1.5...v0.1.6
[0.1.5]: https://github.com/Lanakod/DriverScout/compare/v0.1.4...v0.1.5
[0.1.4]: https://github.com/Lanakod/DriverScout/compare/v0.1.3...v0.1.4
[0.1.3]: https://github.com/Lanakod/DriverScout/compare/v0.1.2...v0.1.3
[0.1.2]: https://github.com/Lanakod/DriverScout/compare/v0.1.1...v0.1.2
[0.1.1]: https://github.com/Lanakod/DriverScout/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/Lanakod/DriverScout/releases/tag/v0.1.0
