<#
.SYNOPSIS
    Builds, signs and describes a release of ARAM Tracker Companion.

.DESCRIPTION
    Runs the tests, publishes the single-file exe to publish\, works out its SHA-256, signs the version and the
    SHA-256 with the release key, and writes publish\release.json. Attach both files to a GitHub release named
    v<version>, then use Fetch from GitHub and Publish under Admin, Companion, Releases on the website.

    The key stays on this PC. It is never committed, uploaded or attached to anything.

.PARAMETER Key
    The private release key. By default companion-signing-key.pem in the website's folder next to this one.

.PARAMETER Upload
    Also creates the GitHub release with the gh command-line tool, as a draft to check before publishing.

.EXAMPLE
    .\release.ps1
    .\release.ps1 -Upload
#>
param(
    [string] $Key = (Join-Path $PSScriptRoot '..\ARAMTracker\companion-signing-key.pem'),
    [switch] $Upload
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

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
$project = [xml](Get-Content 'src\AramTrackerCompanion\AramTrackerCompanion.csproj')
$version = ($project.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version

if ($version -notmatch '^\d+\.\d+\.\d+$') {
    throw "The version in the project file, '$version', doesn't look like 1.2.0."
}

# The key must be the one the app checks against, or every companion would refuse this release.
$builtIn = Get-PemBody ([regex]::Match((Get-Content 'src\AramTrackerCompanion\Updates\UpdateVerifier.cs' -Raw), '(?s)-----BEGIN PUBLIC KEY-----.*?-----END PUBLIC KEY-----').Value)
$ours = Get-PemBody ((Invoke-Quietly { & $openssl pkey -in $Key -pubout }) -join "`n")

if (-not $builtIn -or $builtIn -ne $ours) {
    throw 'This key is not the one built into the app (Updates\UpdateVerifier.cs). Companions would refuse the release.'
}

Write-Host "Testing $version..."
dotnet test --configuration Release
if ($LASTEXITCODE -ne 0) { throw 'The tests failed.' }

Write-Host 'Publishing...'
dotnet publish src\AramTrackerCompanion -p:PublishProfile=win-x64
if ($LASTEXITCODE -ne 0) { throw 'Publishing failed.' }

$exe = Join-Path $PSScriptRoot 'publish\ARAMTrackerCompanion.exe'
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
Write-Host "Files     $exe"
Write-Host "          $manifest"

if ($Upload) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
        throw 'The gh command-line tool is needed for -Upload.'
    }

    gh release create "v$version" $exe $manifest --title "ARAM Tracker Companion $version" --generate-notes --draft
    if ($LASTEXITCODE -ne 0) { throw 'Creating the GitHub release failed.' }
    Write-Host ''
    Write-Host "A draft release v$version is on GitHub. Check it and publish it there, then Fetch from GitHub and Publish on the website."
}
else {
    Write-Host ''
    Write-Host "Next: make a GitHub release named v$version with both files attached, then Fetch from GitHub and Publish under Admin, Companion, Releases."
}
