# Security and privacy

Security fixes target the latest published release and the master branch. Use [GitHub private vulnerability reporting](https://github.com/Lanakod/DriverScout/security/advisories/new) when enabled. If the private form is unavailable, contact the maintainer privately using the contact published on their [GitHub profile](https://github.com/Lanakod). Keep vulnerabilities, device serial numbers and unredacted diagnostics out of public issues.

DriverScout enumerates devices locally with standard user permissions. It keeps optional preferences beside the executable and creates reports at paths chosen by the user. Reports omit Device Instance IDs by default. DriverScout sends no telemetry and makes no background network requests. Explicit browser actions send the chosen search terms to the provider. DriverScout does not download or install drivers automatically.
