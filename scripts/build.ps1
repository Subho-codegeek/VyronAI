#Requires -Version 5.1
<#
.SYNOPSIS
    Builds the Vyron solution.
.EXAMPLE
    ./scripts/build.ps1 -Configuration Release
#>
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

dotnet build (Join-Path $root 'Vyron.sln') -c $Configuration -nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)." }
