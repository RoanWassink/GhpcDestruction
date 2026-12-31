# GHPC Destruction

A MelonLoader mod for Gunner, HEAT, PC! that adds persistent armor wear and visible damage to vehicles.

Hits deform the vehicle mesh and weaken armor over time, so follow-up shots can go through existing holes and craters. HE blasts dent thick plates and tear open thin armor, shrapnel chews through light vehicles, stowage and camo nets get shredded or blown off, gun barrels bend or snap, wheels and tracks break apart, and ramming does real damage.

See [CHANGELOG.md](CHANGELOG.md) for the full list of changes. Built for game version `0.1.0-alpha+20261222` (later updates to the game may break parts of the mod).

## Install

1. Install MelonLoader 0.7.x for GHPC (tested with 0.7.3).
2. Download the zip from the latest release and extract it into your GHPC `Bin` folder (where `GHPC.exe` is). `GhpcDestruction.dll` should end up inside `Mods\`.

To uninstall, delete `Mods\GhpcDestruction.dll`.

## Settings

Settings are generated on first launch in `UserData\MelonPreferences.cfg` under `[GhpcDestruction]`.

| Setting | Default | Description |
|---|---|---|
| `ArmorWear` | `true` | Armor tracks previous hits; penetrations leave actual holes and repeated hits weaken the area |
| `BlastBreach` | `true` | HE blasts can tear open thin armor |
| `HeavyFragments` | `true` | Large shells throw heavy fragments that punch through light armor and damage tracks and optics |
| `Ramming` | `true` | Collisions cause vehicle damage |
| `VisibleDamage` | `true` | Deforms meshes to show dents, craters, and holes |
| `BreachPower`, `FragmentAmount`, `RammingPower` | `1` | 0 to 3, strength multiplier for each effect |
| `DentDepth` | `1` | 0 to 3, visual dent depth only |
| `MeshDetailPerPart` | `30000` | 1000 to 60000, vertex cap per part (lower helps performance) |
| `FreeCameraControls` | `true` | Extra F3 free-cam controls: scroll to zoom, hold Shift to move faster, Shift + scroll to adjust speed |
| `FreeCameraBoost` | `8` | 1 to 50, speed multiplier when holding Shift in free cam |
| `LooseGear` | `true` | Tears camo nets and damages or blows off external gear (bags, cans, crates, antennas) with dust and debris |
| `WheelDamage` | `true` | Flattens tires, damages or blows off road wheels, and knocks links out of broken tracks (needs `VisibleDamage`) |
| `DebrisPieces` | `80` | 0 to 300, max torn-off pieces kept on the ground |
| `DebugLog` | `false` | Logs every hit to the MelonLoader log |

## Build

Requires the .NET 8 SDK (or newer) and a GHPC install with MelonLoader. No game files are included in this repo.

```powershell
dotnet build src/GhpcDestruction -c Release -p:GhpcDir="X:\...\Gunner HEAT PC\Bin"
dotnet run --project tests/Logic.Tests -c Release
```

`tools\Install.ps1` copies the built mod into the game folder. `tools\Run-GameTest.ps1` runs test scenarios in the actual game using a separate mod folder and a backup of your save. Both accept `-GhpcDir`.
