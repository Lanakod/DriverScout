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
| devices[].instanceId | Included only with explicit opt-in and when available |

Device states are missingDriver, problem, disabled, healthy and unknown. Readers preserve missing timestamps, version information, native status and instance IDs. Imported display names are data. DriverScout rebuilds identification and URLs from its embedded ID databases and configured providers. An exported search target is separate from the machine metadata that determines the target during import.

A baseline stays in memory. An absent row in a partial report cannot establish a fix. Reports without Instance IDs can suggest matches by class and normalized hardware IDs. Ambiguous or hardware-only matches are marked uncertain. Even identical model strings do not establish that two reports came from the same computer.

To bound resource use, the importer accepts files up to 16 MiB, 10,000 rows, 128 IDs per ID array, 4,096 characters per consumed string and a JSON nesting depth of 16 and one million JSON tokens. It rejects duplicate properties and control characters in consumed strings. Each report requires a computer object and devices array. Each device requires a string name and hardwareIds array. The importer ignores persisted links, HTML, and claims about support sites.

[CLI reference](CLI.md)
