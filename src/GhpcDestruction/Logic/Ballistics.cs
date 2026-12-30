using System;

namespace GhpcDestruction.Logic
{
    public enum Penetrator { LongRod, FullBore, Jet }
    public enum ArmorKind { Steel, HardSteel, Aluminium, Composite, Soft }

    /// <summary>What a kinetic hit or a shaped-charge jet leaves behind in the plate. Millimetres and metres are named in the arguments.</summary>
    public static class Ballistics
    {
        /// <summary>Hole diameter over penetrator diameter. Long rods open a hole about twice their own width at 1.5 km/s, growing with speed.</summary>
        public static double HoleGrowth(Penetrator type, double speedMs)
        {
            double v = Math.Min(2.2, Math.Max(0, speedMs / 1000));
            return type == Penetrator.LongRod ? 1.15 + 0.34 * v + 0.13 * v * v : type == Penetrator.FullBore ? 1.05 + 0.1 * v : 1;
        }

        /// <summary>Radius in metres of the channel. For a jet the width follows the warhead calibre, not the 'radius' of the round.</summary>
        public static double HoleRadius(Penetrator type, double projectileRadiusM, double calibreMm, double speedMs) =>
            type == Penetrator.Jet ? Clamp(0.1 * calibreMm / 1000, 0.004, 0.025) : projectileRadiusM * HoleGrowth(type, speedMs);

        /// <summary>Width of the weakened zone (in hole radii) and the strength lost in it. Brittle and layered armour suffers far beyond the hole.</summary>
        public static (double Factor, double Loss) Weakening(ArmorKind kind)
        {
            switch (kind)
            {
                case ArmorKind.HardSteel: return (3, 0.25);
                case ArmorKind.Aluminium: return (2.5, 0.2);
                case ArmorKind.Composite: return (5, 0.4);
                case ArmorKind.Soft: return (1.5, 0.1);
                default: return (2, 0.12);
            }
        }

        /// <summary>The wound of one hit. A stopped round digs a crater as deep as the share of the armour it could overcome.</summary>
        public static Wound Hit(V3 entry, V3 direction, Penetrator type, ArmorKind kind, double projectileRadiusM, double calibreMm, double speedMs, double penMm, double losMm, double losPhysicalM)
        {
            bool through = penMm >= losMm;
            double r = HoleRadius(type, projectileRadiusM, calibreMm, speedMs);
            double share = through ? 1 : Clamp(penMm / Math.Max(1, losMm), 0, 1) * 0.9;
            var w = Weakening(kind);
            return new Wound(entry, direction, r, losPhysicalM * share + (through ? 0.01 : 0), r * w.Factor, w.Loss * (through ? 1 : share));
        }

        /// <summary>Armour kind from the material name the game gives the piece.</summary>
        public static ArmorKind KindOf(string material)
        {
            if (string.IsNullOrEmpty(material)) return ArmorKind.Steel;
            string m = material.ToLowerInvariant();
            if (Has(m, "special armor", "array", "composite", "textolite", "kvartz", "corundum")) return ArmorKind.Composite;
            if (Has(m, "alumin")) return ArmorKind.Aluminium;
            if (Has(m, "hhs", "mhs", "high hardness")) return ArmorKind.HardSteel;
            if (Has(m, "rubber", "log", "fuel", "podboi", "flesh", "bone")) return ArmorKind.Soft;
            return ArmorKind.Steel;
        }

        static bool Has(string s, params string[] any) { foreach (var a in any) if (s.Contains(a)) return true; return false; }
        internal static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
