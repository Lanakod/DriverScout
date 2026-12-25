[CmdletBinding()]
param([string]$Directory = (Join-Path $PSScriptRoot '../artifacts/win-x64'), [switch]$PortableOnly)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$manifest = if ($PortableOnly) { 'SHA256SUMS.portable.txt' } else { 'SHA256SUMS.txt' }
$names = @('DriverScout-x64.exe')
if (!$PortableOnly) { $names += @('DriverScout-x64-Lite.exe', 'DriverScout-cli-x64.exe') }
$serials = [Collections.Generic.HashSet[string]]::new()
$expected = foreach ($name in $names) {
    $sbom = [IO.Path]::ChangeExtension($name, 'cdx.json')
    $file = Join-Path $Directory $name
    $digest = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    "$digest  $name"
    $bomPath = Join-Path $Directory $sbom
    $bom = Get-Content -LiteralPath $bomPath -Raw | ConvertFrom-Json -AsHashtable
    # actions/attest v4.2.2 requires a serial number even though CycloneDX 1.6 makes it optional.
    if ($bom['serialNumber'] -isnot [string] -or
        $bom.serialNumber -cnotmatch '\Aurn:uuid:[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}\z') {
        throw "Invalid or missing SBOM serialNumber for attestation: $name"
    }
    if (!$serials.Add($bom.serialNumber)) { throw "Duplicate SBOM serialNumber: $name" }
    if ($bom.bomFormat -ne 'CycloneDX' -or $bom.specVersion -ne '1.6' -or
        $bom.metadata.component.name -cne $name -or $bom.metadata.component.hashes[0].content -cne $digest -or
        $bom.metadata.component.hashes[0].alg -ne 'SHA-256') {
        throw "SBOM subject mismatch: $name"
    }
    $components = $bom.components.name
    $runtime = 'Microsoft.NETCore.App.Runtime.win-x64' -in $components
    $desktop = 'Microsoft.WindowsDesktop.App.Runtime.win-x64' -in $components
    $lite = $name -like '*Lite*'
    $cli = $name -like '*cli*'
    if ($runtime -eq $lite -or $desktop -ne (!$lite -and !$cli)) { throw "Unexpected runtime inventory: $name" }
    foreach ($inputName in @('DriverScout.Core.dll', 'DriverScout.Windows.dll', 'pci.ids.gz', 'usb.ids.gz')) {
        if ($inputName -notin $components) { throw "Missing $inputName in $sbom" }
    }
    $checksum = (Get-FileHash -LiteralPath $bomPath -Algorithm SHA256).Hash.ToLowerInvariant()
    "$checksum  $sbom"
}
if (Compare-Object @($expected) @(Get-Content (Join-Path $Directory $manifest)) -CaseSensitive -SyncWindow 0) {
    throw 'Published checksums differ.'
}
