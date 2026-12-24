[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [string]$Version
)

$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    dotnet restore --locked-mode
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    dotnet format --verify-no-changes --no-restore
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    $build = @('build', '-c', $Configuration, '--no-restore', '-warnaserror')
    if ($Version) { $build += "-p:Version=$Version" }
    dotnet @build
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    dotnet test -c $Configuration --no-build
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    dotnet "src/DriverScout.Cli/bin/$Configuration/net10.0-windows/DriverScout-cli.dll" --help | Out-Null
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
finally { Pop-Location }
