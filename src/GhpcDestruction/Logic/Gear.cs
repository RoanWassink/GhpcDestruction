using System;

namespace GhpcDestruction.Logic
{
    /// <summary>What hangs on the outside of a vehicle without being part of it.</summary>
    public enum GearKind { None, Net, Soft, Can, Crate, Tool, Antenna }

    /// <summary>What an explosion does to one item.</summary>
    public readonly struct GearHit
    {
        /// <summary>Speed at which it comes off, m/s; 0 when it stays on.</summary>
        public readonly double Speed;
        /// <summary>Nothing recognisable is left.</summary>
        public readonly bool Gone;
        /// <summary>Splinter holes.</summary>
        public readonly int Holes;
        public GearHit(double speed, bool gone, int holes) { Speed = speed; Gone = gone; Holes = holes; }
        public bool Any => Gone || Speed > 0 || Holes > 0;
    }

    /// <summary>
    /// Bags, cans, crates, tools, aerials and nets against blast and splinters. Pressure and push follow the usual formulas for a charge in the
    /// open (Sadovsky), so they grow with the explosive and fall off with the distance. An item comes off when the push gives it more speed
    /// than its straps can take.
    /// </summary>
    public static class Gear
    {
        static readonly string[] _noGear = { "soldier", "marking", "number", "emblem", "roundel", "rondel", "interior", "glass", "void", "hatch", "missile", "launcher", "mount", "cradle", "track", "wheels", "numeric", "crew", "headlamp", "lamp", "blackout", "reticle", "sight", "license", "tactical", "head", "jacket", "webbing", "helmet", "canteen", "scabbard", "gasmask", "harness", "smoke", "stair", "handle", "chassis", "cabin", "armor", "armour", "belt" };
        static readonly (string Part, GearKind Kind)[] _names =
        {
            ("aerial", GearKind.Antenna), ("antenna", GearKind.Antenna), ("sem_25", GearKind.Antenna), ("_vrc", GearKind.Antenna), ("lp_r12", GearKind.Antenna),
            ("20l_", GearKind.Can), ("canister", GearKind.Can), ("wp_can", GearKind.Can), ("jerry", GearKind.Can), ("bucket", GearKind.Can), ("thermos", GearKind.Can), ("fuel", GearKind.Can), ("toob", GearKind.Can),
            ("mre", GearKind.Crate), ("crate", GearKind.Crate), ("ammo", GearKind.Crate),
            ("alice", GearKind.Soft), ("duf", GearKind.Soft), ("softroll", GearKind.Soft), ("hardroll", GearKind.Soft), ("lp_mat", GearKind.Soft), ("tarp", GearKind.Soft), ("canvas", GearKind.Soft), ("luggage", GearKind.Soft), ("sidepack", GearKind.Soft), ("camo_", GearKind.Soft), ("camonet", GearKind.Soft),
            ("chock", GearKind.Tool), ("tools", GearKind.Tool), ("equipment", GearKind.Tool), ("sparewheel", GearKind.Tool), ("spare_wheel", GearKind.Tool), ("hose", GearKind.Tool), ("rope", GearKind.Tool), ("saw0", GearKind.Tool), ("log", GearKind.Tool),
        };
        // Pictures that the game uses for luggage only. They also occur as a part of a hull or turret.
        static readonly (string Part, GearKind Kind)[] _materials =
        {
            ("20l_canister", GearKind.Can), ("mres", GearKind.Crate), ("ammocrates", GearKind.Crate), ("ruluggage", GearKind.Soft), ("natocommon", GearKind.Tool), ("sovcommon", GearKind.Tool), ("de_common", GearKind.Tool), ("nato_camonet", GearKind.Soft)
        };

        // All loose gear of the Soviet vehicles shares one picture. These parts of it are canvas; the rest is wood and iron.
        static readonly double[] _canvas =
        {
            0, 0.625, 0.647, 0.81, 0.132, 0.345, 0.30, 0.59, 0.493, 0.586, 0.43, 0.53, 0.518, 0.635, 0.053, 0.165, 0.645, 0.752, 0.307, 0.414, 0.70, 0.98, 0.356, 0.64, 0.85, 0.967, 0.277, 0.365, 0.61, 0.705, 0.94, 1
        };

        public static bool HasCanvas(string material) => (material ?? "").IndexOf("sovcommon", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Whether this spot of the shared Soviet picture shows canvas.</summary>
        public static bool IsCanvas(double u, double v)
        {
            u -= Math.Floor(u); v -= Math.Floor(v);
            for (int i = 0; i < _canvas.Length; i += 4) if (u >= _canvas[i] && u <= _canvas[i + 1] && v >= _canvas[i + 2] && v <= _canvas[i + 3]) return true;
            return false;
        }

        /// <summary>The kind of a whole object, from its own name and the name of its first picture.</summary>
        public static GearKind KindOf(string name, string material, string shader)
        {
            if ((shader ?? "").IndexOf("CamoNet", StringComparison.OrdinalIgnoreCase) >= 0) return GearKind.Net;
            // The fuel tank inside the T-72 is no jerry can.
            if ((material ?? "").IndexOf("interior", StringComparison.OrdinalIgnoreCase) >= 0) return GearKind.None;
            string n = (name ?? "").ToLowerInvariant();
            foreach (var (part, kind) in _names) if (n.Contains(part) && !(kind == GearKind.Crate && (n.Contains("box") || n.Contains("rack")))) return kind;
            foreach (var x in _noGear) if (n.Contains(x)) return GearKind.None;
            return OfMaterial(material);
        }

        /// <summary>The kind of one part of a hull or turret: tow cables, chocks and tools often belong to the same mesh.</summary>
        public static GearKind OfMaterial(string material)
        {
            string m = (material ?? "").ToLowerInvariant();
            foreach (var (part, kind) in _materials) if (m.Contains(part)) return kind;
            return GearKind.None;
        }

        /// <summary>Estimated from the box around it: most of these are not solid.</summary>
        public static double MassKg(GearKind kind, double x, double y, double z)
        {
            double volume = Math.Max(1e-5, x * y * z);
            switch (kind)
            {
                case GearKind.Can: return Ballistics.Clamp(volume * 420, 1, 60);
                case GearKind.Crate: return Ballistics.Clamp(volume * 280, 3, 60);
                case GearKind.Soft: return Ballistics.Clamp(volume * 110, 3, 45);
                case GearKind.Antenna: return 2;
                default: return Ballistics.Clamp(volume * 900, 2, 90);
            }
        }

        /// <summary>Whether a straight piece of a flight goes through a box, and where: metres from its start.</summary>
        public static bool Crosses(V3 from, V3 dir, double length, V3 min, V3 max, out double enter, out double leave)
        {
            enter = 0; leave = length;
            return Between(from.X, dir.X, min.X, max.X, ref enter, ref leave) && Between(from.Y, dir.Y, min.Y, max.Y, ref enter, ref leave) && Between(from.Z, dir.Z, min.Z, max.Z, ref enter, ref leave);
        }

        static bool Between(double from, double dir, double min, double max, ref double enter, ref double leave)
        {
            if (Math.Abs(dir) < 1e-9) return from >= min && from <= max;
            double a = (min - from) / dir, b = (max - from) / dir; if (a > b) { double c = a; a = b; b = c; }
            if (a > enter) enter = a; if (b < leave) leave = b;
            return enter <= leave;
        }

        /// <summary>Width in metres of the puff of dust a round beats out of it. Canvas holds a lot of dust, a net or a can hardly any.</summary>
        public static double DustM(GearKind kind, double radiusM)
        {
            double r = Ballistics.Clamp(radiusM / 0.012, 0.4, 3), full = kind == GearKind.Soft ? 1.5 : kind == GearKind.Crate ? 1.2 : kind == GearKind.Net || kind == GearKind.Tool ? 0.8 : kind == GearKind.Can ? 0.7 : 0;
            return full * Math.Pow(r, 0.4);
        }

        /// <summary>Shreds that fly off where a round comes out.</summary>
        public static int Shreds(GearKind kind, double radiusM)
        {
            int full = kind == GearKind.Net ? 16 : kind == GearKind.Soft ? 14 : kind == GearKind.Crate ? 12 : kind == GearKind.Can ? 5 : 0;
            return (int)Math.Round(full * Math.Sqrt(Ballistics.Clamp(radiusM / 0.012, 0.4, 3)));
        }

        /// <summary>Peak pressure of the blast wave in bar.</summary>
        public static double PeakBar(double tntKg, double distanceM)
        {
            double w = Math.Pow(Math.Max(0, tntKg), 1.0 / 3), z = w / Math.Max(0.25, distanceM);
            return 0.84 * z + 2.7 * z * z + 7 * z * z * z;
        }

        /// <summary>Push of the blast wave in Pa s.</summary>
        public static double Impulse(double tntKg, double distanceM) => 200 * Math.Pow(Math.Max(0, tntKg), 2.0 / 3) / Math.Max(0.35, distanceM);

        /// <summary>Small splinters per square metre; the heavy ones are thrown one by one elsewhere.</summary>
        public static double SplintersPerM2(double tntKg, double distanceM, bool shapedCharge)
        {
            double d = Math.Max(0.5, distanceM);
            return (shapedCharge ? 350 : 1500) * Math.Pow(Math.Max(0, tntKg), 2.0 / 3) / (4 * Math.PI * d * d);
        }

        /// <summary>Nothing beyond this distance is worth a look.</summary>
        public static double ReachM(double tntKg) => Ballistics.Clamp(11 * Math.Pow(Math.Max(0, tntKg), 1.0 / 3), 1.5, 32);

        /// <summary>How far the ball of fire of an explosion on the ground rises while it still pushes.</summary>
        public static double BallM(double tntKg) => 0.45 * Math.Pow(Math.Max(0, tntKg), 1.0 / 3);

        /// <summary>A net is torn to shreds where the pressure is higher than this.</summary>
        public const double NetBar = 4;
        const double GoneBar = 60;

        /// <summary>Whether a round that goes straight through takes the item along. It pushes a can or a crate, but slips through canvas.</summary>
        public static bool KnockedOff(GearKind kind, double speed) => speed > (kind == GearKind.Soft ? 4.5 : 2);

        // Speed that the straps can take, and the holes that still look like holes.
        static double Straps(GearKind k) => k == GearKind.Soft ? 3.2 : k == GearKind.Crate ? 2.8 : k == GearKind.Can ? 3.2 : 5.5;
        static int MostHoles(GearKind k) => k == GearKind.Net ? 26 : k == GearKind.Soft ? 6 : k == GearKind.Antenna ? 0 : k == GearKind.Tool ? 2 : 5;

        /// <param name="area">Surface that faces the explosion, m2.</param>
        /// <param name="covered">How far the vehicle itself is in between, 0..1. Fully covered there are no splinters, and only what bends around it of the blast.</param>
        /// <param name="luck">Uniform in 0..1: one strap is stronger than the other.</param>
        public static GearHit Blast(GearKind kind, double tntKg, double distanceM, double area, double massKg, double covered, bool shapedCharge, double luck)
        {
            if (kind == GearKind.None || tntKg <= 0 || distanceM > ReachM(tntKg)) return default;
            double cover = 1 - 0.7 * covered, bar = PeakBar(tntKg, distanceM) * cover;
            double hits = (1 - covered) * SplintersPerM2(tntKg, distanceM, shapedCharge) * area;
            int holes = (int)Math.Min(MostHoles(kind), hits + luck);
            if (kind == GearKind.Net) return new GearHit(0, false, holes);
            if (bar > GoneBar && kind != GearKind.Tool) return new GearHit(0, true, 0);
            // A bag gives way, a whip bends with the wind.
            double speed = (kind == GearKind.Soft ? 1.0 : 2.0) * Impulse(tntKg, distanceM) * cover * area / Math.Max(1, massKg);
            bool off = kind == GearKind.Antenna ? bar * (0.6 + 0.8 * luck) > 2.4 || hits > 4 + 30 * luck : speed > Straps(kind) * (0.7 + 0.6 * luck);
            return new GearHit(off ? Ballistics.Clamp(speed, 1.5, 16) : 0, false, holes);
        }
    }

    /// <summary>A gun tube as a line in space, and what bends or breaks it.</summary>
    public readonly struct Tube
    {
        /// <summary>Where the tube comes out of the turret, and the direction towards the muzzle.</summary>
        public readonly V3 Root, Dir; public readonly double Length, CalibreMm;
        public Tube(V3 root, V3 dir, double length, double calibreMm) { Root = root; Dir = dir.Unit; Length = length; CalibreMm = calibreMm; }
        /// <summary>Everything within this distance of the line belongs to the tube: sleeve, fume extractor, muzzle brake.</summary>
        public double ReachM => Ballistics.Clamp(CalibreMm * 0.0021, 0.09, 0.26);
        /// <summary>Outer radius near the muzzle.</summary>
        public double RadiusM => CalibreMm * 0.0008;
        /// <summary>Steel of the tube in mm. A round shape resists better than a flat plate, hence more than its real wall.</summary>
        public double WallMm => 6 + CalibreMm * 0.2;
        public double At(V3 p) => V3.Dot(p - Root, Dir);
        public double Off(V3 p) { var rel = p - Root; return (rel - Dir * V3.Dot(rel, Dir)).Length; }
        public V3 Point(double s) => Root + Dir * s;
        public double Distance(V3 p, out double at) { at = Ballistics.Clamp(At(p), 0, Length); return Math.Max(0, (p - Point(at)).Length - RadiusM); }

        /// <summary>Share of its strength the tube loses to an explosion; more than 1.5 breaks it off.</summary>
        public double BlastShare(double tntKg, double distanceM)
        {
            double over = Logic.Blast.OnPlate(tntKg, distanceM, 1, WallMm).Overmatch;
            return over < 0.3 ? 0 : (over - 0.2) * 1.25;
        }
    }

    /// <summary>A smooth kink in a tube. What lies past it turns along as one piece.</summary>
    public readonly struct Kink
    {
        readonly Tube _t; readonly V3 _push, _side; readonly double _from, _width, _angle, _x, _y;
        /// <param name="at">Middle of the kink, metres from the root.</param>
        public Kink(Tube tube, double at, V3 push, double angle, double width)
        {
            _t = tube; var p = push - tube.Dir * V3.Dot(push, tube.Dir); _push = p.Length < 1e-6 ? tube.Dir.AnyPerpendicular : p.Unit; _side = V3.Cross(tube.Dir, _push);
            _from = Math.Max(0, at - width / 2); _width = width; _angle = angle; _x = _y = 0;
            Line(width, out _x, out _y, out _);
        }

        /// <summary>The bent axis after <paramref name="s"/> metres of kink.</summary>
        void Line(double s, out double x, out double y, out double a)
        {
            const int steps = 12; x = y = 0; double d = s / steps;
            for (int i = 0; i < steps; i++) { double b = Turn((i + 0.5) * d); x += Math.Cos(b) * d; y += Math.Sin(b) * d; }
            a = Turn(s);
        }
        double Turn(double s) { double q = Ballistics.Clamp(s / _width, 0, 1); return _angle * q * q * (3 - 2 * q); }

        public bool Moves(V3 p) => _t.At(p) > _from;

        public void Apply(ref V3 p, ref V3 n)
        {
            var rel = p - _t.Root; double s = V3.Dot(rel, _t.Dir) - _from;
            if (s <= 0) return;
            double up = V3.Dot(rel, _push), side = V3.Dot(rel, _side), x, y, a;
            if (s < _width) Line(s, out x, out y, out a); else { a = _angle; x = _x + Math.Cos(a) * (s - _width); y = _y + Math.Sin(a) * (s - _width); }
            double c = Math.Cos(a), z = Math.Sin(a);
            p = _t.Root + _t.Dir * (_from + x - up * z) + _push * (y + up * c) + _side * side;
            double nd = V3.Dot(n, _t.Dir), nu = V3.Dot(n, _push), ns = V3.Dot(n, _side);
            n = _t.Dir * (nd * c - nu * z) + _push * (nd * z + nu * c) + _side * ns;
        }
    }

    public sealed partial class MeshEdit
    {
        /// <summary>
        /// Breaks a tube: removes what lies past a ragged line around it and leaves that line in <see cref="Rim"/>. The tube runs through the
        /// origin of the edit along <paramref name="dir"/>. Things further than <paramref name="reach"/> from it stay.
        /// </summary>
        public int Sever(V3 dir, double reach, double jag, uint seed)
        {
            var d = dir.Unit; int removed = 0; _cutEdges.Clear();
            foreach (var t in Tris)
            {
                int w = 0;
                for (int i = 0; i < t.Count; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2];
                    if (Past((P[a] + P[b] + P[c]) * (1.0 / 3), d, reach, jag, seed))
                    {
                        removed++;
                        var ka = Key(P[a]); var kb = Key(P[b]); var kc = Key(P[c]);
                        _cutEdges[(ka, kb)] = (a, b); _cutEdges[(kb, kc)] = (b, c); _cutEdges[(kc, ka)] = (c, a);
                        continue;
                    }
                    t[w++] = a; t[w++] = b; t[w++] = c;
                }
                t.RemoveRange(w, t.Count - w);
            }
            RemovedTriangles += removed; Rim.Clear();
            // Only edges near the break: where the edited part of the mesh simply ends, the tube goes on.
            foreach (var e in _cutEdges)
                if (!_cutEdges.ContainsKey((e.Key.Item2, e.Key.Item1)) && V3.Dot((P[e.Value.Item1] + P[e.Value.Item2]) * 0.5, d) < jag * 2.5 + 0.03) Rim.Add(e.Value);
            return removed;
        }

        /// <summary>Whether a point lies past the ragged break at the origin.</summary>
        public static bool Past(V3 p, V3 d, double reach, double jag, uint seed)
        {
            double s = V3.Dot(p, d); if (s < -jag) return false;
            var u = d.AnyPerpendicular; var v = V3.Cross(d, u); double x = V3.Dot(p, u), y = V3.Dot(p, v);
            return x * x + y * y < reach * reach && s > jag * Ragged(Math.Atan2(y, x), seed);
        }
    }
}
