# Builds every variant and packages it into JoinFS\Installer\bin: an installer each for the simulator variants, a zip
# per architecture for CONSOLE. The version is JoinFS.csproj's unless -Version is given. Needs Inno Setup 6.7 or later.
#
#   JoinFS\util\buildAll.ps1 [-Version 26.9]
param([string]$Version)
$ErrorActionPreference = 'Stop'

$builds = @(
    @{ Configuration = 'FS2024' }, @{ Configuration = 'FS2020' }, @{ Configuration = 'FSX' }, @{ Configuration = 'P3D' },
    @{ Configuration = 'XPLANE' }, @{ Configuration = 'CONSOLE'; Arch = 'x64' }, @{ Configuration = 'CONSOLE'; Arch = 'ARM64' }
)
foreach ($build in $builds) {
    if ($Version) { $build.Version = $Version }
    & (Join-Path $PSScriptRoot 'package.ps1') @build
}
