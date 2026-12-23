# Free Roam — Cities: Skylines mod

A standalone Cities: Skylines 1 mod that lets you directly walk and drive around your city.

## Features

- **Direct player control** — steer and move the car/character yourself (not a follow camera).
- **Walking** — WASD movement, sprint, jump, mouse-look third-person camera.
- **Driving** — arcade car physics, steering, handbrake, chase camera and wheel zoom.
- **Game assets** — uses real `VehicleInfo` and `CitizenInfo` prefabs from the game.
- **Safe restore** — restores the game camera, UI and cursor when leaving Free Roam.

## Controls

| Key | Action |
| --- | --- |
| `F5` | Enter / exit Free Roam |
| `WASD` | Walk (walking) / accelerate, brake & steer (driving) |
| `Shift` | Sprint while walking |
| `Space` | Jump (walking) / handbrake (driving) |
| `Tab` | Enter / leave car |
| `E` | Enter a nearby car |
| `R` | Reset position / car |
| `Mouse` | Look around |
| `Wheel` | Zoom |
| `Esc` | Exit Free Roam |

## Build

Requires the .NET SDK and a Cities: Skylines installation.

```sh
dotnet build -v q --nologo
```

By default the mod is built against the game at
`/home/wrkean/Games/Cities-Skylines/Cities_Skylines` and copied to
`Files/Mods/Free Roam/`. Override the game directory with:

```sh
dotnet build -v q --nologo -p:GameDir="/path/to/Cities_Skylines"
```

The game also needs `CitiesHarmony` installed; `CitiesHarmony.API.dll` is copied
next to `FreeRoam.dll` in the mod folder.

## Versioning

This repository uses [Semantic Versioning](https://semver.org/) (`MAJOR.MINOR.PATCH`)
with Git tags for releases (`vX.Y.Z`). Feature releases bump `MINOR`, fixes bump
`PATCH`, and breaking changes bump `MAJOR`.
