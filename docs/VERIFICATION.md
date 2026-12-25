# Release verification

Download the EXEs, three accompanying .cdx.json files and SHA256SUMS.txt from the same GitHub release. Compare the entire hexadecimal Get-FileHash -Algorithm SHA256 value for each file against the corresponding line. A matching manifest detects changed downloads. A compromised publisher could replace both.

For tagged builds starting with 0.1.5 use authenticated GitHub CLI and inspect the repository, workflow and source revision in the result. Compare against the intended tag.

    gh attestation verify DriverScout-x64.exe --repo Lanakod/DriverScout
    gh attestation verify DriverScout-x64-Lite.exe --repo Lanakod/DriverScout
    gh attestation verify DriverScout-cli-x64.exe --repo Lanakod/DriverScout

Verify provenance for each inventory similarly. To verify an EXE's SBOM add --predicate-type https://cyclonedx.org/bom and inspect the predicate. [GitHub attestations](https://docs.github.com/en/actions/how-tos/secure-your-work/use-artifact-attestations/use-artifact-attestations) bind workflow identity to digests. They provide no Authenticode signature, SmartScreen reputation or guarantee of safety. PR builds exercise packaging only. Production verification requires a published tag.

## Inventory and updates

Run scripts/publish.ps1 on Windows with the pinned SDK. scripts/write-sbom.ps1 uses the MSBuild FilesToBundle inputs, runtime pack metadata and embedded PCI/USB sources to generate [CycloneDX 1.6](https://cyclonedx.org/docs/1.6/json/) JSON per binary. The application hash covers the shipped EXE. Component file hashes describe inputs before bundling. Lite relies on the host's Desktop Runtime, excluded from its inventory. Build and test tools are outside the shipped payload. License references accompany the repository notices. Run scripts/verify-artifacts.ps1 -Directory pointing at the staging directory before distribution.

Review Dependabot updates against upstream releases and action.yml. Resolve each tag to a commit with gh api repos/actions/NAME/commits/TAG --jq .sha and compare all 40 characters. Review permissions and transitive scripts. Update SDK, runtime and lock files deliberately. Rebuild and compare inventories. Timestamps and source revision can affect output, so independent builds can differ.
