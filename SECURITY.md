# Security and privacy

Security fixes target the latest published release and the master branch. Use [GitHub private vulnerability reporting](https://github.com/Lanakod/DriverScout/security/advisories/new) when enabled. If the private form is unavailable, contact the maintainer privately using the contact published on their [GitHub profile](https://github.com/Lanakod). Keep vulnerabilities, device serial numbers and unredacted diagnostics out of public issues.

DriverScout enumerates devices locally with standard user permissions. It keeps optional preferences beside the executable and creates reports at paths chosen by the user. Reports omit Device Instance IDs by default. DriverScout sends no telemetry and makes no background network requests. Explicit browser actions send the chosen search terms to the provider. DriverScout does not download or install drivers automatically.

Imported reports are untrusted. DriverScout limits bytes, JSON depth, device counts, identifiers and string lengths before replacing the current view. It ignores imported links and HTML and regenerates URLs from local providers. Bulk opening requires confirmation and is limited to eight tabs. Comparisons and processed marks live in memory. Review and redact reports before sharing because device names and hardware details can contain identifying text. See [report compatibility](docs/REPORTS.md).
## Diagnostic input and supply chain

Treat supplied logs and reports as untrusted. Select a trusted local file. Review identifiers and free text before sharing screenshots, tickets or excerpts. Remote analysis requires a user-selected log from the target system. Search previews may reveal private provider parameters. Session-only settings do not prevent explicit exports or clipboard writes.

Review pinned action commits and locked dependencies during updates. Only the release attestation job needs OIDC and attestation write access. Verify checksums and workflow identity using the [verification guide](docs/VERIFICATION.md). Report unexpected artifacts or provenance mismatches privately.
