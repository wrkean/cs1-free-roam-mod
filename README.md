# Free Roam — Cities: Skylines mod

A standalone Cities: Skylines 1 mod that lets you directly walk and drive around your city.

## Features

- **Direct player control** — steer and move the car/character yourself (not a follow camera).
- **Pick your starting point** — the first `F5` lets you click anywhere on the map to start.
- **Walking** — WASD movement, sprint, jump, mouse-look, third-person and first-person views.
- **Driving** — arcade car physics, steering, handbrake, chase camera, first-person driver view.
- **Choose your car** — pick from the game's drivable vehicles; the car spawns right where your character is.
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
| `C` | Choose car type from the game's vehicles |
| `Tab` | Enter / leave car (car spawns at your position when summoned) |
| `E` | Enter a nearby car |
| `R` | Reset position / car |
| `Mouse` | Look around |
| `Wheel` | Zoom (third-person views) |
| `Esc` | Cancel start selection / exit Free Roam |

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

## Versioning

This repository uses [Semantic Versioning](https://semver.org/) (`MAJOR.MINOR.PATCH`)
with Git tags for releases (`vX.Y.Z`). Feature releases bump `MINOR`, fixes bump
`PATCH`, and breaking changes bump `MAJOR`.
