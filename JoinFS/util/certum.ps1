<#
.SYNOPSIS
Logs Certum's SimplySign Desktop in and out on a Windows runner, for code signing in the cloud
(docs/installer/installer-plan.md §4.4, stage 6). sign.ps1 does the signing while the session is open.

.DESCRIPTION
SimplySign Desktop is Certum's own client: logged in, it puts the code-signing certificate into CurrentUser\My, with its
key in Certum's cloud. The login takes the account's email and a one-time code from the SimplySign phone app; one login
signs any number of files until logout. The code is computed here from the app's seed (the otpauth:// line of the QR code
shown when the app was activated), so the release workflow needs no phone.

  -Install   downloads the pinned SimplySign Desktop, checks its SHA-256 and Certum's signature, installs it silently
             and sets it to never show a login dialog (a dropped session then fails the signing, it doesn't hang).
  -Login     logs in with CERTUM_EMAIL and CERTUM_OTPAUTH, waits for the certificate CERTUM_CERT_SHA1 to appear.
  -Logout    closes SimplySign Desktop, which takes the certificate away. Safe to run when nothing was started.
  -Code      prints the current one-time code (for a check against the phone app; never in a workflow).

Certum allows one session at a time and each code once: the release workflow logs in once, in one job.

.EXAMPLE
JoinFS\util\certum.ps1 -Install
JoinFS\util\certum.ps1 -Login
JoinFS\util\certum.ps1 -Logout
#>
param(
    [switch]$Install,
    [switch]$Login,
    [switch]$Logout,
    [switch]$Code
)
$ErrorActionPreference = 'Stop'

# SimplySign Desktop, pinned; the hash checked by hand against the download, which is signed by Certum (Asseco)
$SsdVersion = '9.4.4.92'
$SsdSha256 = '8EC420FC27798B86078B7BD02FE7152097E1B3005BAB51820EACA8E57DF84DA3'
$SsdUrl = "https://files.certum.eu/software/SimplySignDesktop/Windows/$SsdVersion/SimplySignDesktop-$SsdVersion-64-bit-en.msi"
$SsdExe = Join-Path $env:ProgramFiles 'Certum\SimplySign Desktop\SimplySignDesktop.exe'
$SsdKey = 'HKCU:\Software\Certum\SimplySign'

function ConvertFrom-Base32([string]$text) {
    $alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'
    $text = ($text -replace '[\s=-]', '').ToUpperInvariant()
    $bytes = New-Object System.Collections.Generic.List[byte]
    $buffer = 0; $bits = 0
    foreach ($c in $text.ToCharArray()) {
        $v = $alphabet.IndexOf($c)
        if ($v -lt 0) { throw 'The TOTP secret is not Base32' }
        $buffer = (($buffer -shl 5) -bor $v) -band 0xFFFF; $bits += 5
        if ($bits -ge 8) { $bits -= 8; $bytes.Add([byte](($buffer -shr $bits) -band 0xFF)) }
    }
    return , $bytes.ToArray()
}

# The parts of an otpauth://totp/... line: secret, algorithm (SHA1 when absent, as the format says), digits, period.
function ConvertFrom-OtpAuth([string]$uri) {
    $uri = $uri.Trim().Trim('"', "'")
    if ($uri -notmatch '^otpauth://totp/[^?]*\?(.+)$') { throw 'CERTUM_OTPAUTH must be the whole otpauth://totp/... line of the QR code' }
    $p = @{}
    foreach ($pair in $Matches[1] -split '&') {
        $k, $v = $pair -split '=', 2
        $p[$k.ToLowerInvariant()] = [Uri]::UnescapeDataString($v)
    }
    if (-not $p.secret) { throw 'The otpauth line has no secret' }
    [pscustomobject]@{
        Key       = ConvertFrom-Base32 $p.secret
        Algorithm = if ($p.algorithm) { ($p.algorithm -replace '[-_]', '').ToUpperInvariant() } else { 'SHA1' }
        Digits    = if ($p.digits) { [int]$p.digits } else { 6 }
        Period    = if ($p.period) { [int]$p.period } else { 30 }
    }
}

# RFC 6238 (TOTP over RFC 4226's truncation)
function Get-Totp([byte[]]$Key, [string]$Algorithm, [int]$Digits, [long]$Counter) {
    $hmac = switch ($Algorithm) {
        'SHA1' { [System.Security.Cryptography.HMACSHA1]::new($Key) }
        'SHA256' { [System.Security.Cryptography.HMACSHA256]::new($Key) }
        'SHA512' { [System.Security.Cryptography.HMACSHA512]::new($Key) }
        default { throw "TOTP algorithm $Algorithm is not supported" }
    }
    try {
        $msg = [BitConverter]::GetBytes([long]$Counter)
        if ([BitConverter]::IsLittleEndian) { [Array]::Reverse($msg) }
        $h = $hmac.ComputeHash($msg)
    } finally { $hmac.Dispose() }
    $o = $h[$h.Length - 1] -band 0x0F
    $bin = (([int]($h[$o] -band 0x7F)) -shl 24) -bor (([int]$h[$o + 1]) -shl 16) -bor (([int]$h[$o + 2]) -shl 8) -bor [int]$h[$o + 3]
    return ($bin % [long][Math]::Pow(10, $Digits)).ToString().PadLeft($Digits, '0')
}

function Get-Thumbprint {
    $t = ($env:CERTUM_CERT_SHA1 -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()
    if ($t.Length -ne 40) { throw 'CERTUM_CERT_SHA1 must be the certificate''s SHA-1 thumbprint (40 hex digits)' }
    return $t
}

function Find-Certificate([string]$thumbprint) {
    Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Thumbprint -eq $thumbprint -and $_.HasPrivateKey } | Select-Object -First 1
}

if ($Install) {
    if (Test-Path $SsdExe) { Write-Host "SimplySign Desktop is installed already"; return }
    $msi = Join-Path $env:RUNNER_TEMP "SimplySignDesktop-$SsdVersion.msi"
    if (-not $env:RUNNER_TEMP) { $msi = Join-Path $env:TEMP "SimplySignDesktop-$SsdVersion.msi" }
    Invoke-WebRequest $SsdUrl -OutFile $msi -TimeoutSec 180
    if ((Get-FileHash $msi -Algorithm SHA256).Hash -ne $SsdSha256) { throw 'The SimplySign Desktop installer is not the one pinned here' }
    $sig = Get-AuthenticodeSignature $msi
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'Asseco|Certum') { throw "The SimplySign Desktop installer is not signed by Certum ($($sig.Status))" }
    $p = Start-Process msiexec.exe -ArgumentList '/i', "`"$msi`"", '/quiet', '/norestart', 'ALLUSERS=1', 'REBOOT=ReallySuppress' -Wait -PassThru
    if ($p.ExitCode -notin 0, 3010) { throw "SimplySign Desktop did not install ($($p.ExitCode))" }
    if (-not (Test-Path $SsdExe)) { throw "SimplySign Desktop is not at $SsdExe" }
    # no dialogs: a lost session must fail the signing, not wait for someone to log in
    New-Item -Force $SsdKey | Out-Null
    foreach ($name in 'ShowLoginDialogOnStart', 'ShowLoginDialogOnAppRequest', 'RememberLastUserName', 'Autostart') {
        New-ItemProperty -Path $SsdKey -Name $name -Value 0 -PropertyType DWord -Force | Out-Null
    }
    foreach ($name in 'UnregisterCertificatesOnDisconnect', 'RememberPINinCSP', 'ForgetPINinCSPonDisconnect') {
        New-ItemProperty -Path $SsdKey -Name $name -Value 1 -PropertyType DWord -Force | Out-Null
    }
    Write-Host "SimplySign Desktop $SsdVersion installed"
}

if ($Code) {
    $otp = ConvertFrom-OtpAuth $env:CERTUM_OTPAUTH
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    Get-Totp $otp.Key $otp.Algorithm $otp.Digits ([Math]::Floor($now / $otp.Period))
}

if ($Login) {
    if (-not $env:CERTUM_EMAIL) { throw 'CERTUM_EMAIL is not set' }
    $thumbprint = Get-Thumbprint
    $otp = ConvertFrom-OtpAuth $env:CERTUM_OTPAUTH
    if ($env:GITHUB_ACTIONS) { Write-Host "::add-mask::$env:CERTUM_EMAIL" }
    $lastCounter = -1
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        # a fresh code with time to spare: Certum takes each code once, and not one refused in the same window
        while ($true) {
            $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
            $counter = [Math]::Floor($now / $otp.Period)
            $left = $otp.Period - ($now % $otp.Period)
            if ($counter -gt $lastCounter -and $left -ge 20) { break }
            Start-Sleep -Seconds ($left + 1)
        }
        $lastCounter = $counter
        $totp = Get-Totp $otp.Key $otp.Algorithm $otp.Digits $counter
        if ($env:GITHUB_ACTIONS) { Write-Host "::add-mask::$totp" }

        Write-Host "SimplySign login, attempt $attempt"
        Start-Process -FilePath $SsdExe -ArgumentList '/autologin', $env:CERTUM_EMAIL, $totp
        $deadline = (Get-Date).AddSeconds(45)
        while ((Get-Date) -lt $deadline) {
            $cert = Find-Certificate $thumbprint
            if ($cert) {
                Write-Host ("Logged in: certificate {0}, valid until {1:yyyy-MM-dd}" -f $cert.Thumbprint, $cert.NotAfter)
                if ($cert.NotAfter -lt (Get-Date).AddDays(30)) { Write-Host "::warning::The code-signing certificate expires on $($cert.NotAfter.ToString('yyyy-MM-dd'))" }
                return
            }
            Start-Sleep -Seconds 2
        }
        $windows = Get-Process SimplySignDesktop -ErrorAction SilentlyContinue | Where-Object MainWindowTitle | ForEach-Object MainWindowTitle
        Write-Host "No certificate after 45 s; SimplySign windows: $($windows -join ' | ')"
        $null = (Start-Process -FilePath $SsdExe -ArgumentList '/close' -PassThru).WaitForExit(15000)
        Get-Process SimplySignDesktop -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep -Seconds 3
    }
    throw "SimplySign login failed: certificate $thumbprint did not appear in CurrentUser\My"
}

if ($Logout) {
    if (-not (Get-Process SimplySignDesktop -ErrorAction SilentlyContinue)) { Write-Host 'SimplySign Desktop is not running'; return }
    if (Test-Path $SsdExe) {
        $p = Start-Process -FilePath $SsdExe -ArgumentList '/close' -PassThru
        $null = $p.WaitForExit(15000)
        Start-Sleep -Seconds 3
    }
    Get-Process SimplySignDesktop -ErrorAction SilentlyContinue | Stop-Process -Force
    Write-Host 'SimplySign Desktop closed'
}
