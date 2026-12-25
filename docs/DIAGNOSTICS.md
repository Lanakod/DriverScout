# Device diagnostics

Open device details and expand the Windows diagnostics. The PnP problem code, DN flags and CONFIGRET describe different observations. [ProblemStatus](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/devpkey-device-problemstatus) is an optional [NTSTATUS](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/devprop-type-ntstatus). Read it as eight hexadecimal digits. Zero adds no failure detail. Unknown codes retain their bits. Symbolic names and Windows messages give context only. A missing property, access failure or malformed type cannot establish device health.

Compare MatchingDeviceId against complete Hardware IDs, then compatible IDs, ignoring case. Another match may reflect metadata outside the captured lists. Driver rank is Windows selection metadata for a candidate. Compare ranks only in the same selection context. Driver date comes from package metadata, not installation time. The bus description, service, installed INF section and offline database inference have separate sources.

Paste one ID per line into manual lookup. PCI subsystem identifiers can identify a board vendor distinct from the chip vendor. A USB database hint for HID requires verification. Unknown USB descriptors and audio vendor codes may be insufficient. Check the preview for target OS, architecture, query, domain and custom provider before opening a search. No lookup is needed to decode locally.

## Installation history

Request history explicitly. Local scans can read %SystemRoot%\inf\setupapi.dev.log. For imported snapshots choose a supplied log from the target computer. If the ID is absent, any manually supplied association remains unverified. Only a whole, case-insensitive instance ID in the section header qualifies. See [Windows log sections](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/format-of-a-text-log-section).

The latest attempt may be incomplete while the last completed one succeeded. Timestamps follow the source machine's clock. An INF mention does not establish which driver is active. Warnings and past failures cannot establish the current cause. Rotation, concurrent changes and truncation can hide matches.

The reader shares the file with writers, supports cancellation and examines at most the last 32 MiB, skipping an initial partial line. UTF-16LE and UTF-8 are supported with a Windows code page fallback. Encoding detection is heuristic. Lines are bounded to 8192 characters, retained section text to 256 KiB and diagnostic samples to 20. No background monitoring.

Review raw text locally for paths, names and serials. Choose explicitly whether to retain a summary. Sanitized excerpts require a separate choice. Review the support card field list before copying plain text or Markdown. Free-form descriptions can still identify people or machines.
