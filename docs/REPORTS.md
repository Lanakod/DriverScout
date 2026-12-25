# Diagnostic JSON reports

Readers accept UTF-8 with or without a BOM. Import recognizes the unversioned layout from v0.1.0–v0.1.2, schema 2 from v0.1.3, and schema 3 from v0.1.4. Unversioned reports are treated as partial problem-device lists. For schema 2, the all scope indicates a complete device list as observed by the scanner. Unrecognized explicit schema versions are rejected.

| Field in schema 3 | Meaning |
| --- | --- |
| schemaVersion | Integer 3 |
| appVersion, scannedAt | Exporting version and scan timestamp, when available |
| source | local or imported |
| scope | all, missingDriver, actionable, allProblems or currentFilter |
| isComplete, scanCompleted | Whether the included rows cover the full scan, and whether the scan completed when that is known |
| originalScope, originalAppVersion | Original report provenance on re-export, when available |
| computer | Observed Windows version, architecture, manufacturer and model |
| target, summary | Export search target and counts for the included rows |
| devices | Device names, classes, Hardware IDs, Compatible IDs, state, and optional Problem Code |
| failedAttempt | Optional stale-snapshot marker with attemptedAt (ISO 8601), reason (windowsApi, accessDenied, dataRead or invalidData) and optional signed errorCode. scannedAt remains the last successful scan. |
| devices[].driverProvider, driverVersion, driverInf | Optional observed driver properties. An empty string represents a recorded empty value. |
| devices[].dnStatus, configRet | Optional unsigned 32-bit Windows status flags and CONFIGRET result. Zero is an observed value. |
| devices[].disappeared | Optional boolean. Absent means the report did not record a disappearance check. |
| devices[].propertyIssues | Optional array of property, state and signed error values. An empty array records that no issues were captured. |
| devices[].instanceId, driverKey | Independent export opt-ins. Fields appear only when available. |

Device states are missingDriver, problem, disabled, healthy and unknown. Readers preserve missing timestamps, version information, native status and instance IDs. Diagnostic fields added to schema 3 are optional, including when re-exporting older reports. A failed rescan leaves the previous successful snapshot intact. TXT, HTML and CSV also show the failed attempt. A stale CSV with no selected devices contains one metadata-only row with empty device columns. Imported display names are data. DriverScout rebuilds identification and URLs from its embedded ID databases and configured providers. An exported search target is separate from the machine metadata that determines the target during import.

A baseline stays in memory. An absent row in a partial report cannot establish a fix. Reports without Instance IDs can suggest matches by class and normalized hardware IDs. Ambiguous or hardware-only matches are marked uncertain. Imported matches remain uncertain even when the Instance ID and computer metadata agree. Only local comparisons from the same session can confirm a fix.

To bound resource use, the importer accepts files up to 16 MiB, 10,000 rows, 128 IDs per ID array, 4,096 characters per consumed string and a JSON nesting depth of 16 and one million JSON tokens. It rejects duplicate properties and control characters in consumed strings. Each report requires a computer object and devices array. Each device requires a string name and hardwareIds array. The importer ignores persisted links, HTML, and claims about support sites.

The sharing profile excludes Instance IDs, DriverKey, recognized serial-bearing identifiers and URLs from custom search templates by default. These categories have separate opt-ins. Review device labels and other free text before sharing because it can still contain identifying details. Import ignores links even when explicitly included in an export.

Support links carry a page kind independently of whether the source is the component maker or the computer OEM. Acer offers a driver catalog, MediaTek describes its customer services, and ASMedia publishes manufacturer contacts. [Acer drivers](https://www.acer.com/us-en/support/drivers-and-manuals) · [MediaTek customer services](https://www.mediatek.com/sustainability/global-presence/customer-services) · [ASMedia contacts](https://www.asmedia.com.tw/contactus.html)

[CLI reference](CLI.md)
## Optional schema 3 extensions in 0.1.5

Each device may carry diagnostics with problemStatus (unsigned NTSTATUS), matchingDeviceId, driverRank (unsigned), driverDate, driverDescription, driverInfSection, busReportedDeviceDescription, deviceService and statusMessage. Preserve zero separately from missing. Match classification is derived against captured IDs. See [field interpretation](DIAGNOSTICS.md).

Optional installation contains origin (Local or Supplied), checkedAt, state (Found, NotFound, Unavailable or MissingInstance), limited, optional manualInstance, last and lastCompleted. Attempts contain started, ended, outcome (Success, Failed, Incomplete or Unknown), exitCode, infFiles, warnings, errors, codes and limited. Timestamps within attempts use source wall time. The separately enabled sanitizedExcerpt retains restricted diagnostic markers only. Raw log sections and log paths stay outside the report. Imported history describes a past observation. Absent extensions in earlier reports supply no Windows evidence.

## Optional schema 3 connection data

See [PnP interpretation](TOPOLOGY.md). Each device may have a flat topology object. Earlier snapshots have no recorded connections. Import forces report origin, even when the file claims to be local. No native lookup supplements an imported link.

- nodeId and parentNodeId are positive report-local integers (1–10,000). Each row has at most one parent. Export renumbers the selected rows. A local number is meaningless across files and cannot identify the computer.
- parentOutside indicates a missing reference, including a parent excluded by scope. Missing data cannot prove physical absence. Unresolved, duplicate and cyclic relationships are detached. Depth is capped at 128 edges. Re-export retains only resolved links and the outside marker.
- enumeratorName (known buses), busTypeGuid (GUID), busNumber, address and removalPolicy (unsigned 32-bit) can be included by default. Numeric values are native bus properties.
- parentInstanceId, containerId (GUID), locationInfo, locationPaths (string array) and arbitrary enumerator text require explicit Instance ID inclusion. Treat these as sensitive. The default profile can still reveal device combinations, relationships and free-form text.
- The existing file, array, string and JSON nesting limits apply. Parent links never use hardware identifiers, device names, container IDs or imported paths.

## Device presence and freshness (schema 3)

[Device presence](PRESENCE.md) describes the local evidence rules. The following extensions are optional. Missing values in older reports map to unknown or null. Reported coverage describes enumeration before scope, search and status filtering. A complete present-only report cannot stand in for all registrations.

| Property | Values and interpretation |
|---|---|
| devices[].presence | unknown, present, notPresent. Keep state, problemCode and disappeared independent. |
| devices[].presenceSource | unknown, presentSet, isPresent or configurationManager. The property is direct evidence. The other known sources provide positive fallback evidence only. |
| scanCoverage | unknown, presentOnly or allRegistered |
| snapshotFreshness | unknown, current, hardwareChanged, scanFailed or scanning. A recorded failure takes precedence over a claim of current data. |
| lastHardwareChangeAt | Optional ISO 8601 timestamp of the most recent local notification. Exported without the journal or notification IDs. |
| presenceCounts | Counts for emitted rows. Inspect recomputes them from devices, independently of any supplied totals. |

Imported values are claims made by the source at capture time. Opening an imported report never starts a hardware scan to fill gaps or changes its freshness in response to local events. Instance IDs still require the existing explicit sharing option. Comparison warns about different coverage. An absent row cannot establish a fix. Different coverage, remote identity or a single missing row cannot prove that a device was unplugged.

## 0.1.7 connection context

Schema v3 remains compatible with v1–v3 import. Local node references describe connections within a snapshot. Text, HTML and CSV use readable context. A support card describes a selection. Use the full scan JSON for offline analysis. Re-exporting a filtered report cannot restore omitted devices or missing native fields. Check scope, freshness and presence before comparing. A missing or disconnected device cannot confirm a driver fix. Keep sensitive output disabled for sharing and review free text before sending.
