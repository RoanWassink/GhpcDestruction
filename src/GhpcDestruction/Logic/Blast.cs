using System;

namespace GhpcDestruction.Logic
{
    public enum BlastEffect { None, Dent, Breach }

    public readonly struct BlastResult
    {
        public readonly BlastEffect Effect;
        /// <summary>Breach: hole radius. Dent: radius of the bent area. Metres.</summary>
        public readonly double Radius;
        /// <summary>How far the plate is pushed in, metres.</summary>
        public readonly double Depth;
        /// <summary>Strength lost around the hit (0..1).</summary>
        public readonly double Loss;
        /// <summary>Blast strength over plate thickness.</summary>
        public readonly double Overmatch;
        public BlastResult(BlastEffect e, double r, double d, double loss, double over) { Effect = e; Radius = r; Depth = d; Loss = loss; Overmatch = over; }
    }

    /// <summary>
    /// High explosive against plate. Everything scales with the cube root of the explosive mass (Hopkinson), anchored at a 100 mm HE shell
    /// (1.46 kg TNT in the game) that breaches 20 mm of steel in contact. A 155 mm shell then breaches about 48 mm: roofs and hull sides, never a glacis.
    /// </summary>
    public static class Blast
    {
        public const double RefTnt = 1.46, RefBreachMm = 20;
        public static double Scale(double tntKg) => Math.Pow(Math.Max(0, tntKg) / RefTnt, 1.0 / 3);
        /// <summary>Steel (mm) that a charge of this size breaches in contact.</summary>
        public static double ContactBreachMm(double tntKg, bool squashHead = false) => RefBreachMm * Scale(tntKg) * (squashHead ? 1.6 : 1);
        /// <summary>Distance over which the effect stays nearly that of contact.</summary>
        public static double CoreM(double tntKg) => 0.28 * Scale(tntKg);
        public static double Falloff(double distanceM, double tntKg) { double x = Math.Max(0, distanceM) / Math.Max(0.02, CoreM(tntKg)); return 1 / (1 + x * x * x); }
        /// <summary>Beyond this distance plates are not even dented; limits the search.</summary>
        public static double ReachM(double tntKg) => CoreM(tntKg) * 3.2;

        /// <summary>A shaped charge spends most of its explosive on the jet; only part of the blast works on the plate.</summary>
        public static double EffectiveTnt(double tntKg, bool shapedCharge) => shapedCharge ? tntKg * 0.6 : tntKg;

        public static BlastResult OnPlate(double tntKg, double distanceM, double cosIncidence, double plateMm, bool squashHead = false, double strength = 1)
        {
            if (tntKg <= 0 || plateMm <= 0) return default;
            double s = Scale(tntKg);
            double cos = Ballistics.Clamp(cosIncidence, 0, 1);
            double can = ContactBreachMm(tntKg, squashHead) * strength * Falloff(distanceM, tntKg) * (0.35 + 0.65 * cos);
            double over = can / plateMm;
            if (over >= 1)
            {
                double r = 0.105 * s * Math.Min(1.8, Math.Pow(over, 0.35));
                return new BlastResult(BlastEffect.Breach, Ballistics.Clamp(r, 0.02, 0.6), Ballistics.Clamp(0.12 * s, 0.03, 0.4), 0.5, over);
            }
            if (over < 0.25) return default;
            // Too thick to break. The plate bends and cracks a little; repeated hits add up.
            double d = 0.09 * s * over * over;
            return new BlastResult(BlastEffect.Dent, Ballistics.Clamp(0.22 * s, 0.04, 0.8), Ballistics.Clamp(d, 0.002, 0.2), 0.35 * over * over, over);
        }

        /// <summary>Fragments and scabs thrown in through a breach.</summary>
        public static int BreachFragments(double tntKg, double overmatch) => (int)Ballistics.Clamp(6 + 5 * Scale(tntKg) * Math.Min(3, overmatch), 4, 36);
        public static double BreachFragmentPenMm(double tntKg) => Ballistics.Clamp(9 * Scale(tntKg), 3, 30);
        /// <summary>Share of the charge that vents into the compartment through the hole.</summary>
        public static double VentedTnt(double tntKg, double holeRadiusM, double distanceM)
        {
            double r = Math.Max(CoreM(tntKg), distanceM);
            return tntKg * Ballistics.Clamp(holeRadiusM * holeRadiusM / (4 * r * r), 0, 0.25);
        }
    }

    /// <summary>
    /// Heavy shell fragments. The game's own fragments stop at 12 mm; a 155 mm shell also throws a few hundred pieces that go through the
    /// side of an APC, cut tracks, and break sights and gun tubes on tanks.
    /// </summary>
    public static class Fragments
    {
        public static double MaxPenMm(double tntKg) => tntKg < 0.3 ? 0 : Ballistics.Clamp(16 * Blast.Scale(tntKg), 8, 45);
        public static double RangeM(double tntKg) => tntKg < 0.3 ? 0 : Ballistics.Clamp(14 * Blast.Scale(tntKg), 8, 45);
        /// <summary>Total heavy fragments of the shell, thrown in all directions.</summary>
        public static double Total(double tntKg) => tntKg < 0.3 ? 0 : 70 * Math.Pow(Blast.Scale(tntKg), 2);
        /// <summary>Expected number that strikes a vehicle of this presented area.</summary>
        public static double OnTarget(double tntKg, double distanceM, double areaM2)
        {
            if (distanceM > RangeM(tntKg)) return 0;
            double r = Math.Max(1.2, distanceM);
            return Total(tntKg) * Math.Min(0.45, areaM2 / (4 * Math.PI * r * r));
        }
        /// <summary>Penetration of one fragment: many light ones, few heavy ones. u is uniform in 0..1.</summary>
        public static double PenMm(double tntKg, double distanceM, double u)
        {
            double fall = Math.Max(0, 1 - distanceM / Math.Max(1, RangeM(tntKg)));
            return MaxPenMm(tntKg) * fall * (0.25 + 0.75 * u * u);
        }
    }
}
