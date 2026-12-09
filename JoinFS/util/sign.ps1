<#
.SYNOPSIS
Signs files with the JoinFS code-signing certificate (Certum cloud signing; docs/installer/installer-plan.md §4.4,
stage 6). A placeholder until the certificate is verified.

.DESCRIPTION
Signing is on when CERTUM_CERT_SHA1 is set (the workflow fills it from the secret of the same name). Until stage 6
nobody sets it: the script says what it skipped and succeeds, so the build, the installers and the release work
unsigned. Setting the secret before stage 6 has filled in the signing fails the build on purpose, rather than
shipping unsigned files from a build that should have signed them.

package.ps1 calls it for the app's own files after the build, and Inno Setup calls it, as the Sign Tool "joinfs", for
the setup and its uninstaller.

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

# Stage 6: sign each file with the certificate CERTUM_CERT_SHA1 names (SHA-256 digest, RFC 3161 timestamp), then check
# the signature, failing the build on any error.
throw 'Code signing is not set up yet (docs/installer/installer-plan.md, stage 6); remove the CERTUM_CERT_SHA1 secret to build unsigned'
