<#
.SYNOPSIS
    Signs a release of ARAM Tracker Companion for the website to offer.

.DESCRIPTION
    Releases for everyone are built by GitHub Actions from a tagged commit (.github/workflows/release.yml), so anyone
    can see what was built from what, and Windows code-signs them there once signing is set up (docs/releasing.md).
    GitHub doesn't publish them: the website does. This script adds the update signature, which needs the key that
    stays on this PC:

    1. Push a tag like v2.1.0. GitHub Actions tests, builds and attests the exe, and keeps it on the run as an artifact.
    2. Download the artifact from the run (Actions, the run for the tag, Artifacts) and unzip it.
    3. Run .\release.ps1 -Exe <the unzipped ARAMTrackerCompanion.exe>. It checks the file, works out its SHA-256,
       signs the version and the SHA-256 with the release key, and writes publish\release.json beside a copy of the exe.
    4. On the website: Admin, Companion, Releases, Upload a release, with both files.

    Without -Exe it builds on this PC instead. That's for testing, and for beta testers: with -Version 2.0.1 it builds
    and signs that version. It isn't code-signed for Windows, so players see Windows' warning.

    The key is never committed, uploaded or attached to anything.

.PARAMETER Exe
    The exe GitHub Actions built, downloaded from its run. Its version is read from the file.

.PARAMETER Key
    The private release key. By default companion-signing-key.pem in the website's folder next to this one.

.PARAMETER Version
    Without -Exe: the version to build and sign, like 2.0.1, instead of the project file's. With -Exe: the version the
    file must be, as a check. A beta tester's companion only moves up, so each beta needs a higher number, and the
    release for everyone after it a higher one still.

.PARAMETER OutDir
    Where the exe and release.json go, inside this folder. By default publish; another folder lets a build run while
    the last one is open.

.EXAMPLE
    .\release.ps1 -Exe ~\Downloads\ARAMTrackerCompanion-v2.1.0\ARAMTrackerCompanion.exe
    .\release.ps1 -Version 2.0.1
#>
param(
    [string] $Exe = '',
    [string] $Version = '',
    [string] $Key = (Join-Path $PSScriptRoot '..\ARAMTracker\companion-signing-key.pem'),
    [string] $OutDir = 'publish'
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$Repository = 'ARAMTracker/Companion'

function Find-OpenSsl {
    $found = Get-Command openssl -ErrorAction SilentlyContinue
    if ($found) { return $found.Source }

    foreach ($candidate in @("$env:ProgramFiles\Git\usr\bin\openssl.exe", "$env:ProgramFiles\Git\mingw64\bin\openssl.exe")) {
        if (Test-Path $candidate) { return $candidate }
    }

    throw 'OpenSSL was not found. It comes with Git for Windows.'
}

# Windows PowerShell turns anything a program writes to stderr into an error when errors stop the script.
function Invoke-Quietly([scriptblock] $command) {
    $ErrorActionPreference = 'Continue'
    & $command 2>$null
}

function Get-PemBody([string] $pem) {
    return (($pem -split "`n") | Where-Object { $_ -notmatch '-----' } | ForEach-Object { $_.Trim() }) -join ''
}

if (-not (Test-Path $Key)) {
    throw "The release key isn't at $Key. Pass -Key with its path."
}

$openssl = Find-OpenSsl

# The key must be the one the app checks against, or every companion would refuse this release.
$builtIn = Get-PemBody ([regex]::Match((Get-Content 'src\AramTrackerCompanion\Updates\UpdateVerifier.cs' -Raw), '(?s)-----BEGIN PUBLIC KEY-----.*?-----END PUBLIC KEY-----').Value)
$ours = Get-PemBody ((Invoke-Quietly { & $openssl pkey -in $Key -pubout }) -join "`n")

if (-not $builtIn -or $builtIn -ne $ours) {
    throw 'This key is not the one built into the app (Updates\UpdateVerifier.cs). Companions would refuse the release.'
}

$out = Join-Path $PSScriptRoot $OutDir
New-Item -ItemType Directory -Force $out | Out-Null
$released = Join-Path $out 'ARAMTrackerCompanion.exe'

if ($Exe) {
    if (-not (Test-Path $Exe -PathType Leaf)) {
        throw "There's no file at $Exe. Download the artifact from the run on https://github.com/$Repository/actions and unzip it."
    }

    $info = (Get-Item $Exe).VersionInfo
    if ($info.ProductName -ne 'ARAM Tracker Companion' -or (Get-Item $Exe).Length -lt 1MB) {
        throw "$Exe isn't the companion."
    }

    $version = ($info.ProductVersion -split '[+-]')[0]
    if ($version -notmatch '^\d+\.\d+\.\d+$') {
        throw "The file says it's version '$($info.ProductVersion)', which doesn't look like 2.1.0."
    }
    if ($Version -and $Version -ne $version) {
        throw "The file is version $version, not $Version."
    }

    # Signed for Windows by the workflow once signing is set up. Without it, players see Windows' warning: it's said,
    # not refused, until there is signing.
    $authenticode = Get-AuthenticodeSignature $Exe
    if ($authenticode.Status -eq 'Valid') {
        Write-Host "Code-signed by $($authenticode.SignerCertificate.Subject)"
    }
    else {
        Write-Warning "The exe isn't code-signed for Windows ($($authenticode.Status)), so SmartScreen and Edge will warn players. See docs\releasing.md."
    }

    if ((Resolve-Path $Exe).Path -ne $released) {
        Copy-Item $Exe $released -Force
    }
}
else {
    $project = [xml](Get-Content 'src\AramTrackerCompanion\AramTrackerCompanion.csproj')
    $version = if ($Version) { $Version } else { ($project.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version }

    if ($version -notmatch '^\d+\.\d+\.\d+$') {
        throw "The version in the project file, '$version', doesn't look like 1.2.0."
    }

    Write-Warning "No -Exe, so this builds $version on this PC, for testing or beta testers. Releases for everyone are built by GitHub Actions: push a tag, then run .\release.ps1 -Exe with the exe from its run."

    dotnet test --configuration Release
    if ($LASTEXITCODE -ne 0) { throw 'The tests failed.' }

    dotnet publish src\AramTrackerCompanion -p:PublishProfile=win-x64 "-p:Version=$version" "-p:PublishDir=$out/"
    if ($LASTEXITCODE -ne 0) { throw 'Publishing failed.' }

    # A development build records games (Dev\GameRecorder). It must never be signed.
    $built = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'src\AramTrackerCompanion\bin\Release\net10.0-windows\win-x64\ARAMTrackerCompanion.dll'), [Text.Encoding]::GetEncoding(28591))
    if ($built.Contains('GameRecorder')) { throw 'This build has the development recorder in it. Delete the obj and bin folders and try again.' }
}

$sha256 = (Get-FileHash $released -Algorithm SHA256).Hash.ToLowerInvariant()

# The signed text is exact: no BOM, and \n between the lines, as the app and the website build it.
$message = Join-Path $env:TEMP "companion-release-$version.txt"
$signatureFile = "$message.sig"
[IO.File]::WriteAllText($message, "aramtracker-companion`n$version`n$sha256", (New-Object Text.UTF8Encoding $false))

try {
    Invoke-Quietly { & $openssl dgst -sha256 -sign $Key -out $signatureFile $message }
    if ($LASTEXITCODE -ne 0) { throw 'Signing failed.' }
    $signature = [Convert]::ToBase64String([IO.File]::ReadAllBytes($signatureFile))
}
finally {
    Remove-Item $message, $signatureFile -ErrorAction SilentlyContinue
}

$manifest = Join-Path $out 'release.json'
[IO.File]::WriteAllText($manifest, (@{ version = $version; sha256 = $sha256; signature = $signature; file = 'ARAMTrackerCompanion.exe' } | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))

Write-Host ''
Write-Host "Version   $version"
Write-Host "SHA-256   $sha256"
Write-Host "Signed    $manifest"

# For a release for everyone: the winget manifests, so it can be installed with "winget install ARAMTracker.Companion"
# once Microsoft has taken them (docs\releasing.md). They point at the file where the website's upload puts it.
if ($Exe) {
    $winget = Join-Path $out "winget\$version"
    New-Item -ItemType Directory -Force $winget | Out-Null
    $schema = '1.9.0'
    $utf8 = New-Object Text.UTF8Encoding $false
    $files = @{
        'ARAMTracker.Companion.yaml' = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.$schema.schema.json
PackageIdentifier: ARAMTracker.Companion
PackageVersion: $version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: $schema
"@
        'ARAMTracker.Companion.installer.yaml' = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.$schema.schema.json
PackageIdentifier: ARAMTracker.Companion
PackageVersion: $version
MinimumOSVersion: 10.0.17763.0
InstallerType: portable
Commands:
- aramtracker-companion
ReleaseDate: $((Get-Date).ToString('yyyy-MM-dd'))
Installers:
- Architecture: x64
  InstallerUrl: https://aramtracker.com/downloads/companion/$version/ARAMTrackerCompanion.exe
  InstallerSha256: $($sha256.ToUpperInvariant())
ManifestType: installer
ManifestVersion: $schema
"@
        'ARAMTracker.Companion.locale.en-US.yaml' = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.$schema.schema.json
PackageIdentifier: ARAMTracker.Companion
PackageVersion: $version
PackageLocale: en-US
Publisher: ARAM Tracker
PublisherUrl: https://aramtracker.com/
PrivacyUrl: https://aramtracker.com/privacy
PackageName: ARAM Tracker Companion
PackageUrl: https://aramtracker.com/
License: Freeware
Copyright: Copyright (c) 2026 ARAM Tracker
ShortDescription: Sends your ARAM and ARAM Mayhem games to ARAM Tracker, with builds and your month beside the League client.
Description: |-
  ARAM Tracker Companion sits in the tray while you play League of Legends' ARAM and ARAM Mayhem. It sends your finished
  games to ARAM Tracker, shows builds and augments in champion select, and what each game scored. It only reads from the
  League client and changes nothing in it. A minimal mode only sends games, for players with other League apps.
Moniker: aramtracker
Tags:
- league-of-legends
- aram
- tracker
- stats
ManifestType: defaultLocale
ManifestVersion: $schema
"@
    }
    foreach ($name in $files.Keys) {
        [IO.File]::WriteAllText((Join-Path $winget $name), ($files[$name] -replace "`r`n", "`n") + "`n", $utf8)
    }
}

Write-Host ''
if ($Exe) {
    Write-Host "Next: on the website, Admin, Companion, Releases, Upload a release, with $released and $manifest."
    Write-Host 'Then send the exe to Microsoft as a software developer (docs\releasing.md), so Defender knows it.'
    Write-Host "Once it's live on the website: submit $winget to winget (docs\releasing.md)."
}
else {
    Write-Host 'Built on this PC, for testing or beta testers: upload it on the website as a beta, not for everyone.'
}
