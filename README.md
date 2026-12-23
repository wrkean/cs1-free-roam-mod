# Free Roam — Cities: Skylines mod

A Cities: Skylines 1 mod that lets you directly walk and drive around your city. It runs as its own mod assembly and uses CitiesHarmony for its Harmony patches.

## Features

- **Direct player control** — steer and move the car/character yourself (not a follow camera).
- **Pick your starting point** — the first `F5` lets you click anywhere on the map to start, with a live ground marker showing where you will spawn.
- **Walking** — WASD movement, sprint, jump, mouse-look, third-person and first-person views.
- **Driving** — arcade car physics, steering, handbrake, a smooth chase camera and a first-person driver view.
- **Take over real cars** — walk up to any car in traffic or parked on the street and press `E`, or click a car and choose to drive it. The vehicle is removed from the simulation and handed to you.
- **Vehicle audio** — synthesized engine and tyre sound driven by speed and throttle.
- **Summon a pickup** — `Tab` spawns the default pickup right where your character stands.
- **Game assets** — uses real `VehicleInfo` and `CitizenInfo` prefabs from the game.
- **Safe restore** — restores the game camera, UI and cursor when leaving Free Roam.

## Controls

| Key | Action |
| --- | --- |
| `F5` | Pick a start point (first press) / enter or exit Free Roam |
| `WASD` | Walk (walking) / accelerate, brake & steer (driving) |
| `Shift` | Sprint while walking |
| `Space` | Jump (walking) / handbrake (driving) |
| `V` | Toggle first-person / third-person view |
| `Tab` | Enter / leave car (spawns the pickup at your position when none is nearby) |
| `E` | Enter the nearest car (yours, traffic or parked) |
| `Click` | While walking: click a car to open the "drive this vehicle" prompt |
| `R` | Reset position / car |
| `Mouse` | Look around |
| `Wheel` | Zoom (third-person views) |
| `H` | Show / hide the HUD |
| `Esc` | Cancel start selection / exit Free Roam |

## Known issues

- On elevated roads the car can align correctly and then sink into the deck. The
  surface search only looks about 2 m above the car (so footbridges overhead are
  not mistaken for the ground), which means a deck further above can be missed.
  This is a known limitation of the current approach.
- Vehicle sounds are synthesized by the mod, not the game's own engine audio, so
  they are simpler than the sound of simulated traffic.

## Settings

The mod's options are available in the game's **Content Manager → Mods** settings
for *Free Roam*:

- **Return the camera to where Free Roam was exited** (default on) — when enabled the
  game camera stays at the spot where you left Free Roam. Disable it to jump back to
  where you entered Free Roam instead.
- **Engine volume** (default 0.7) — volume of the driven vehicle's engine sound.

## Build

Requires the .NET SDK and Cities: Skylines.

```powershell
dotnet build -v q --nologo
```

By default the project builds against the standard Steam install location
(`C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines`) and copies
`FreeRoam.dll` to `Files\Mods\Free Roam\` in that folder. For a different game
folder, pass `-p:GameDir=...` or set the `CITIES_SKYLINES_DIR` environment
variable:

```powershell
$env:CITIES_SKYLINES_DIR = "D:\SteamLibrary\steamapps\common\Cities_Skylines"
dotnet build -v q --nologo

# or directly:
dotnet build -v q --nologo -p:GameDir="D:\SteamLibrary\steamapps\common\Cities_Skylines"
```

The game also needs `CitiesHarmony` installed. `CitiesHarmony.API.dll` is bundled
in `lib/` and copied next to `FreeRoam.dll` on build.

## Packaging and releases

`scripts/package.ps1` builds the mod and produces `dist/FreeRoam-<version>.zip`
containing `Free Roam/FreeRoam.dll`, `CitiesHarmony.API.dll` and an install note.
It needs `CITIES_SKYLINES_DIR` (or `-p:GameDir`) because the mod compiles against
the game's assemblies.

`.github/workflows/release.yml` runs on every `v*` tag and attaches the zip to a
GitHub Release. Because the game assemblies cannot be redistributed, the job runs
on a **self-hosted Windows runner** that has Cities: Skylines installed; set the repository
variable `CITIES_SKYLINES_DIR` to that install's path. Without such a runner the
workflow cannot build the mod.

## Versioning

This repository uses [Semantic Versioning](https://semver.org/) (`MAJOR.MINOR.PATCH`)
with Git tags for releases (`vX.Y.Z`). Feature releases bump `MINOR`, fixes bump
`PATCH`, and breaking changes bump `MAJOR`.
