using System.Collections.Generic;
using GHPC;
using GhpcDestruction.Logic;
using UnityEngine;

namespace GhpcDestruction.Runtime
{
    /// <summary>
    /// Remembers the wounds of every armour piece that was hit in this mission. Wounds are stored in the pose of the piece (rotation and
    /// position, no scale), so they move along with hull and turret.
    /// </summary>
    static class ArmorState
    {
        sealed class Plate { public PlateWounds W = new PlateWounds(); }
        static readonly Dictionary<int, Plate> _plates = new Dictionary<int, Plate>();

        /// <summary>Radius of the projectile that is being evaluated right now, set by the round patch.</summary>
        public static float ProjectileRadius = 0.003f;
        /// <summary>Set while the mod itself asks for the original thickness.</summary>
        public static bool Bypass;

        public static bool Any => _plates.Count > 0;
        public static void Clear() { _plates.Clear(); _types.Clear(); Bypass = false; }

        public static V3 ToPlate(Transform t, Vector3 world) => V(Quaternion.Inverse(t.rotation) * (world - t.position));
        public static V3 DirToPlate(Transform t, Vector3 dir) => V(Quaternion.Inverse(t.rotation) * dir);
        public static V3 V(Vector3 v) => new V3(v.x, v.y, v.z);
        public static Vector3 U(V3 v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z);

        public static bool Has(IArmor a) => _plates.Count > 0 && a is Component c && _plates.ContainsKey(c.GetInstanceID());
        public static int WoundCount(IArmor a) => a is Component c && _plates.TryGetValue(c.GetInstanceID(), out var p) ? p.W.Count : 0;

        /// <summary>Share of the armour that is left for a shot at this point.</summary>
        public static float Remaining(IArmor armor, Vector3 point, Vector3 direction, float losMetres)
        {
            if (!(armor is Component c) || !_plates.TryGetValue(c.GetInstanceID(), out var p)) return 1f;
            return (float)p.W.Remaining(ToPlate(c.transform, point), DirToPlate(c.transform, direction), ProjectileRadius, losMetres);
        }

        /// <summary>Adds a wound given in world space.</summary>
        public static void Add(IArmor armor, Vector3 point, Vector3 direction, System.Func<V3, V3, Wound> make)
        {
            if (!(armor is Component c)) return;
            int id = c.GetInstanceID();
            if (!_plates.TryGetValue(id, out var p)) _plates[id] = p = new Plate();
            p.W.Add(make(ToPlate(c.transform, point), DirToPlate(c.transform, direction)));
        }

        /// <summary>Asking Unity for a name copies it every time, and this runs for every fragment that hits something.</summary>
        static readonly Dictionary<int, (bool Plate, ArmorKind Kind)> _types = new Dictionary<int, (bool, ArmorKind)>();

        static (bool Plate, ArmorKind Kind) TypeOf(IArmor a)
        {
            var t = a.ArmorType;
            if (!t) return (true, Ballistics.KindOf(null));
            int id = t.GetInstanceID();
            if (_types.TryGetValue(id, out var x)) return x;
            string n = t.name;
            return _types[id] = (!n.StartsWith("human", System.StringComparison.Ordinal), Ballistics.KindOf(n));
        }

        public static ArmorKind KindOf(IArmor a) => TypeOf(a).Kind;

        /// <summary>Flesh, seats and other interior pieces share the armour system but are no plates.</summary>
        public static bool IsPlate(IArmor a) => a is Component && TypeOf(a).Plate;

        /// <summary>Thickness in metres of real material along the path, as the game models the piece, without wounds.</summary>
        public static float PhysicalLos(IArmor a, Vector3 point, Vector3 normal, Vector3 path)
        {
            bool old = Bypass; Bypass = true;
            try { return Mathf.Max(0.0005f, a.GetLosThickness(ResistanceType.KE, point, normal, path, true, true) / 1000f); }
            finally { Bypass = old; }
        }

        /// <summary>Thickness in mm RHA straight through the plate, with wounds.</summary>
        public static float NormalMm(IArmor a, Vector3 point, Vector3 normal) => a.GetNormalThickness(ResistanceType.KE, point, normal, true);
    }
}
