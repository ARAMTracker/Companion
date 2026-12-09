<#
.SYNOPSIS
    Signs a release of ARAM Tracker Companion that GitHub built.

.DESCRIPTION
    Releases are built by GitHub from the tagged source (.github/workflows/release.yml), so anyone can see what they
    download. This script adds the update signature, which needs the key that stays on this PC:

    1. Push a tag like v1.2.0. GitHub tests, builds and publishes ARAMTrackerCompanion.exe on that release.
    2. Run .\release.ps1 -Tag v1.2.0. It downloads that exe, works out its SHA-256, signs the version and the
       SHA-256 with the release key, and writes publish\release.json.
    3. Upload publish\release.json to the same release (with -Upload, if the gh tool is installed).
    4. On the website: Admin, Companion, Releases, Fetch from GitHub, then Publish.

    Without -Tag it builds on this PC instead, for testing. That exe is not the one GitHub built, so don't publish it.

    The key is never committed, uploaded or attached to anything.

.PARAMETER Tag
    The GitHub release to sign, like v1.2.0.

.PARAMETER Key
    The private release key. By default companion-signing-key.pem in the website's folder next to this one.

.PARAMETER Upload
    With -Tag: also uploads release.json to the release with the gh command-line tool.

.EXAMPLE
    .\release.ps1 -Tag v1.2.0
    .\release.ps1 -Tag v1.2.0 -Upload
#>
param(
    [string] $Tag = '',
    [string] $Key = (Join-Path $PSScriptRoot '..\ARAMTracker\companion-signing-key.pem'),
    [switch] $Upload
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

New-Item -ItemType Directory -Force (Join-Path $PSScriptRoot 'publish') | Out-Null
$exe = Join-Path $PSScriptRoot 'publish\ARAMTrackerCompanion.exe'

if ($Tag) {
    if ($Tag -notmatch '^v(\d+\.\d+\.\d+)$') {
        throw "The tag looks like v1.2.0, not '$Tag'."
    }

    $version = $Matches[1]
    $url = "https://github.com/$Repository/releases/download/$Tag/ARAMTrackerCompanion.exe"

    Write-Host "Downloading the exe GitHub built for $Tag..."
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $url -OutFile $exe -UseBasicParsing

    if ((Get-Item $exe).Length -lt 1MB) {
        throw "What came back from $url isn't the companion. Has GitHub finished building $Tag?"
    }
}
else {
    $project = [xml](Get-Content 'src\AramTrackerCompanion\AramTrackerCompanion.csproj')
    $version = ($project.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version

    if ($version -notmatch '^\d+\.\d+\.\d+$') {
        throw "The version in the project file, '$version', doesn't look like 1.2.0."
    }

    Write-Warning 'No -Tag, so this builds on this PC, for testing. Releases are built by GitHub: push a tag, then run .\release.ps1 -Tag v<version>.'

    dotnet test --configuration Release
    if ($LASTEXITCODE -ne 0) { throw 'The tests failed.' }

    dotnet publish src\AramTrackerCompanion -p:PublishProfile=win-x64
    if ($LASTEXITCODE -ne 0) { throw 'Publishing failed.' }
}

$sha256 = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()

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

$manifest = Join-Path $PSScriptRoot 'publish\release.json'
[IO.File]::WriteAllText($manifest, (@{ version = $version; sha256 = $sha256; signature = $signature; file = 'ARAMTrackerCompanion.exe' } | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))

Write-Host ''
Write-Host "Version   $version"
Write-Host "SHA-256   $sha256"
Write-Host "Signed    $manifest"

if (-not $Tag) {
    Write-Host ''
    Write-Host 'Built on this PC for testing. Do not attach these files to a release.'
    return
}

if ($Upload) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
        throw 'The gh command-line tool is needed for -Upload. Upload publish\release.json to the release by hand instead.'
    }

    gh release upload $Tag $manifest --repo $Repository --clobber
    if ($LASTEXITCODE -ne 0) { throw 'Uploading release.json failed.' }
    Write-Host ''
    Write-Host "release.json is on $Tag. Now Fetch from GitHub and Publish under Admin, Companion, Releases."
}
else {
    Write-Host ''
    Write-Host "Next: on https://github.com/$Repository/releases/tag/$Tag press Edit, drop publish\release.json into the files, and save. Then Fetch from GitHub and Publish under Admin, Companion, Releases."
}
