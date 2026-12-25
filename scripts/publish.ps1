[CmdletBinding()]
param(
    [string]$Version,
    [switch]$PortableOnly,
    [ValidatePattern('\A[a-zA-Z0-9][a-zA-Z0-9_-]*\z')][string]$ArtifactDirectory = 'win-x64'
)

$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    $props = ([xml](Get-Content -Raw Directory.Build.props)).Project.PropertyGroup
    $runtime = $props.DriverScoutRuntime
    if (-not $Version) { $Version = $props.VersionPrefix }
    if ((dotnet --version) -ne (Get-Content global.json -Raw | ConvertFrom-Json).sdk.version) {
        throw 'Install the SDK specified in global.json.'
    }
    $semver = '\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-((?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z'
    if ($Version -cnotmatch $semver) { throw "Invalid SemVer: $Version" }
    $fileVersion = "$($Matches[1]).$($Matches[2]).$($Matches[3]).0"
    $prerelease = $Matches.ContainsKey(4)

    $commit = $null
    if (Get-Command git -ErrorAction SilentlyContinue) {
        $revision = git rev-parse --verify --quiet HEAD
        if ($LASTEXITCODE -eq 0) { $commit = $revision }
    }
    $informational = $Version
    if ($commit -cmatch '\A[0-9a-f]{40,64}\z') {
        $separator = if ($Version.Contains('+')) { '.' } else { '+' }
        $informational = "$Version$separator$commit"
    }

    $artifacts = Join-Path (Join-Path (Get-Location) 'artifacts') $ArtifactDirectory
    $stage = Join-Path (Get-Location) ('artifacts/publish-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force $artifacts, $stage | Out-Null
    $gui = @{ Project = 'src/DriverScout.App'; Exe = 'DriverScout.exe'; Description = 'Portable Windows Hardware ID and Driver Search Utility' }
    $builds = @(@{ Name = 'DriverScout-x64.exe'; SelfContained = 'true' } + $gui)
    if (-not $PortableOnly) {
        $builds += @{ Name = 'DriverScout-x64-Lite.exe'; SelfContained = 'false' } + $gui
        $builds += @{ Name = 'DriverScout-cli-x64.exe'; SelfContained = 'true'; Project = 'src/DriverScout.Cli';
            Exe = 'DriverScout-cli.exe'; Description = 'DriverScout Command-Line Diagnostics' }
    }

    try {
        $sums = foreach ($build in $builds) {
            $output = Join-Path $stage $build.Name
            $inventory = "$output.inventory"
            $properties = @('-p:RuntimeIdentifier=win-x64', "-p:SelfContained=$($build.SelfContained)")
            if ($build.SelfContained -eq 'true') { $properties += "-p:RuntimeFrameworkVersion=$runtime" }
            dotnet restore $build.Project --locked-mode @properties | Out-Host
            if ($LASTEXITCODE) { throw "Locked win-x64 restore failed ($LASTEXITCODE)." }
            $arguments = @('publish', $build.Project, '--no-restore', '-c', 'Release', '-r', 'win-x64',
                "-p:DriverScoutInventory=$inventory",
                '--self-contained', $build.SelfContained, '-o', $output, "-p:Version=$Version",
                "-p:FileVersion=$fileVersion", "-p:InformationalVersion=$Version")
            if ($build.SelfContained -eq 'true') { $arguments += "-p:RuntimeFrameworkVersion=$runtime" }
            if ($commit -cmatch '\A[0-9a-f]{40,64}\z') { $arguments += "-p:SourceRevisionId=$commit" }
            dotnet @arguments | Out-Host
            if ($LASTEXITCODE) { throw "dotnet publish failed ($LASTEXITCODE)." }

            $files = @(Get-ChildItem -LiteralPath $output -Force)
            if ($files.Count -ne 1 -or $files[0].Name -ne $build.Exe -or $files[0].PSIsContainer) {
                throw "Unexpected single-file publish output: $output"
            }
            $exe = $files[0]
            if ($exe.VersionInfo.FileVersion -ne $fileVersion -or $exe.VersionInfo.ProductVersion -ne $informational -or
                $exe.VersionInfo.ProductName -ne 'DriverScout' -or $exe.VersionInfo.CompanyName -ne 'Lanakod' -or
                $exe.VersionInfo.FileDescription -ne $build.Description) {
                throw "Invalid executable metadata: $($exe.FullName)"
            }

            if ($build.Exe -eq 'DriverScout-cli.exe' -and (& $exe.FullName --version) -ne $Version) {
                throw 'CLI version output does not match the requested version.'
            }
            if ($LASTEXITCODE) { throw 'CLI smoke check failed.' }
            $hash = (Get-FileHash -LiteralPath $exe.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            "$hash  $($build.Name)"
            $build.Sbom = [IO.Path]::ChangeExtension($build.Name, 'cdx.json')
            $bom = Join-Path $stage $build.Sbom
            & "$PSScriptRoot/write-sbom.ps1" -Binary $exe.FullName -Name $build.Name -Inventory $inventory -Version $Version -Runtime $runtime -Destination $bom -Revision $commit
            $bomHash = (Get-FileHash -LiteralPath $bom -Algorithm SHA256).Hash.ToLowerInvariant()
            "$bomHash  $($build.Sbom)"
        }

        foreach ($build in $builds) {
            $source = Join-Path (Join-Path $stage $build.Name) $build.Exe
            Copy-Item -LiteralPath $source -Destination (Join-Path $artifacts $build.Name) -Force
            Copy-Item -LiteralPath (Join-Path $stage $build.Sbom) -Destination (Join-Path $artifacts $build.Sbom) -Force
        }
        $checksumName = if ($PortableOnly) { 'SHA256SUMS.portable.txt' } else { 'SHA256SUMS.txt' }
        $sums | Set-Content -Encoding ascii -LiteralPath (Join-Path $artifacts $checksumName)
        & "$PSScriptRoot/verify-artifacts.ps1" -Directory $artifacts -PortableOnly:$PortableOnly
        if ($env:GITHUB_OUTPUT) {
            Add-Content -Encoding utf8 -LiteralPath $env:GITHUB_OUTPUT -Value @(
                "version=$Version",
                "prerelease=$($prerelease.ToString().ToLowerInvariant())"
            )
        }
    }
    finally {
        $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
        $artifactRoot = (Resolve-Path -LiteralPath 'artifacts').Path + [IO.Path]::DirectorySeparatorChar
        if ($resolvedStage.StartsWith($artifactRoot, [StringComparison]::OrdinalIgnoreCase) -and
            (Split-Path -Leaf $resolvedStage) -match '^publish-[0-9a-f]{32}$') {
            Remove-Item -LiteralPath $resolvedStage -Recurse -Force
        }
    }
}
finally { Pop-Location }
