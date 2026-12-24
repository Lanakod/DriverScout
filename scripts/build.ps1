[CmdletBinding()]
param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Release')

$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    dotnet restore --locked-mode DriverScout.sln
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    dotnet build DriverScout.sln -c $Configuration --no-restore -warnaserror
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
finally { Pop-Location }
