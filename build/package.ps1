<#
.SYNOPSIS
    Publishes the desktop app and packs it with Velopack, so installed copies can update themselves.

.DESCRIPTION
    For each runtime identifier, runs a self-contained, single-file `dotnet publish` and then `vpk pack` with
    the runtime as the Velopack channel (win-x64, osx-arm64, ...). Only portable builds are made, no installers.
    That writes, into the output folder:
      win-*    SmartBudget-<rid>-Portable.zip
      linux-*  SmartBudget-<rid>.AppImage
      osx-*    SmartBudget-<rid>-Portable.zip (an .app bundle)
    plus the update feed the app reads: releases.<rid>.json and SmartBudget-<version>-<rid>-full.nupkg.
    Each runtime has to be packed on its own OS (Windows on Windows, and so on).

.EXAMPLE
    ./build/package.ps1 -Version 1.2.3 -Runtime win-x64, win-arm64
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Version,

    [Parameter(Mandatory)]
    [string[]] $Runtime,

    [string] $OutputDir = 'dist'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'SmartBudget.Desktop/SmartBudget.Desktop.csproj'
$outDir = if ([IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $root $OutputDir }
$outDir = [IO.Path]::GetFullPath($outDir)
$stagingRoot = Join-Path $root 'artifacts/package'

$packId = 'SmartBudget'
$packTitle = 'SmartBudget'
$executable = 'SmartBudget'

function Invoke-Native {
    param([string] $File, [string[]] $Arguments)
    & $File @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$File $($Arguments[0]) exited with code $LASTEXITCODE" }
}

Push-Location $root
try {
    # vpk is pinned in dotnet-tools.json.
    Invoke-Native dotnet @('tool', 'restore')
    New-Item -ItemType Directory -Force $outDir | Out-Null

    foreach ($rid in $Runtime) {
        $publishDir = Join-Path $stagingRoot $rid
        if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }

        Write-Host "Publishing $rid ($Version)"
        Invoke-Native dotnet @(
            'publish', $project,
            '--configuration', 'Release',
            '--runtime', $rid,
            '--self-contained',
            '--output', $publishDir,
            "-p:Version=$Version",
            # One executable instead of ~230 runtime files. Native libraries (Skia, HarfBuzz, ANGLE, SQLite)
            # stay next to it rather than being extracted to a temp folder on every start.
            '-p:PublishSingleFile=true',
            '-p:IncludeNativeLibrariesForSelfExtract=false',
            '-p:DebugType=None'
        )
        # Some native packages (SkiaSharp, HarfBuzzSharp) ship their own symbols; users don't need them.
        Get-ChildItem $publishDir -Filter *.pdb | Remove-Item -Force

        $mainExe = if ($rid -like 'win-*') { "$executable.exe" } else { $executable }

        Write-Host "Packing $rid"
        # Portable builds only. Linux has no installer to skip: its AppImage is already portable.
        $noInstaller = if ($rid -like 'linux-*') { @() } else { @('--noInst') }
        Invoke-Native dotnet (@(
            'vpk', 'pack',
            '--packId', $packId,
            '--packVersion', $Version,
            '--packTitle', $packTitle,
            '--packAuthors', 'jerhemy',
            '--packDir', $publishDir,
            '--mainExe', $mainExe,
            '--runtime', $rid,
            '--channel', $rid,
            '--outputDir', $outDir,
            '--yes'
        ) + $noInstaller)
    }

    # vpk also writes assets.<rid>.json (only read by `vpk upload`) and RELEASES-<rid> (for apps migrating from
    # Squirrel). The app's updater reads neither, so keep them out of the release. This runs after every runtime is
    # packed because packing one runtime rewrites the RELEASES files of the others already in the folder.
    foreach ($rid in $Runtime) {
        Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $outDir "assets.$rid.json"), (Join-Path $outDir "RELEASES-$rid")
    }
}
finally {
    Pop-Location
}

Get-ChildItem $outDir | ForEach-Object { Write-Host "  $($_.Name)" }
