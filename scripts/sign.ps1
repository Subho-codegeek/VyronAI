#Requires -Version 5.1
<#
.SYNOPSIS
    Authenticode-signs files with SignTool. Used by package-installer.ps1 -Sign and by Inno Setup.
.DESCRIPTION
    Configure ONE of these before signing:
      Certificate in the Windows certificate store (hardware token, Certum SimplySign, SSL.com eSigner CKA, ...):
        $env:VYRON_SIGN_CERT_THUMBPRINT = '<SHA-1 thumbprint>'
      Microsoft Artifact Signing:
        $env:VYRON_SIGN_DLIB     = '<path>\Azure.CodeSigning.Dlib.dll'
        $env:VYRON_SIGN_METADATA = '<path>\metadata.json'
    Optional: $env:VYRON_SIGN_TIMESTAMP = RFC 3161 timestamp URL (defaults depend on the method).
.EXAMPLE
    ./scripts/sign.ps1 -Files artifacts\publish\win-x64\Vyron.exe
#>
param(
    [Parameter(Mandatory)]
    [string[]]$Files
)
$ErrorActionPreference = 'Stop'

$signtool = Get-ChildItem "$env:USERPROFILE\.nuget\packages\microsoft.windows.sdk.buildtools" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
    Where-Object { $_.Directory.Name -eq 'x64' } | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
if (-not $signtool) {
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.Directory.Name -eq 'x64' } | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $signtool) { throw 'signtool.exe not found. Restore the solution (it comes with Microsoft.Windows.SDK.BuildTools) or install the Windows SDK.' }

if ($env:VYRON_SIGN_DLIB) {
    if (-not $env:VYRON_SIGN_METADATA) { throw 'VYRON_SIGN_METADATA must be set together with VYRON_SIGN_DLIB.' }
    $timestamp = if ($env:VYRON_SIGN_TIMESTAMP) { $env:VYRON_SIGN_TIMESTAMP } else { 'http://timestamp.acs.microsoft.com' }
    $arguments = @('sign', '/fd', 'SHA256', '/tr', $timestamp, '/td', 'SHA256', '/dlib', $env:VYRON_SIGN_DLIB, '/dmdf', $env:VYRON_SIGN_METADATA)
}
elseif ($env:VYRON_SIGN_CERT_THUMBPRINT) {
    $timestamp = if ($env:VYRON_SIGN_TIMESTAMP) { $env:VYRON_SIGN_TIMESTAMP } else { 'http://timestamp.digicert.com' }
    $arguments = @('sign', '/fd', 'SHA256', '/tr', $timestamp, '/td', 'SHA256', '/sha1', $env:VYRON_SIGN_CERT_THUMBPRINT)
}
else {
    throw 'Signing is not configured. Set VYRON_SIGN_CERT_THUMBPRINT, or VYRON_SIGN_DLIB and VYRON_SIGN_METADATA.'
}

foreach ($file in $Files) {
    & $signtool @arguments $file
    if ($LASTEXITCODE -ne 0) { throw "Signing failed for $file ($LASTEXITCODE)." }
}
