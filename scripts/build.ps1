[CmdletBinding()]
param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Release')

$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    dotnet build DriverScout.sln -c $Configuration
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
finally { Pop-Location }
