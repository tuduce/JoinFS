<#
.SYNOPSIS
Builds one variant of JoinFS and packages it: an installer for the simulator variants, a zip for CONSOLE
(docs/installer/installer-plan.md §4.1). buildAll.ps1 runs it for every variant; the release workflow does too.

.EXAMPLE
JoinFS\util\package.ps1 -Configuration FS2024
JoinFS\util\package.ps1 -Configuration CONSOLE -Arch x64 -Version 26.9
JoinFS\util\package.ps1 -Configuration FSX -Version 26.9 -BuildOnly
JoinFS\util\package.ps1 -Configuration FSX -Version 26.9 -From builds\FSX-x86

.DESCRIPTION
Three steps: build, sign the app's own files (sign.ps1), package. The release workflow splits them: its build jobs run
with -BuildOnly, then one job signs and packages every build with -From, so Certum's cloud signing logs in once.

.PARAMETER Version
Stamped into the build (file, assembly and product version) and the file names. Without it, the version in
JoinFS.csproj is used and nothing is stamped.

.PARAMETER Arch
CONSOLE only, x64 or ARM64 (default ARM64, as JoinFS.csproj). The other variants have theirs: FSX and P3D are x86,
the rest x64.

.PARAMETER BuildOnly
Build, then stop: nothing signed or packaged.

.PARAMETER From
Don't build: sign and package the build output in this folder (the one a -BuildOnly run wrote, copied).
#>
param(
    [Parameter(Mandatory)][ValidateSet('FS2024', 'FS2020', 'FSX', 'P3D', 'XPLANE', 'CONSOLE')][string]$Configuration,
    [ValidatePattern('^\d+\.\d+(\.\d+)?$')][string]$Version,
    [ValidateSet('x64', 'x86', 'ARM64')][string]$Arch,
    [string]$OutputDir,
    [switch]$BuildOnly,
    [string]$From
)
$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$project = Join-Path $repo 'JoinFS\JoinFS.csproj'
if (-not $OutputDir) { $OutputDir = Join-Path $repo 'JoinFS\Installer\bin' }
New-Item -ItemType Directory -Force $OutputDir | Out-Null

$expected = switch ($Configuration) { 'FSX' { 'x86' } 'P3D' { 'x86' } 'CONSOLE' { 'ARM64' } default { 'x64' } }
if (-not $Arch) { $Arch = $expected }
if ($Configuration -ne 'CONSOLE' -and $Arch -ne $expected) { throw "$Configuration is $expected, not $Arch" }
if ($Configuration -eq 'CONSOLE' -and $Arch -eq 'x86') { throw 'CONSOLE is x64 or ARM64' }

$stamp = @()
if ($Version) {
    $stamp = "-p:Version=$Version", "-p:FileVersion=$Version", "-p:AssemblyVersion=$Version", "-p:InformationalVersion=$Version"
} else {
    $Version = ([xml](Get-Content $project)).Project.PropertyGroup.FileVersion | Where-Object { $_ } | Select-Object -First 1
}

if ($BuildOnly -and $From) { throw '-BuildOnly and -From exclude each other' }
if ($From) {
    $built = (Resolve-Path $From).Path
} else {
    # PlatformTarget always: JoinFS.csproj's CONSOLE pins ARM64, and the x86 variants must not pick up anything else
    Write-Host "Building $Configuration ($Arch) v$Version"
    dotnet build $project -c $Configuration "-p:PlatformTarget=$Arch" @stamp
    if ($LASTEXITCODE) { throw "dotnet build failed ($LASTEXITCODE)" }

    $framework = if ($Configuration -eq 'CONSOLE') { 'net10.0' } else { 'net10.0-windows' }
    $built = Join-Path $repo "JoinFS\bin\$Configuration\$framework"
    if ($BuildOnly) { Write-Host "Built $built"; return }
}

# the app's own files: its exe and assemblies with their culture satellites, and the X-Plane plugin (Windows only;
# lin.xpl is not a Windows file). The libraries it uses come signed by their publishers, or not at all.
$sign = Join-Path $PSScriptRoot 'sign.ps1'
& $sign @(Get-ChildItem $built -File -Recurse |
    Where-Object { ($_.Name -like 'JoinFS*' -and $_.Extension -in '.exe', '.dll') -or $_.Name -eq 'win.xpl' } | ForEach-Object FullName)

if ($Configuration -eq 'CONSOLE') {
    $zip = Join-Path $OutputDir "JoinFS-CONSOLE-$Arch-$Version.zip"
    Compress-Archive -Path (Join-Path $built '*') -DestinationPath $zip -Force
    Write-Host "Wrote $zip"
    return
}

# $env:ISCC first: the release workflow installs the pinned version there
$iscc = if ($env:ISCC -and (Test-Path $env:ISCC)) { $env:ISCC } else { (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source }
if (-not $iscc) {
    $iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $iscc) { throw 'Inno Setup 6.7 or later is needed (winget install JRSoftware.InnoSetup)' }

$defines = "/DVariant=$Configuration", "/DAppVersion=$Version", "/DSourceDir=$built", "/DOutputDir=$OutputDir"
# the setup and its uninstaller, through Inno's Sign Tool (JoinFS.iss); it passes the file, quoted, as $f. The Sign
# Tool runs in this same PowerShell: Windows PowerShell started from pwsh inherits pwsh's PSModulePath and loses modules.
$shell = (Get-Process -Id $PID).Path
if (& $sign -Enabled) { $defines += '/DSignTool=joinfs', "/Sjoinfs=`$q$shell`$q -NoProfile -ExecutionPolicy Bypass -File `$q$sign`$q `$f" }
& $iscc /Q @defines (Join-Path $repo 'JoinFS\Installer\JoinFS.iss')
if ($LASTEXITCODE) { throw "ISCC failed ($LASTEXITCODE)" }
Write-Host "Wrote $(Join-Path $OutputDir "JoinFS-$Configuration-Setup-$Version.exe")"
