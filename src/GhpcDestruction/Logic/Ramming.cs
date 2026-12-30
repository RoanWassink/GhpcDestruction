using System;

namespace GhpcDestruction.Logic
{
    /// <summary>Damage from vehicles hitting each other. Works with the energy per kilogram of the vehicle itself, so a BMP that is hit by a tank suffers and the tank hardly notices.</summary>
    public readonly struct Ram
    {
        /// <summary>Energy absorbed in the crash per kg of own mass (J/kg).</summary>
        public readonly double Specific;
        /// <summary>Speed change of the vehicle, m/s.</summary>
        public readonly double DeltaV;
        public readonly double EnergyJ;
        Ram(double s, double dv, double e) { Specific = s; DeltaV = dv; EnergyJ = e; }

        /// <summary>Slower than this is pushing, not ramming.</summary>
        public const double MinSpeed = 2.5;

        public static Ram Of(double closingSpeedMs, double ownMassKg, double otherMassKg)
        {
            if (closingSpeedMs < MinSpeed || ownMassKg <= 0 || otherMassKg <= 0) return default;
            double mu = ownMassKg * otherMassKg / (ownMassKg + otherMassKg);
            double e = 0.5 * mu * closingSpeedMs * closingSpeedMs;
            return new Ram(e / ownMassKg, mu / ownMassKg * closingSpeedMs, e);
        }

        /// <summary>Share of health lost by a part that sits outside (track, sight, lamp, barrel).</summary>
        public double External(double distanceM, double strength = 1) => Share(Specific * strength, 2, 28) * Near(distanceM, 0.5, 1.6);
        /// <summary>Share lost by engine, transmission and other parts behind the plate.</summary>
        public double Internal(double distanceM, double strength = 1) => 0.6 * Share(Specific * strength, 10, 60) * Near(distanceM, 0.5, 1.8);
        /// <summary>Share lost by the crew: thrown against steel at the speed change of the vehicle.</summary>
        public double Crew(double strength = 1) => 0.8 * Share(DeltaV * strength, 6, 18);
        public double DentDepthM(double plateMm) => Specific <= 2 ? 0 : Ballistics.Clamp(0.03 * Math.Sqrt(Specific) * Math.Sqrt(15 / Math.Max(5, plateMm)), 0, 0.22);
        public double DentRadiusM => Ballistics.Clamp(0.25 + 0.05 * Math.Sqrt(Specific), 0.25, 0.7);
        /// <summary>Only thin plate cracks.</summary>
        public double PlateLoss(double plateMm) => plateMm > 25 ? 0 : 0.5 * Share(Specific, 8, 50);

        static double Share(double v, double none, double full) => Ballistics.Clamp((v - none) / (full - none), 0, 1);
        static double Near(double d, double full, double none) => 1 - Ballistics.Clamp((d - full) / (none - full), 0, 1);
    }
}
