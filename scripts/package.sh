#!/usr/bin/env bash
# Builds Free Roam and packages it as a zip for distribution.
#
# The mod references the game's own assemblies, so this must run on a machine
# with Cities: Skylines installed. Point CITIES_SKYLINES_DIR (or GameDir) at the
# game folder. On a tag build, GITHUB_REF_NAME is used as the version.
set -euo pipefail
cd "$(dirname "$0")/.."

GAME_DIR="${CITIES_SKYLINES_DIR:-${GameDir:-}}"
if [ -z "$GAME_DIR" ]; then
    echo "error: set CITIES_SKYLINES_DIR (or GameDir) to the Cities: Skylines folder" >&2
    exit 1
fi

dotnet build -v q --nologo -p:GameDir="$GAME_DIR"

MOD_DIR="$GAME_DIR/Files/Mods/Free Roam"
if [ ! -f "$MOD_DIR/FreeRoam.dll" ]; then
    echo "error: $MOD_DIR/FreeRoam.dll was not produced" >&2
    exit 1
fi

VERSION="${GITHUB_REF_NAME:-}"
if [ -z "$VERSION" ]; then
    VERSION="v$(sed -n 's/.*AssemblyInformationalVersion("\([^"]*\)").*/\1/p' AssemblyInfo.cs)"
fi

STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT
mkdir -p "$STAGE/Free Roam"
cp "$MOD_DIR/FreeRoam.dll" "$STAGE/Free Roam/"
cp lib/CitiesHarmony.API.dll "$STAGE/Free Roam/"
cat > "$STAGE/Free Roam/INSTALL.txt" <<'EOF'
Free Roam - Cities: Skylines 1 mod
==================================

Requirements
------------
- Cities: Skylines 1
- CitiesHarmony (https://steamcommunity.com/sharedfiles/filedetails/?id=2040656402)

Install
-------
Copy this "Free Roam" folder into:
  <Cities: Skylines>/Files/Mods/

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
EOF

mkdir -p dist
OUT="dist/FreeRoam-${VERSION}.zip"
python3 - "$STAGE" "$OUT" <<'PY'
import os, sys, zipfile
stage, out = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    for root, _dirs, files in os.walk(stage):
        for name in files:
            path = os.path.join(root, name)
            z.write(path, os.path.relpath(path, stage))
PY
echo "Packaged $OUT"
