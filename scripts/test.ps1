#Requires -Version 5.1
<#
.SYNOPSIS
    Runs the Vyron test suite (unit, integration and security tests).
.DESCRIPTION
    Real-model AI tests run only when a verified model is installed in the Vyron data
    directory (%LOCALAPPDATA%\Vyron or $env:VYRON_DATA_DIR); otherwise they are skipped.
.EXAMPLE
    ./scripts/test.ps1 -Filter "*Termination*"
#>
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [string]$Filter
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'tests\Vyron.Tests\Vyron.Tests.csproj'

$arguments = @('test', '--project', $project, '-c', $Configuration)
if ($Filter) { $arguments += @('--', '--filter-method', $Filter) }

dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw "Tests failed ($LASTEXITCODE)." }
