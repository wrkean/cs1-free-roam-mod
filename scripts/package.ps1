# Builds Free Roam and packages it as a zip for distribution.
#
# The mod references the game's own assemblies, so this must run on a machine
# with Cities: Skylines installed. Point CITIES_SKYLINES_DIR (or GameDir) at the
# game folder. On a tag build, GITHUB_REF_NAME is used as the version.
$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")

$gameDir = $env:CITIES_SKYLINES_DIR
if (-not $gameDir) { $gameDir = $env:GameDir }
if (-not $gameDir) {
    Write-Error "Set CITIES_SKYLINES_DIR (or GameDir) to the Cities: Skylines folder"
    exit 1
}

dotnet build -v q --nologo "-p:GameDir=$gameDir"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$modDir = Join-Path $gameDir "Files/Mods/Free Roam"
$dll = Join-Path $modDir "FreeRoam.dll"
if (-not (Test-Path $dll)) {
    Write-Error "$dll was not produced"
    exit 1
}

$version = $env:GITHUB_REF_NAME
if (-not $version) {
    $match = Select-String -Path "AssemblyInfo.cs" -Pattern 'AssemblyInformationalVersion\("([^"]+)"\)'
    $version = "v" + $match.Matches[0].Groups[1].Value
}

$stage = Join-Path ([System.IO.Path]::GetTempPath()) ("freeroam-" + [guid]::NewGuid().ToString("N"))
try {
    $modStage = Join-Path $stage "Free Roam"
    New-Item -ItemType Directory -Force -Path $modStage | Out-Null
    Copy-Item $dll $modStage
    Copy-Item "lib/CitiesHarmony.API.dll" $modStage

    @'
Free Roam - Cities: Skylines 1 mod
==================================

Requirements
------------
- Cities: Skylines 1
- CitiesHarmony (https://steamcommunity.com/sharedfiles/filedetails/?id=2040656402)

Install
-------
Copy this "Free Roam" folder into:
  <Cities: Skylines>\Files\Mods\

Then start the game and enable "Free Roam" in Content Manager -> Mods.

Controls
--------
F5    pick a start point (first press) / enter or exit Free Roam
WASD  walk / drive
Tab   drive or summon the pickup / exit the car
E     enter the nearest car (yours, traffic or parked)
V     first / third person
H     show / hide the HUD
R     reset position or car
Esc   cancel start selection / exit Free Roam

See the README for details.
'@ | Set-Content -Path (Join-Path $modStage "INSTALL.txt") -Encoding UTF8

    New-Item -ItemType Directory -Force -Path "dist" | Out-Null
    $out = Join-Path "dist" "FreeRoam-$version.zip"
    if (Test-Path $out) { Remove-Item $out }
    Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $out
    Write-Host "Packaged $out"
}
finally {
    if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
}
