using System;

namespace GhpcDestruction.Logic
{
    /// <summary>How the scroll wheel and Shift act on the free camera.</summary>
    public static class FreeFlight
    {
        /// <summary>One click of the wheel narrows the view, or changes the speed, by this share.</summary>
        const double Step = 0.15;

        /// <summary>Multiplies rather than subtracts: as many clicks back give the same view again, and a fast spin of the wheel never overshoots into nonsense.</summary>
        public static double Zoom(double fovDeg, double clicks, double min, double max) => Ballistics.Clamp(fovDeg * Math.Pow(1 - Step, clicks), min, max);

        public static double Speed(double speedMs, double clicks, double min, double max) => Ballistics.Clamp(speedMs * Math.Pow(1 + Step, clicks), min, max);

        /// <summary>Speed with Shift held. Never above what the game allows, and never slower than without it.</summary>
        public static double Fast(double speedMs, double times, double max) => Math.Max(speedMs, Math.Min(speedMs * times, max));
    }
}
