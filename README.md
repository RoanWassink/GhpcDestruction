# GHPC Destruction

A MelonLoader mod for Gunner HEAT PC. Hits leave lasting damage: holes stay open, plates bend and tear, gear and wheels are blown off, gun barrels bend or break, fragments cut into light vehicles, and ramming breaks things.

What changed: [CHANGELOG.md](CHANGELOG.md). Made for game version 0.1.0-alpha+20261222; a later game update can break parts of it.

## Install
1. Install MelonLoader 0.7.x for Gunner HEAT PC (tested with 0.7.3).
2. Download the zip of the latest release and unzip it into the folder that holds `GHPC.exe`. `GhpcDestruction.dll` must end up in the `Mods` folder.

To remove it, delete `Mods\GhpcDestruction.dll`.

## Settings
`UserData\MelonPreferences.cfg`, section `[GhpcDestruction]`. The file is filled in after the first start.

| Setting | Default | What it does |
|---|---|---|
| ArmorWear | true | Hits leave lasting holes and weak spots |
| BlastBreach | true | Explosions can break through thin armor |
| HeavyFragments | true | Large shells throw fragments that cut light armor, tracks and sights |
| Ramming | true | Collisions do damage |
| VisibleDamage | true | Dents and holes are visible |
| BreachPower, FragmentAmount, RammingPower | 1 | 0 to 3, strength of each effect |
| DentDepth | 1 | 0 to 3, looks only |
| MeshDetailPerPart | 30000 | 1000 to 60000, lower is faster |
| FreeCameraControls | true | In the free camera of the game (F3): scroll to zoom, Shift to fly fast, Shift and scroll to change the speed |
| FreeCameraBoost | 8 | 1 to 50, how many times faster Shift flies |
| LooseGear | true | Explosions and rounds tear nets and damage bags, cans, crates and antennas, or blow them off vehicles. Includes the dust and shreds |
| WheelDamage | true | Explosions and rounds flatten tires, damage road wheels, or take wheels off, and a broken track loses some links. Needs VisibleDamage |
| DebrisPieces | 80 | 0 to 300, torn off pieces that stay on the ground |
| DebugLog | false | Writes every hit to the log |

## Build
Needs the .NET SDK 8 or later and the game with MelonLoader installed. No files of the game are included.

```
dotnet build src/GhpcDestruction -c Release -p:GhpcDir="X:\...\Gunner HEAT PC\Bin"
dotnet run --project tests/Logic.Tests -c Release
```

`tools\Install.ps1` copies the build to the game. `tools\Run-GameTest.ps1` plays test scenarios in the real game, in a separate mod folder and with a backup of your save. Both take `-GhpcDir`.
