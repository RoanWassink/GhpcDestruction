using MelonLoader;
using UnityEngine;

namespace GhpcDestruction
{
    /// <summary>Player settings, stored by MelonLoader in UserData\MelonPreferences.cfg under [GhpcDestruction].</summary>
    static class Settings
    {
        static MelonPreferences_Entry<bool> _wear, _breach, _frag, _ram, _visual, _gear, _wheels, _cam, _debug;
        static MelonPreferences_Entry<float> _breachPower, _fragAmount, _ramPower, _dent, _camBoost;
        static MelonPreferences_Entry<int> _detail, _debris;

        public static bool ArmorWear => _wear.Value;
        public static bool Breach => _breach.Value;
        public static bool Fragments => _frag.Value;
        public static bool Ramming => _ram.Value;
        public static bool Visuals => _visual.Value;
        public static bool Gear => _gear.Value;
        public static bool Wheels => _wheels.Value;
        /// <summary>Other controls for the free camera of the game.</summary>
        public static bool FreeCamera => _cam.Value;
        public static float FreeCameraBoost => Mathf.Clamp(_camBoost.Value, 1f, 50f);
        public static bool Debug => _debug.Value;
        /// <summary>Pieces that stay on the ground.</summary>
        public static int Debris => Mathf.Clamp(_debris.Value, 0, 300);
        public static float BreachPower => Mathf.Clamp(_breachPower.Value, 0f, 3f);
        public static float FragmentAmount => Mathf.Clamp(_fragAmount.Value, 0f, 3f);
        public static float RamPower => Mathf.Clamp(_ramPower.Value, 0f, 3f);
        public static float DentDepth => Mathf.Clamp(_dent.Value, 0f, 3f);
        /// <summary>Vertices that damage may add to one mesh.</summary>
        public static int MeshDetail => Mathf.Clamp(_detail.Value, 1000, 60000);

        public static void Load()
        {
            var c = MelonPreferences.CreateCategory("GhpcDestruction", "Destruction");
            _wear = c.CreateEntry("ArmorWear", true, "Armor wear", "Hits leave lasting holes and weak spots in the armor.");
            _breach = c.CreateEntry("BlastBreach", true, "Blast breaching", "Shells, missiles and bombs can break through thin armor.");
            _frag = c.CreateEntry("HeavyFragments", true, "Heavy fragments", "Large shells throw fragments that cut through light armor, tracks and sights.");
            _ram = c.CreateEntry("Ramming", true, "Ramming damage", "Collisions damage tracks, outside parts, drivetrain and crew.");
            _visual = c.CreateEntry("VisibleDamage", true, "Visible damage", "Show dents and torn holes on vehicles.");
            _gear = c.CreateEntry("LooseGear", true, "Loose gear", "Explosions and rounds tear nets and damage bags, cans, crates and antennas, or blow them off vehicles. Includes the dust and shreds.");
            _wheels = c.CreateEntry("WheelDamage", true, "Wheel damage", "Explosions and rounds flatten tires, damage road wheels, or take wheels off, and a broken track loses some links. Needs VisibleDamage.");
            _breachPower = c.CreateEntry("BreachPower", 1f, "Breach power", "0 to 3. 1 is realistic.");
            _fragAmount = c.CreateEntry("FragmentAmount", 1f, "Fragment amount", "0 to 3. Lower this if artillery costs too much performance.");
            _ramPower = c.CreateEntry("RammingPower", 1f, "Ramming power", "0 to 3. 1 is realistic.");
            _dent = c.CreateEntry("DentDepth", 1f, "Dent depth", "0 to 3. Only changes the looks.");
            _detail = c.CreateEntry("MeshDetailPerPart", 30000, "Mesh detail", "1000 to 60000. Extra vertices that damage may add to one vehicle part.");
            _debris = c.CreateEntry("DebrisPieces", 80, "Debris", "0 to 300. Torn off pieces that stay on the ground. The oldest one goes first.");
            _cam = c.CreateEntry("FreeCameraControls", true, "Free camera controls", "In the free camera of the game (F3): scroll to zoom, hold Shift to fly fast, hold Shift and scroll to change the speed. Switch off to get the controls of the game back.");
            _camBoost = c.CreateEntry("FreeCameraBoost", 8f, "Free camera boost", "1 to 50. How many times faster the free camera flies while you hold Shift.");
            _debug = c.CreateEntry("DebugLog", false, "Debug log", "Write every hit to the MelonLoader log.");
            c.SaveToFile(false);
        }
    }
}
