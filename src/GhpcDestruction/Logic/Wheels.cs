using System;

namespace GhpcDestruction.Logic
{
    /// <summary>How far gone a wheel is, from good to bad. A road wheel goes from scarred to off, a tyre can also be flat or torn.</summary>
    public enum WheelHarm { None, Scarred, Flat, Torn, Off }

    /// <summary>What an explosion or a round does to one wheel.</summary>
    public readonly struct WheelHit
    {
        public readonly WheelHarm Harm;
        /// <summary>Push against what the hub can take: 1 is just enough to break it off.</summary>
        public readonly double Strength;
        /// <summary>Speed at which it comes off, m/s.</summary>
        public readonly double Speed;
        public WheelHit(WheelHarm harm, double strength, double speed) { Harm = harm; Strength = strength; Speed = speed; }
    }

    /// <summary>
    /// Road wheels of tanks and tyres of trucks and armoured cars against explosions and rounds. Uses the same push and splinters as the loose
    /// gear. A tyre is big and light and goes flat from splinters far away; a road wheel is small and heavy and only gives way close by.
    /// </summary>
    public static class Wheels
    {
        /// <summary>Radius of the metal: a tank has a band of rubber around the wheel, a truck a tyre.</summary>
        public static double RimM(double radiusM, bool tyre) => tyre ? radiusM * (radiusM > 0.45 ? 0.475 : 0.56) : Math.Max(radiusM * 0.8, radiusM - 0.05);

        public static double MassKg(double radiusM, double widthM, bool tyre)
        {
            double volume = Math.PI * radiusM * radiusM * widthM;
            return tyre ? Ballistics.Clamp(volume * 360, 15, 220) : Ballistics.Clamp(volume * 1100, 40, 320);
        }

        /// <summary>Surface that faces the explosion. <paramref name="cosAxle"/> is 1 seen from the side and 0 seen from ahead.</summary>
        public static double AreaM2(double radiusM, double widthM, double cosAxle)
        {
            double c = Ballistics.Clamp(Math.Abs(cosAxle), 0, 1);
            return Math.PI * radiusM * radiusM * c + 2 * radiusM * widthM * Math.Sqrt(1 - c * c);
        }

        /// <summary>
        /// Speed from the blast alone at which a hub or a swing arm breaks, m/s. Set against the shells of the game: its 155 mm counts as 20 kg of
        /// TNT, three times the real one.
        /// </summary>
        static double Hold(bool tyre) => tyre ? 5.5 : 4.6;

        /// <summary>Beyond this distance nothing happens to a wheel.</summary>
        public static double ReachM(double tntKg, bool tyre) => tyre ? Gear.ReachM(tntKg) : Ballistics.Clamp(0.4 + 1.2 * Math.Pow(Math.Max(0, tntKg), 2.0 / 3), 0.4, 9);

        /// <param name="distanceM">From the explosion to the nearest point of the wheel.</param>
        /// <param name="covered">How far the hull is in between, 0..1. The blast still comes underneath, splinters do not.</param>
        /// <param name="luck">Uniform in 0..1: how strong this hub is.</param>
        /// <param name="splinter">Uniform in 0..1: whether a splinter finds the tyre.</param>
        public static WheelHit Blast(double radiusM, double widthM, bool tyre, double tntKg, double distanceM, double cosAxle, double covered, bool shapedCharge, double luck, double splinter, double power = 1)
        {
            if (tntKg <= 0 || power <= 0 || radiusM <= 0 || distanceM > ReachM(tntKg, tyre)) return default;
            double area = AreaM2(radiusM, widthM, cosAxle);
            // Within about a metre of a heavy shell the ground throws the blast back up; past that it weakens faster than for loose gear.
            double near = Math.Pow(Math.Min(1, 0.55 * Math.Pow(tntKg, 1.0 / 3) / Math.Max(0.05, distanceM)), 0.6);
            if (distanceM < 0.35) near *= 0.35 / Math.Max(0.2, distanceM); // right against the metal
            double mass = MassKg(radiusM, widthM, tyre), speed = 2 * near * Gear.Impulse(tntKg, distanceM) * area * (1 - 0.6 * Ballistics.Clamp(covered, 0, 1)) / mass * power;
            // The arm of a light vehicle holds a light wheel, but it is not that much weaker.
            double strength = speed * (tyre ? 1 : Math.Sqrt(mass / 150)) / (Hold(tyre) * (0.7 + 0.6 * luck));
            if (strength >= 1) return new WheelHit(WheelHarm.Off, strength, Ballistics.Clamp(1.5 + 0.75 * speed, 2, 12));
            if (!tyre) return strength > 0.35 ? new WheelHit(WheelHarm.Scarred, strength, 0) : default;
            if (strength > 0.38) return new WheelHit(WheelHarm.Torn, strength, Ballistics.Clamp(2 + speed, 2, 9));
            // Most splinters stay in the rubber; the bigger ones let the air out.
            double hits = (1 - Ballistics.Clamp(covered, 0, 1)) * Gear.SplintersPerM2(tntKg, distanceM, shapedCharge) * area * power;
            return strength > 0.28 || splinter < 1 - Math.Exp(-0.22 * hits) ? new WheelHit(WheelHarm.Flat, strength, 0) : default;
        }

        /// <summary>A round straight through a wheel. Rifle bullets often do not get the air out of a tyre at once; a shell the size of a fist breaks the wheel.</summary>
        public static WheelHit Round(bool tyre, double radiusM, bool jet, double luck)
        {
            if (radiusM >= 0.035 && !jet) return luck < 0.5 ? new WheelHit(WheelHarm.Off, 1.2, 4) : new WheelHit(tyre ? WheelHarm.Torn : WheelHarm.Scarred, 0.9, 3);
            if (!tyre) return default;
            return luck < Ballistics.Clamp(0.2 + (radiusM - 0.0038) * 150, 0, 1) ? new WheelHit(WheelHarm.Flat, 0.3, 0) : default;
        }

        /// <summary>
        /// Length of track that is gone after it broke, in metres. A round takes out a few links, a heavy shell about a metre. The effective charge is
        /// in kg TNT, 0 for a round.
        /// </summary>
        public static double TrackGapM(double tntKg, double luck) => Ballistics.Clamp((0.34 + 0.13 * Math.Sqrt(Math.Max(0, tntKg))) * (0.8 + 0.4 * luck), 0.3, 1.5);

        /// <summary>Speed of the piece that comes off, m/s.</summary>
        public static double TrackSpeed(double tntKg, double luck) => Ballistics.Clamp((1.3 + 0.7 * Math.Sqrt(Math.Max(0, tntKg))) * (0.8 + 0.5 * luck), 1, 6);

        /// <summary>A track of a tank weighs over 100 kg per metre, that of an APC about half.</summary>
        public static double TrackKg(double lengthM, double widthM) => Math.Max(5, 185 * lengthM * widthM);

        /// <summary>Distance from the axle to the ground, for a tyre in this state.</summary>
        public static double StandsM(double radiusM, WheelHarm harm)
        {
            double rim = RimM(radiusM, true);
            switch (harm)
            {
                case WheelHarm.Flat: return rim + (radiusM - rim) * 0.42;
                case WheelHarm.Torn: return rim + (radiusM - rim) * 0.16;
                case WheelHarm.Off: return rim * 0.72;
                default: return radiusM;
            }
        }

        /// <summary>
        /// Where a point of the tyre goes when the air is out: what was below the ground line is pressed up towards the rim and bulges to the sides.
        /// Measured from the hub: along the axle, straight down, and forward.
        /// </summary>
        public static bool Sag(ref double axial, ref double down, ref double ahead, double radiusM, double standsM)
        {
            double rim = RimM(radiusM, true), r = Math.Sqrt(down * down + ahead * ahead);
            if (r <= rim || down <= 0) return false;
            double most = standsM * r / down; if (most >= radiusM) return false;
            double squeeze = 1 - (most - rim) / (radiusM - rim), t = Math.Min(1, (r - rim) / (radiusM - rim)), to = rim + (r - rim) * (1 - squeeze);
            axial *= 1 + 0.75 * squeeze * Math.Sin(Math.PI * t); down *= to / r; ahead *= to / r;
            return true;
        }

        /// <summary>
        /// Share of the rubber band that is gone at this angle, 0..1: a few bites with steep ragged ends. More of them the harder the wheel was hit.
        /// </summary>
        public static double Bite(double angle, uint seed, double strength)
        {
            double most = 0; int bites = strength > 0.75 ? 3 : strength > 0.5 ? 2 : 1;
            for (int i = 0; i < bites; i++)
            {
                double at = Random(seed, i * 3) * 2 * Math.PI, half = 0.16 + (0.12 + 0.3 * Math.Min(1.2, strength)) * Random(seed, i * 3 + 1), off = Math.Abs(Turn(angle - at));
                double edge = half + 0.05 * Math.Sin(angle * 37 + i * 5) + 0.03 * Math.Sin(angle * 83 + i); if (off > edge) continue;
                double depth = 0.75 + 0.25 * Random(seed, i * 3 + 2);
                most = Math.Max(most, depth * Math.Min(1, 0.35 + (edge - off) / 0.05) * (0.85 + 0.15 * Math.Sin(angle * 61 + i * 2)));
            }
            return Ballistics.Clamp(most, 0, 1);
        }

        /// <summary>Half the angle over which a tyre is ripped away.</summary>
        public static double TearAngle(double strength, double luck) => Ballistics.Clamp(0.35 + 1.1 * strength * (0.6 + 0.7 * luck), 0.5, 2.4);

        /// <summary>Whether the tyre is gone at this spot: a sector with ragged ends.</summary>
        public static bool InTear(double angle, double middle, double half, double r, double axial, uint seed)
        {
            double s = seed % 628 * 0.01;
            return Math.Abs(Turn(angle - middle)) < half + 0.13 * Math.Sin(r * 41 + s) + 0.10 * Math.Sin(axial * 33 + 2 * s) + 0.05 * Math.Sin(axial * 90 - r * 70 + s);
        }

        /// <summary>An angle as the shortest turn, -pi..pi.</summary>
        public static double Turn(double a) { a %= 2 * Math.PI; return a > Math.PI ? a - 2 * Math.PI : a < -Math.PI ? a + 2 * Math.PI : a; }

        /// <summary>Whether a wheeled vehicle still gets anywhere. Eight wheels can miss a few; a truck without a front wheel or a jeep on three stays where it is.</summary>
        public static bool CanDrive(int axles, int lost, int lostInFront) => axles >= 4 ? lost <= 2 && lostInFront <= 1 : axles == 3 ? lost <= 1 && lostInFront == 0 : lost == 0;

        /// <summary>Distance from a point to a wheel, seen as a flat cylinder around its axle.</summary>
        public static double Distance(V3 point, V3 hub, V3 axle, double radiusM, double widthM)
        {
            var rel = point - hub; double x = V3.Dot(rel, axle), r = (rel - axle * x).Length;
            double dx = Math.Max(0, Math.Abs(x) - widthM / 2), dr = Math.Max(0, r - radiusM);
            return Math.Sqrt(dx * dx + dr * dr);
        }

        static double Random(uint seed, int i) { uint h = seed + (uint)i * 2654435761u; h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16; return h / 4294967296.0; }
    }
}
