#Requires -Version 5.1
<#
.SYNOPSIS
    Publishes self-contained Release builds of Vyron to artifacts\publish\<rid>.
.EXAMPLE
    ./scripts/publish.ps1                      # x64 and ARM64
    ./scripts/publish.ps1 -Runtime win-arm64
#>
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string[]]$Runtime = @('win-x64', 'win-arm64')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

function Get-PeMachine([string]$path) {
    $stream = [IO.File]::OpenRead($path)
    try {
        $reader = New-Object IO.BinaryReader $stream
        $stream.Position = 0x3C
        $stream.Position = $reader.ReadInt32() + 4
        return $reader.ReadUInt16()
    }
    finally { $stream.Dispose() }
}

foreach ($rid in $Runtime) {
    $output = Join-Path $root "artifacts\publish\$rid"
    if (Test-Path $output) { Remove-Item $output -Recurse -Force }
    $platform = if ($rid -eq 'win-arm64') { 'ARM64' } else { 'x64' }

    dotnet publish (Join-Path $root 'src\Vyron.Desktop\Vyron.Desktop.csproj') `
        -c Release -r $rid -p:Platform=$platform --self-contained true -o $output -nologo
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $rid ($LASTEXITCODE)." }

    # Guard against packaging native binaries for the wrong CPU.
    $expected = if ($rid -eq 'win-arm64') { 0xAA64 } else { 0x8664 }
    foreach ($file in @('Vyron.exe', 'llama.dll', 'ggml-cpu.dll')) {
        $match = Get-ChildItem $output -Recurse -Filter $file | Select-Object -First 1
        if (-not $match) { throw "$file is missing from the $rid output." }
        $machine = Get-PeMachine $match.FullName
        if ($machine -ne $expected) { throw ("{0} in the {1} output is built for machine 0x{2:X4}." -f $file, $rid, $machine) }
    }

    $size = (Get-ChildItem $output -Recurse -File | Measure-Object Length -Sum).Sum
    Write-Host ("Published {0} to {1} ({2:N0} MB)" -f $rid, $output, ($size / 1MB))
}
