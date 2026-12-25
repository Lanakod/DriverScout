[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Binary,
    [Parameter(Mandatory)][string]$Name,
    [Parameter(Mandatory)][string]$Inventory,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Runtime,
    [Parameter(Mandatory)][string]$Destination,
    [string]$Revision
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$project = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup
$license = @{ license = @{ name = (Get-Content LICENSE -First 1) } }
$properties = @(
    @{ name = 'driverscout:rid'; value = 'win-x64' }
    @{ name = 'driverscout:repository'; value = $project.RepositoryUrl }
    @{ name = 'driverscout:sdk'; value = (dotnet --version) }
)
if ($Revision) { $properties += @{ name = 'driverscout:git-commit'; value = $Revision } }
$application = [ordered]@{
    type = 'application'
    'bom-ref' = 'driverscout'
    name = $Name
    version = $Version
    licenses = @($license)
    hashes = @(@{ alg = 'SHA-256'; content = (Get-FileHash -LiteralPath $Binary -Algorithm SHA256).Hash.ToLowerInvariant() })
    properties = $properties
}

$files = [ordered]@{}
$packs = @{}
foreach ($line in Get-Content -LiteralPath "$Inventory.packs") {
    $framework, $directory, $id, $resolved = $line -split '\|'
    if ($id) { $packs[$id] = @{ Directory = $directory; Version = $resolved } }
}
$parts = [Collections.Generic.List[object]]::new()
$runtimePacks = [Collections.Generic.HashSet[string]]::new()
$references = [Collections.Generic.List[string]]::new()
foreach ($line in Get-Content -LiteralPath $Inventory) {
    $path, $source, $package, $packageVersion, $nuget, $nugetVersion = $line -split '\|'
    $path = $path.Replace('\','/')
    if (!$path -or $path -match '(^/|(^|/)\.\.(/|$)|:)' -or !$source -or $files.Contains($path)) {
        throw "Unexpected bundle input: $path"
    }
    $files[$path] = $true
    $item = [ordered]@{
        'bom-ref' = "file:$path"
        type = 'file'
        name = $path
        hashes = @(@{ alg = 'SHA-256'; content = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant() })
    }
    if ($path -match '^DriverScout(?:-cli|\.Core|\.Windows)?\.dll$') {
        $item.version = $Version
        $item.type = 'library'
        $item.licenses = @($license)
    }
    elseif ($nuget) {
        $item.properties = @(@{ name = 'driverscout:package'; value = "$nuget/$nugetVersion" })
        $item.version = $nugetVersion
        if ($nuget -like 'Microsoft.*.App.Runtime.win-x64') {
            if (!$packs.ContainsKey($nuget) -or $packs[$nuget].Version -ne $nugetVersion -or $nugetVersion -ne $Runtime) {
                throw "Unexpected runtime pack: $nuget $nugetVersion"
            }
            [void]$runtimePacks.Add($nuget)
        }
        elseif (!$nuget.StartsWith('DriverScout.')) {
            throw "Map a new published dependency before releasing: $nuget"
        }
    }
    if ($path.EndsWith('.runtimeconfig.json')) {
        $config = (Get-Content -LiteralPath $source -Raw | ConvertFrom-Json -AsHashtable).runtimeOptions
        foreach ($framework in @($config['frameworks']) + @($config['framework'])) {
            if ($framework) {
                $properties += @{ name = 'driverscout:required-framework'; value = "$($framework.name)/$($framework.version)" }
            }
        }
    }
    $parts.Add($item)
    $references.Add($item['bom-ref'])
}
$application.properties = $properties
foreach ($id in ($runtimePacks | Sort-Object)) {
    $pack = $packs[$id]
    $spec = ([xml](Get-Content (Join-Path $pack.Directory '*.nuspec') -Raw)).package.metadata
    if ($spec.id -ne $id -or $spec.version -ne $Runtime) { throw "Runtime metadata mismatch: $id" }
    $purl = "pkg:nuget/$id@$Runtime"
    $framework = [ordered]@{
        type = 'framework'
        'bom-ref' = $purl
        name = $id
        version = $Runtime
        purl = $purl
        publisher = $spec.authors
        externalReferences = @(@{ type = 'distribution'; url = "https://www.nuget.org/packages/$id/$Runtime" })
    }
    if ($spec.license.type -eq 'expression') { $framework.licenses = @(@{ expression = $spec.license.InnerText }) }
    $parts.Add($framework)
    $references.Add($purl)
}

$notices = Get-Content THIRD_PARTY_NOTICES.md -Raw
foreach ($type in 'pci','usb') {
    $file = "$type.ids.gz"
    $resource = Join-Path 'src/DriverScout.Core/HardwareIds/Data' $file
    $section = [regex]::Match($notices, "(?ms)^## $type ID database\r?\n.*?Source snapshot: (https://\S+)\r?\nVersion: (\S+)\r?\nOriginal snapshot SHA256: ([0-9a-f]{64})", 'IgnoreCase')
    if (!$section.Success) { throw "Missing data source: $type" }
    $inputFile = [IO.File]::OpenRead((Resolve-Path $resource))
    try {
        $gzip = [IO.Compression.GZipStream]::new($inputFile, [IO.Compression.CompressionMode]::Decompress)
        try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($gzip)).ToLowerInvariant() }
        finally { $gzip.Dispose() }
    }
    finally { $inputFile.Dispose() }
    if ($hash -cne $section.Groups[3].Value) { throw "Hardware snapshot checksum differs: $file" }
    $ref = "embedded:$file"
    $parts.Add([ordered]@{
        type = 'file'
        'bom-ref' = $ref
        name = $file
        version = $section.Groups[2].Value
        licenses = @(@{ license = @{ id = 'BSD-3-Clause' } })
        hashes = @(@{ alg = 'SHA-256'; content = (Get-FileHash -LiteralPath $resource -Algorithm SHA256).Hash.ToLowerInvariant() })
        properties = @(@{ name = 'driverscout:uncompressed-sha256'; value = $hash })
        externalReferences = @(@{ type = 'distribution'; url = $section.Groups[1].Value })
    })
    $references.Add($ref)
}
$sbom = [ordered]@{
    bomFormat = 'CycloneDX'
    specVersion = '1.6'
    serialNumber = "urn:uuid:$([guid]::NewGuid().ToString('D'))"
    version = 1
    metadata = @{
        component = $application
        tools = @{ components = @(@{ type = 'application'; name = 'dotnet SDK'; version = (dotnet --version) }) }
    }
    components = $parts.ToArray()
    dependencies = @(@{ ref = 'driverscout'; dependsOn = $references.ToArray() })
}
$sbom | ConvertTo-Json -Depth 16 | Set-Content -Encoding utf8NoBOM -LiteralPath $Destination
