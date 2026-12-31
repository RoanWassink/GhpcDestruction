GHPC DESTRUCTION 0.5.2
by Nero

Hits leave lasting, visible damage on vehicles in Gunner HEAT PC.

INSTALL
1. Install MelonLoader 0.7.x for Gunner HEAT PC (tested with 0.7.3).
2. Unzip this file into the folder that holds GHPC.exe (Steam: Gunner HEAT PC\Bin).
   GhpcDestruction.dll must end up in the Mods folder.
3. Start the game.
To remove it: delete Mods\GhpcDestruction.dll.

Made for game version 0.1.0-alpha+20261222. A later game update can break parts of the mod.

WHAT IT DOES
- Armor remembers every hit. A second shot in the same place can get through.
- Real holes and craters in the metal, no two the same, instead of a fixed mark.
- Artillery, missiles and other high explosive tear open thin armor and dent thick armor.
- Large shells throw heavy fragments that go through light vehicles and damage tracks and sights.
- Bags, jerry cans, crates, nets and antennas get holes, tear, or are blown off.
- Wheels can be blown off by shells that land close. Tires go flat or get ripped apart.
- A broken track looks broken: it has a gap, and the missing links lie on the ground.
- Gun barrels can be bent, holed or broken.
- Ramming does damage. The lighter vehicle suffers most.
- Fixes a crash of the game when heavy shells knock down trees.

LOOKING AT THE DAMAGE
The game has a free camera. Press P to pause and F3 for the camera (from the outside view, not from a sight).
  W A S D, Space, Left Ctrl   move
  Mouse wheel                 zoom (X resets)
  Hold Shift                  fly fast
  Shift + mouse wheel         change the speed
  F11                         screenshot
Without pause, Shift + left mouse button fires your own gun. That is how the game works.

SETTINGS
UserData\MelonPreferences.cfg, section [GhpcDestruction]. It is filled in after the first start.
  ArmorWear, BlastBreach, HeavyFragments, Ramming,
  VisibleDamage, LooseGear, WheelDamage                                       true or false
  BreachPower, FragmentAmount, RammingPower, DentDepth                        0 to 3, normal is 1
  FreeCameraControls    true or false, false gives the controls of the game back
  FreeCameraBoost       1 to 50, normal is 8
  DebrisPieces          0 to 300, normal is 80
  MeshDetailPerPart     1000 to 60000, normal is 30000, lower is faster

GOOD TO KNOW
- The mod changes how much a vehicle can take, so missions can play out differently.
- It costs some performance, most of all under heavy artillery. Too slow? Lower FragmentAmount and MeshDetailPerPart.
- Only tested on one fast PC. Not checked yet: how damage looks in thermal sights and in the after action report.
- Bug? Set DebugLog = true, repeat it, and send MelonLoader\Latest.log along with your report.

This is an unofficial fan mod. It is not made or supported by the developers of the game.
