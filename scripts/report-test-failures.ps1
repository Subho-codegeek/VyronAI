#Requires -Version 5.1
<#
.SYNOPSIS
    CI helper: turns failed tests in captured `dotnet test` output into GitHub error annotations.
#>
param(
    [Parameter(Mandatory)]
    [string]$Path
)

$session = [System.Diagnostics.Process]::GetCurrentProcess().SessionId
$elevated = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
Write-Output ("::notice title=Runner::session {0}, elevated {1}, {2}, {3} logical CPUs" -f $session, $elevated, [Environment]::OSVersion.VersionString, [Environment]::ProcessorCount)

if (-not (Test-Path $Path)) {
    Write-Output "::error title=Tests::No test output was captured."
    exit 0
}

$lines = @(Get-Content $Path | ForEach-Object { $_ -replace '\x1B\[[0-9;]*[A-Za-z]', '' })
$reported = 0
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match '\bfailed\s+(\S+\.\S+)\s+\(') {
        $test = $Matches[1]
        $end = [Math]::Min($i + 12, $lines.Count - 1)
        $detail = (($lines[($i + 1)..$end] | ForEach-Object { $_.Trim() }) -join ' ') -replace '\s+', ' '
        # Annotation text must stay on one line; % and newlines are escaped per the workflow command format.
        $detail = $detail.Replace('%', '%25').Substring(0, [Math]::Min(900, $detail.Length))
        Write-Output "::error title=$test::$detail"
        $reported++
    }
}
if ($reported -eq 0) {
    $tail = ((($lines | Select-Object -Last 25) | ForEach-Object { $_.Trim() }) -join ' | ').Replace('%', '%25')
    Write-Output "::error title=Test run failed::$($tail.Substring(0, [Math]::Min(1500, $tail.Length)))"
}
