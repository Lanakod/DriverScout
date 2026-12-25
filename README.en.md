![DriverScout](assets/banner.svg)

# DriverScout

A portable Windows utility for finding drivers by hardware ID.

[Русский](README.md) | [English](README.en.md)

[![CI](https://github.com/Lanakod/DriverScout/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/Lanakod/DriverScout/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/Lanakod/DriverScout)](https://github.com/Lanakod/DriverScout/releases)
[![Total downloads](https://img.shields.io/github/downloads/Lanakod/DriverScout/total)](https://github.com/Lanakod/DriverScout/releases)
[![.NET 10 LTS](https://img.shields.io/badge/.NET-10%20LTS-512BD4?logo=dotnet)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![C# 14](https://img.shields.io/badge/C%23-14-68217A)](https://learn.microsoft.com/dotnet/csharp/whats-new/csharp-14)
[![Windows](https://img.shields.io/badge/Platform-Windows-0078D4)](#system-requirements)
[![x64](https://img.shields.io/badge/Architecture-x64-blue)](#system-requirements)
[![Portable](https://img.shields.io/badge/Portable-Yes-success)](https://github.com/Lanakod/DriverScout/releases)
[![MIT + NO CLAUDE](https://img.shields.io/badge/License-MIT%20%2B%20NO%20CLAUDE-red)](LICENSE)
[![No telemetry](https://img.shields.io/badge/Telemetry-None-success)](SECURITY.md)

**[Download the latest release](https://github.com/Lanakod/DriverScout/releases/latest)**

## About

DriverScout helps IT support staff find suitable drivers for problem devices. It reads Windows Device Manager status and opens search links in your default browser.

## Interface

Open **Device presence** in the additional actions menu. **Not present** lists retained registrations. A device disabled in Device Manager can still be present. Search and filters apply in both table and tree views.

After a PnP notification, press F5 to refresh. Automatic rescanning is opt-in for the session. Open the hardware event journal from the same menu. [Coverage, freshness and limitations](docs/PRESENCE.md)

**0.1.7 · Hardware Topology & Performance** is in review. Check Releases for published builds.

Use the toolbar above the list to switch table/tree (Ctrl+T), pick presence (Ctrl+Shift+P) and open local events (Ctrl+J). F5 refreshes local data or returns from an imported report. Text identifies the source and freshness. Automatic scanning is opt-in. [Performance results](docs/PERFORMANCE.md).

Choose **Devices by connection** (Ctrl+T). Search and filters keep ancestors visible. Use **↑ Parent** (Alt+↑) to move up one level. Select all devices for the broadest view. Advanced details show location paths and bus properties. [Scope and privacy](docs/TOPOLOGY.md)

In 0.1.5 open device details for Windows status and ID matches. Request installation history on demand. Decode multiple IDs offline, preview the destination and choose support card fields. Sort using column headers. Launch the GUI with `--no-save-settings` to suppress settings writes.

[Windows](docs/DIAGNOSTICS.md) · [CLI](docs/CLI.md) · [Performance](docs/PERFORMANCE.md)

<details><summary>Examples with synthetic data</summary>

![diagnostics](assets/screenshot-diagnostics.png)

![setupapi](assets/screenshot-setupapi.png)

![decoder](assets/screenshot-decoder.png)

![preview](assets/screenshot-preview.png)

![card](assets/screenshot-card.png)

</details>

![Offline PCI identification and driver search in the light theme](assets/screenshot-light.png)

![USB descriptor failure guidance in the dark theme on a synthetic device](assets/screenshot-dark.png)

![The About dialog with developer and build details](assets/screenshot-about.png)

![Imported hardware report and remote search target](assets/screenshot-remote.png)

![Comparison between two diagnostic snapshots](assets/screenshot-comparison.png)

## Features

- Automatic scans of present devices, a dedicated Code 28 category and problem filters.
- Hardware IDs, compatible IDs, device status, problem codes and installed driver details.
- Search full or shortened PCI, USB, HDAUDIO and HID IDs, a selected Compatible ID, a model from the database, or the computer model. The Windows device name stays visible.
- Embedded PCI and USB ID databases identify vendors, devices and exact PCI subsystem matches offline. A database match is a clue to the model. Official component and computer support links are shown separately when available.
- Statistics cards switch filters. Select a hardware or compatible ID, copy it and open a search provider from one panel.
- Local hints suggest what to check for common error codes and USB descriptor failures. [Device Manager error codes](https://support.microsoft.com/en-us/windows/hardware/drivers/error-codes-in-device-manager-in-windows).
- Import diagnostic reports, compare snapshots and queue several devices for manual search.
- Multi-ID manual lookup, clipboard and export. Russian and English interface, system, light and dark themes.

## Use cases

- Identify a missing network driver after reinstalling Windows and move the HTML report to a computer with internet access.
- Review Device Manager problems and use the dedicated filter for disabled devices.
- Paste hardware IDs from a remote computer into manual lookup.

## System requirements

Windows 10 and 11 x64 are the target platforms. Launch and scanning were verified on Windows 11 x64 build 26300. Lite requires the [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0). Portable bundles the runtime. DriverScout runs with standard user permissions and uses WinForms system rendering.

## Download

Check SHA256SUMS.txt and three CycloneDX inventories (*.cdx.json). After tag publication verify provenance using GitHub CLI. [Verification guide](docs/VERIFICATION.md)

    gh attestation verify DriverScout-x64.exe --repo Lanakod/DriverScout
    gh attestation verify DriverScout-x64-Lite.exe --repo Lanakod/DriverScout
    gh attestation verify DriverScout-cli-x64.exe --repo Lanakod/DriverScout

Files in the [latest published release](https://github.com/Lanakod/DriverScout/releases/latest):

- **DriverScout-x64.exe** — self-contained Portable build.
- **DriverScout-x64-Lite.exe** — compact build using the installed .NET Desktop Runtime.
- **DriverScout-cli-x64.exe** — self-contained command-line diagnostics.
- **SHA256SUMS.txt** — checksums. Compare them with `Get-FileHash -Algorithm SHA256 .\DriverScout*.exe`.

## Explore a saved tree

    .\\DriverScout-cli-x64.exe topology --input report.json --depth 3
    .\\DriverScout-cli-x64.exe topology --input report.json --device "#2" --format json

Numbers belong to the supplied snapshot only. File mode uses only the report. [CLI reference](docs/CLI.md) · [Release notes](docs/RELEASE-0.1.7.md).

## Quick start

1. Run the EXE and wait for the scan.
2. Select a device, an identifier and a search provider.
3. After installing a driver from the official source you selected, press F5 to rescan.

Ctrl+F focuses the device search, Ctrl+C copies the selected ID, and Ctrl+S opens export. Use `--manual` to open manual lookup without an initial scan. Optional preferences are stored in `driverscout.json` beside the application.

## Search providers

Google, Yandex, DuckDuckGo, Bing, Driver.ru (third-party catalog) and Microsoft Update Catalog (official source). Manual lookup lets you choose the target Windows version and architecture or omit either field. Microsoft Update Catalog and Driver.ru receive the raw ID. Add providers in Settings using an HTTPS template containing `{id}`. Check driver compatibility and signatures. Prefer the device manufacturer or Microsoft Update Catalog.

## Offline use

Scanning, filtering, configuration, link generation and export work offline. Opening search pages requires an internet connection.

## Remote diagnostics

On the target computer, export an **All devices** JSON report. Copy it to the administrator's computer and open it with Ctrl+O or drop it onto DriverScout. Pass its path at launch with `DriverScout-x64.exe --open report.json` to skip the initial scan. DriverScout uses the hardware and Windows metadata from the file. The report lists records captured at scan time.

Use **Compare** in More actions after rescanning locally, or choose **Compare two reports**. Device Instance IDs help pair rows. Imported matches remain uncertain. Enable **Group identical devices** or **Multiple selection** in the same menu. **Bulk actions** copies IDs and provider links, exports selected devices to HTML, and opens a manual queue with a processed mark.

## Automation

    .\DriverScout-cli-x64.exe scan --all --format json --output before.json
    .\DriverScout-cli-x64.exe scan --all --format json --output after.json
    .\DriverScout-cli-x64.exe compare --before before.json --after after.json
    .\DriverScout-cli-x64.exe scan --missing --format json --fail-on-missing
    $missingDriver = $LASTEXITCODE -eq 6

[CLI reference](docs/CLI.md) · [JSON compatibility](docs/REPORTS.md)

## Export

TXT, CSV, JSON (schema 3) and standalone HTML include scan metadata and identification details. Choose missing drivers, devices requiring attention (default), all problems, the current filter or all devices. HTML groups search links by query and labels official support sources. Device Instance IDs are included only when selected explicitly.

## Security and privacy

Scanning reads local data. Users choose when to open links and install drivers. DriverScout has no telemetry or background network requests. See the [security policy](SECURITY.md).

## Build

Install the .NET SDK 10.0.405 on Windows and run in PowerShell:

    ./scripts/build.ps1
    ./scripts/test.ps1
    ./scripts/publish.ps1

EXEs and SHA256 checksums appear in `artifacts/win-x64/`.

## Structure

- [DriverScout.App](src/DriverScout.App) — WinForms.
- [DriverScout.Windows](src/DriverScout.Windows) — Windows PnP scanning.
- [DriverScout.Cli](src/DriverScout.Cli) — CLI.
- [DriverScout.Core](src/DriverScout.Core) — identifiers, links, settings and reports.
- [Tests](tests/DriverScout.Tests), [scripts](scripts) and [GitHub Actions](.github/workflows).

## Report a problem

Use the [GitHub issue forms](https://github.com/Lanakod/DriverScout/issues/new/choose). Remove unique identifiers, serial numbers and personal information before posting.

## Contributing

See the [contribution guide](CONTRIBUTING.md) and [Code of Conduct](CODE_OF_CONDUCT.md).

## Developer

Maxim Malakhov (Lanakod), DevOps / NetOps. [Website](https://lanakod.com) · [GitHub](https://github.com/Lanakod).

## License

Source Available under the [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE). Embedded PCI and USB data use BSD-3-Clause. [Third-party notices](THIRD_PARTY_NOTICES.md) and Portable runtime licenses are available under About. [Windows .NET license terms](https://github.com/dotnet/core/blob/main/license-information-windows.md).
