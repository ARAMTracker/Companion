<#
.SYNOPSIS
    Builds a development copy of ARAM Tracker Companion, which records games.

.DESCRIPTION
    It's the whole app, with one thing more: each ARAM and Mayhem game is written down, from champion select until some
    minutes after it, as everything the League client and the game say about it. To see what there is to build on.

    The recordings stay on this PC, in %AppData%\ARAMTrackerCompanion\recordings. "Open recordings" is in the tray menu.

    It isn't signed and isn't for anyone else: release.ps1 makes the builds for testers.

.PARAMETER Version
    The version it calls itself. At least that of the beta on the website, or it updates itself to that one.

.PARAMETER OutDir
    Where it goes, inside this folder. By default publish\dev; another folder lets it be built while the last one runs.

.EXAMPLE
    .\dev.ps1 -Version 1.9.27
#>
param(
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+$')] [string] $Version,
    [string] $OutDir = 'publish\dev'
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$out = Join-Path $PSScriptRoot $OutDir
New-Item -ItemType Directory -Force $out | Out-Null

dotnet publish src\AramTrackerCompanion -p:PublishProfile=win-x64 -p:DevBuild=true "-p:Version=$Version" "-p:PublishDir=$out/"
if ($LASTEXITCODE -ne 0) { throw 'Publishing failed.' }

Write-Host ''
Write-Host "Development build ${Version}: $out\ARAMTrackerCompanion.exe"
Write-Host 'Close the companion that is running first. Only one runs at a time.'
