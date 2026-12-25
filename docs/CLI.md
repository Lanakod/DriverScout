# DriverScout CLI

Run DriverScout-cli-x64.exe from PowerShell or Command Prompt on Windows x64. The executable includes the .NET runtime. It emits UTF-8. Standard output contains the result, and standard error contains diagnostic messages. The console app never opens a browser or GUI.

| Command | Result |
| --- | --- |
| `--help` | Commands and options |
| `--version` | Version |
| `--licenses` | Bundled data and runtime notices |
| `scan` | Scan the local computer |
| `search --id ID` | Search URLs for a Hardware ID |
| `inspect --input FILE` | Metadata and counts for an existing report |
| `compare --before FILE --after FILE` | Changes between two existing reports |

Scan defaults to devices requiring attention. Use one of `--missing`, `--problems`, or `--all`. Formats are `txt`, `csv`, `json`, and `html`. Use `--output FILE` to write the result to a file, or `--output -` for standard output. Instance IDs and recognized serial-bearing identifiers require `--include-instance-ids`. In JSON this option also includes parent instance IDs, ContainerId, location text, paths and custom enumerator names. Review these fields before sharing. Driver keys require `--include-driver-key`. Inspect shows stale snapshot information when recorded. Search defaults to TXT and supports JSON. Inspect and compare default to JSON and support TXT.

On scan and search, `--os` accepts auto, win7, win8, win81, win10, win11, server and none. `--arch` accepts auto, x86, x64, arm64 and none. Choose google, yandex, duckduckgo, bing, catalog or driver-ru with `--provider`. Microsoft Update Catalog and Driver.ru receive the original ID. Other providers can include the target in the search query.

PowerShell example:

    .\DriverScout-cli-x64.exe scan --all --format json --output report.json
    .\DriverScout-cli-x64.exe inspect --input report.json | ConvertFrom-Json
    .\DriverScout-cli-x64.exe search --id 'PCI\VEN_10EC&DEV_8922' --os win7 --arch x64 --provider google

Command Prompt redirection example:

    DriverScout-cli-x64.exe scan --missing --format json > report.json 2> scan-errors.txt
    DriverScout-cli-x64.exe search --id "PCI\VEN_10EC&DEV_8922" --provider catalog
    echo %ERRORLEVEL%

| Exit code | Meaning |
| --- | --- |
| 0 | Success, including scans that find problems |
| 1 | Execution error |
| 2 | Invalid arguments |
| 3 | Report unreadable, invalid or incompatible |
| 4 | Result could not be written |
| 5 | Local scan failed |
| 6 | Scan produced a result and found missing drivers with `--fail-on-missing` |
| 130 | Cancelled with Ctrl+C |

See [report compatibility](REPORTS.md).
## topology

    DriverScout-cli-x64.exe topology
    DriverScout-cli-x64.exe topology --include-non-present --format json --output tree.json
    DriverScout-cli-x64.exe topology --input report.json --depth 2
    DriverScout-cli-x64.exe topology --input report.json --device "#5" --depth 0 --format json
    DriverScout-cli-x64.exe topology --input report.json --device "USB hub" --output branch.txt

Use --format txt (default) or json and --output FILE or - (stdout). The normal local reader enumerates present devices. Use --include-non-present to enumerate registered devices. With --input the command reads only the supplied report, including absent entries. The enumeration flag is invalid with --input. No search link, live lookup, watcher or hardware scan runs in file mode.

Choose a unique case-insensitive name or Hardware ID substring, or quote the record number "#N" from this snapshot. No match or multiple matches returns 2. Numbers are 1-based report positions. Repeat a local scan only if changing positions are acceptable. Root depth is zero, --depth accepts 0 to 128. Problems include the entire recorded branch. Hidden child counts cover immediate omitted children. Ambiguous parents, loops, excessive depth and differing presence states break links.

JSON is a flat presentation document, not a schema 3 import file. It includes scanCoverage, snapshotFreshness, sourceComplete (source completeness), isComplete (complete source and all nodes shown), total, shown and nodes. Parent numbers refer to the displayed subtree. A chosen subtree root may still have a recorded link outside the display. Use scan --all --format json for re-import. By default neither IDs nor raw locations are printed. Only --include-instance-ids adds retained Instance IDs. Review free text before sharing. Invalid options return 2, report read errors 3, write failures 4, local scan failures 5 and cancellation 130.

## Presence

    DriverScout-cli-x64.exe scan --all --include-non-present --format json --output registered.json
    DriverScout-cli-x64.exe inspect --input registered.json --format json

Scan still uses the present set unless --include-non-present is specified. The option changes enumeration coverage only. Use --all as well to include every registered row, including healthy and absent devices. Problem filters and --fail-on-missing exclude known absent rows. Inspect reports coverage, snapshot freshness and counts for each presence state. Use --details for per-row evidence. CLI scans are one-shot and freshness is unknown without continuous observation. No event journal is included.

## Offline tools (0.1.5)

PowerShell and CMD both require quoting IDs containing ampersands.

    DriverScout-cli-x64.exe decode --id "PCI\VEN_8086&DEV_1234" --format json
    DriverScout-cli-x64.exe inspect --input report.json --details
    DriverScout-cli-x64.exe diagnostics --instance-id "TEST\PCI\DEMO-1" --input report.json --log-file setupapi.dev.log --format json
    DriverScout-cli-x64.exe diagnostics --instance-id "TEST\PCI\DEMO-1" --setupapi-log --include-log-excerpt --output result.txt

Replace the example instance with an exact ID. Imported lookup requires an ID retained during export. With --input only a supplied log is eligible. Omit both log options to skip reading logs. The excerpt flag opts into sanitized markers. Both diagnostics and decode accept --format txt or json. Redirect stdout separately from errors. Ctrl+C cancels with exit 130. The GUI-only --no-save-settings option suppresses preference writes.
