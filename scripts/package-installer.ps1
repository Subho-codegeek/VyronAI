#Requires -Version 5.1
<#
.SYNOPSIS
    Publishes Vyron and compiles per-user Inno Setup installers (x64 and ARM64) into artifacts\installer.
.DESCRIPTION
    Requires Inno Setup 6 (ISCC.exe). Install per-user with:
        winget install --id JRSoftware.InnoSetup --scope user
    The AI model is NOT bundled; it is downloaded and verified during onboarding.
    With -Sign, Vyron's own binaries, the installers and their uninstallers are signed (see sign.ps1).
.EXAMPLE
    ./scripts/package-installer.ps1
    ./scripts/package-installer.ps1 -Sign
#>
param(
    [ValidateSet('x64', 'arm64')]
    [string[]]$Arch = @('x64', 'arm64'),
    [switch]$SkipPublish,
    [switch]$Sign
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$signScript = Join-Path $PSScriptRoot 'sign.ps1'

if (-not $SkipPublish) { & (Join-Path $PSScriptRoot 'publish.ps1') -Runtime ($Arch | ForEach-Object { "win-$_" }) }

$candidates = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source,
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) }
$iscc = $candidates | Select-Object -First 1
if (-not $iscc) { throw 'ISCC.exe (Inno Setup 6) not found. See the script help for installation.' }

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$outputDir = Join-Path $root 'artifacts\installer'
if (Test-Path $outputDir) { Remove-Item $outputDir -Recurse -Force }

foreach ($a in $Arch) {
    $isccArgs = @("/DAppVersion=$version", "/DArch=$a")
    if ($Sign) {
        # Third-party binaries (Windows App SDK, .NET, llama.cpp) keep their publishers' signatures.
        $own = Get-ChildItem (Join-Path $root "artifacts\publish\win-$a") -Filter 'Vyron*' | Where-Object { $_.Extension -in '.exe', '.dll' }
        & $signScript -Files ($own | ForEach-Object FullName)
        $isccArgs += @('/DSign', "/Svyronsign=powershell.exe -NoProfile -ExecutionPolicy Bypass -File `$q$signScript`$q -Files `$f")
    }
    # ISCC writes warnings to stderr; Windows PowerShell would turn them into terminating errors under 'Stop'.
    $ErrorActionPreference = 'Continue'
    & $iscc /Q @isccArgs (Join-Path $root 'installer\Vyron.iss') 2>&1 | Where-Object { "$_" -notmatch '^Warning: .*(hindi|Hindi|LangOptions)' -and "$_" -notmatch '^\s*language\. Will use|^\s*"hindi"|Ignoring\.$' } | ForEach-Object { "$_" }
    $exitCode = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($exitCode -ne 0) { throw "Installer compilation failed for $a ($exitCode)." }
}

$installers = Get-ChildItem $outputDir -Filter 'Vyron-Setup-*.exe'
$installers | ForEach-Object { "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name } |
    Set-Content (Join-Path $outputDir 'SHA256SUMS.txt') -Encoding ascii
$installers | ForEach-Object { Write-Host ("Installer: {0} ({1:N1} MB)" -f $_.FullName, ($_.Length / 1MB)) }
