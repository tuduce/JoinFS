<#
.SYNOPSIS
Signs files with the JoinFS code-signing certificate (Certum code signing in the cloud; docs/installer/installer-plan.md
§4.4, stage 6).

.DESCRIPTION
Signing is on when CERTUM_CERT_SHA1 is set, to the certificate's SHA-1 thumbprint (the release workflow fills it from the
code-signing environment's secret). Off, the script says what it skipped and succeeds, so a build without the
certificate works unsigned.

On, the certificate must be in CurrentUser\My with its key: SimplySign Desktop logged in (certum.ps1 -Login in the
workflow, by hand on a PC). Each file gets a SHA-256 signature and an RFC 3161 timestamp from Certum, so the signature
outlives the certificate; then every signature is verified, and any error fails the build.

package.ps1 calls it for the app's own files after the build, and Inno Setup calls it, as the Sign Tool "joinfs", for
the setup and its uninstaller, in the PowerShell that runs package.ps1. Keep it working in Windows PowerShell 5.1 too,
and free of modules a mixed PSModulePath can break (no Cert: drive).

.EXAMPLE
JoinFS\util\sign.ps1 JoinFS-FS2024.exe JoinFS-FS2024.dll
JoinFS\util\sign.ps1 -Enabled    # True when signing is on
#>
param(
    [switch]$Enabled,
    [Parameter(ValueFromRemainingArguments)][string[]]$Files
)
$ErrorActionPreference = 'Stop'
$on = [bool]$env:CERTUM_CERT_SHA1
if ($Enabled) { return $on }

if (-not $on) {
    Write-Host "Signing skipped, no certificate configured: $($Files -join ', ')"
    return
}
if (-not $Files) { return }

$thumbprint = ($env:CERTUM_CERT_SHA1 -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()
if ($thumbprint.Length -ne 40) { throw 'CERTUM_CERT_SHA1 must be the certificate''s SHA-1 thumbprint (40 hex digits)' }
$store = [System.Security.Cryptography.X509Certificates.X509Store]::new('My', 'CurrentUser')
$store.Open('ReadOnly')
try { $found = @($store.Certificates | Where-Object { $_.Thumbprint -eq $thumbprint -and $_.HasPrivateKey }).Count }
finally { $store.Close() }
if (-not $found) {
    throw "Certificate $thumbprint is not in CurrentUser\My: log SimplySign Desktop in first (JoinFS\util\certum.ps1 -Login)"
}

# SIGNTOOL first, else the newest x64 one of the Windows SDK (GitHub's Windows runners have it)
$signtool = $env:SIGNTOOL
if (-not $signtool) {
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty FullName
}
if (-not $signtool -or -not (Test-Path $signtool)) { throw 'signtool.exe not found: install the Windows SDK or set SIGNTOOL' }

# the timestamp server fails now and then; signing again replaces the signature
for ($attempt = 1; ; $attempt++) {
    & $signtool sign /sha1 $thumbprint /fd SHA256 /tr http://time.certum.pl /td SHA256 /d JoinFS /du https://github.com/tuduce/JoinFS $Files
    if ($LASTEXITCODE -eq 0) { break }
    if ($attempt -ge 3) { throw "signtool sign failed ($LASTEXITCODE)" }
    Write-Host "signtool sign failed ($LASTEXITCODE), trying again"
    Start-Sleep -Seconds (10 * $attempt)
}

& $signtool verify /pa /q $Files
if ($LASTEXITCODE) { throw "signtool verify failed ($LASTEXITCODE)" }
Write-Host "Signed: $(($Files | ForEach-Object { Split-Path $_ -Leaf }) -join ', ')"
