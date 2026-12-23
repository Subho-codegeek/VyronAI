#Requires -Version 5.1
<#
.SYNOPSIS
    Development helper: checks that a translated Resources.resw matches the English one.
.DESCRIPTION
    Reports missing and extra keys, and values whose {0}-style placeholders differ from English.
.EXAMPLE
    ./scripts/check-translation.ps1 -Language de
#>
param(
    [Parameter(Mandatory)]
    [string]$Language,
    # Defaults to the English resource file; the localization pass also points it at its fragment folder.
    [string]$Reference
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$strings = Join-Path $root 'src\Vyron.Desktop\Strings'

function Read-Entries([string[]]$xmlLines) {
    $map = @{}
    ([xml]("<root>" + ($xmlLines -join "`n") + "</root>")).root.data | ForEach-Object { $map[$_.name] = [string]$_.value }
    return $map
}

if ($Reference -and (Test-Path $Reference -PathType Container)) {
    $expected = Read-Entries (Get-ChildItem $Reference -Filter *.xml | ForEach-Object { Get-Content $_.FullName -Encoding UTF8 })
}
else {
    $file = if ($Reference) { $Reference } else { Join-Path $strings 'en-US\Resources.resw' }
    $expected = @{}
    ([xml](Get-Content $file -Raw -Encoding UTF8)).root.data | ForEach-Object { $expected[$_.name] = [string]$_.value }
}

$translated = @{}
([xml](Get-Content (Join-Path $strings "$Language\Resources.resw") -Raw -Encoding UTF8)).root.data | ForEach-Object { $translated[$_.name] = [string]$_.value }

$placeholders = { param($text) (([regex]::Matches($text, '\{\d+(:[^}]*)?\}') | ForEach-Object Value | Sort-Object) -join ',') }
$missing = @($expected.Keys | Where-Object { -not $translated.ContainsKey($_) } | Sort-Object)
$extra = @($translated.Keys | Where-Object { -not $expected.ContainsKey($_) } | Sort-Object)
$mismatch = @($expected.Keys | Where-Object { $translated.ContainsKey($_) -and (& $placeholders $expected[$_]) -ne (& $placeholders $translated[$_]) } | Sort-Object)
$empty = @($translated.Keys | Where-Object { [string]::IsNullOrWhiteSpace($translated[$_]) } | Sort-Object)

Write-Host ("{0}: expected {1}, found {2}, missing {3}, extra {4}, placeholder mismatches {5}, empty {6}" -f
    $Language, $expected.Count, $translated.Count, $missing.Count, $extra.Count, $mismatch.Count, $empty.Count)
$missing | Select-Object -First 20 | ForEach-Object { Write-Host "  missing:     $_" }
$extra | Select-Object -First 20 | ForEach-Object { Write-Host "  extra:       $_" }
$mismatch | Select-Object -First 20 | ForEach-Object { Write-Host "  placeholder: $_" }
$empty | Select-Object -First 20 | ForEach-Object { Write-Host "  empty:       $_" }
if ($missing.Count + $extra.Count + $mismatch.Count + $empty.Count -gt 0) { exit 1 }
exit 0
