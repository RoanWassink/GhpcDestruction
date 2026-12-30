using System;
using System.Collections.Generic;

namespace GhpcDestruction.Logic
{
    /// <summary>
    /// The form of one hit by a dart, shell body or jet, drawn anew for every hit. Sizes are in hole radii unless they end in M.
    /// The plate is described flat: along the way the round travelled, and across it.
    /// </summary>
    public struct Impact
    {
        /// <summary>Into the plate, and the direction in the plate in which the form is drawn out.</summary>
        public V3 In, Along;
        public double RadiusM, Stretch, Rough, Lip, LipWidth, Skew, Bare, DepthM;
        public bool Petals; public uint Seed;

        /// <summary>
        /// A hole. On the way in, thick plate is pushed up into a crown around it and thin sheet folds in; on the way out the metal tears open in
        /// petals. A slanting hit leaves an oval with the highest lip on the far side.
        /// </summary>
        public static Impact Hole(V3 outward, V3 shot, double radiusM, bool exit, double plateM, bool jet, uint seed)
        {
            var h = Base(outward, shot, seed, out double cos, out double slant);
            h.RadiusM = radiusM * (0.88 + 0.28 * Random(seed, 1)) * (exit ? plateM < 0.06 ? 1.24 : 1.12 : 1);
            double yaw = Random(seed, 2);
            h.Stretch = Math.Min(2.4, 1 / Math.Max(0.3, cos)) * (1 + (jet ? 0.12 : 0.35) * yaw * yaw);
            h.Skew = 0.3 + 0.7 * slant;
            double a = Random(seed, 3), b = Random(seed, 4), c = Random(seed, 5);
            if (exit) { h.Petals = true; h.Rough = 0.3 + 0.25 * a; h.Lip = 0.6 + 0.7 * b; h.LipWidth = 1.9 + 0.7 * c; h.Bare = 0.45 + 0.6 * b; }
            else if (plateM < 0.008) { h.Rough = 0.2 + 0.25 * a; h.Lip = -0.25 - 0.35 * b; h.LipWidth = 1.6 + 0.5 * c; h.Bare = 0.12 + 0.25 * c; }
            else if (jet) { h.Rough = 0.12 + 0.12 * a; h.Lip = 0.2 + 0.25 * b; h.LipWidth = 1.5 + 0.5 * c; h.Bare = 0.3 + 0.35 * c; }
            else { h.Rough = 0.15 + 0.2 * a; h.Lip = 0.25 + 0.4 * b; h.LipWidth = 1.6 + 0.7 * c; h.Bare = 0.3 + 0.6 * Random(seed, 6); }
            return h;
        }

        /// <summary>A hit that only dug into the surface.</summary>
        public static Impact Crater(V3 outward, V3 shot, double radiusM, double depthM, uint seed)
        {
            var h = Hole(outward, shot, radiusM * 1.25, false, 1, false, seed);
            h.DepthM = depthM; h.Bare = 0.2 + 0.35 * Random(seed, 6); h.Stretch = Math.Min(2.8, h.Stretch * 1.15); h.Skew *= 1.6;
            return h;
        }

        /// <summary>A round that glanced off: a long scoop that gets deeper towards its end, where the metal is ploughed up.</summary>
        public static Impact Groove(V3 outward, V3 shot, double radiusM, uint seed)
        {
            var h = Base(outward, shot, seed, out _, out _);
            h.RadiusM = radiusM * (1.1 + 0.5 * Random(seed, 1)); h.Stretch = 3 + 3 * Random(seed, 2); h.DepthM = h.RadiusM * (0.45 + 0.45 * Random(seed, 3));
            h.Rough = 0.15 + 0.2 * Random(seed, 4); h.Lip = 0.2 + 0.25 * Random(seed, 5); h.LipWidth = 1.5; h.Skew = 1.2; h.Bare = 0.05 + 0.2 * Random(seed, 6);
            return h;
        }

        /// <summary>
        /// Depth of a scoop at <paramref name="q"/> times the outline: deepest past the middle when the round came in at a slant, with furrows
        /// along its path. Follows from the position alone and is smooth, so both sides of a seam get the same.
        /// </summary>
        public double ScoopM(double q, double x, double y)
        {
            if (q >= 1) return 0;
            double a = x / (RadiusM * Stretch), b = y / RadiusM, phase = Seed % 628 * 0.01;
            double furrow = Math.Sin(b * 9 + phase + 1.5 * Math.Sin(a * 2.2 + phase)) * (0.05 + 0.06 * Math.Min(1, Skew)) + Math.Sin(a * 7 - phase) * Math.Sin(b * 5 + phase) * 0.07;
            return DepthM * Math.Pow(1 - q * q, 0.8) * (1 + Ballistics.Clamp(0.55 * Skew, 0, 0.85) * a + furrow);
        }

        static Impact Base(V3 outward, V3 shot, uint seed, out double cos, out double slant)
        {
            var o = outward.Unit; var s = shot.Unit; cos = Math.Abs(V3.Dot(s, o));
            var flat = s - o * V3.Dot(s, o); slant = flat.Length;
            if (slant < 0.17) { var u = o.AnyPerpendicular; double t = Random(seed, 7) * Math.PI; flat = u * Math.Cos(t) + V3.Cross(o, u) * Math.Sin(t); }
            return new Impact { In = -o, Along = flat.Unit, Seed = seed, Stretch = 1 };
        }

        /// <summary>How far from the centre anything changes, across the form; along it this times <see cref="Stretch"/>.</summary>
        public double ReachM => RadiusM * Math.Max(LipWidth, 1 + Bare * 1.2) * 1.1;

        /// <summary>Irregular outline: large bays with smaller nicks on them.</summary>
        public double Edge(double angle) => Ballistics.Clamp(1 + Rough * (0.9 * Noise(Seed, angle, 3 + (int)(Seed % 3)) + 0.55 * Noise(Seed ^ 0x9E3779B9, angle, 8) + 0.3 * Noise(Seed ^ 0x85EBCA6B, angle, 17)), 0.62, 1.5);

        /// <summary>Height of the lip in metres, outward positive, at <paramref name="q"/> times the outline.</summary>
        public double LipM(double q, double angle)
        {
            if (q >= LipWidth) return 0;
            double t = Ballistics.Clamp((q - 1) / (LipWidth - 1), 0, 1), n = Noise(Seed ^ 0x51F7D231, angle, 5 + (int)(Seed >> 8) % 4);
            double part = Petals ? 0.3 + 1.1 * Math.Max(0, n + 0.25) : 0.6 + 0.7 * n;
            return RadiusM * Lip * Math.Pow(1 - t, 2.2) * part * (1 + Skew * Math.Max(0, Math.Cos(angle)));
        }

        /// <summary>Distance, in outlines, up to which the paint is gone.</summary>
        public double BareTo(double angle) => 1 + Bare * (0.55 + 0.65 * Noise(Seed ^ 0xC2B2AE35, angle, 9));

        /// <summary>0..1, the same for the same hit.</summary>
        public static double Random(uint seed, uint n) => Hash(seed + n * 0x9E3779B9) / 4294967296.0;

        static uint Hash(uint x) { x ^= x >> 16; x *= 0x7FEB352D; x ^= x >> 15; x *= 0x846CA68B; return x ^ (x >> 16); }

        /// <summary>Smooth noise around a circle in -1..1, with this many random points on it.</summary>
        public static double Noise(uint seed, double angle, int points)
        {
            double a = angle / (2 * Math.PI); a = (a - Math.Floor(a)) * points;
            int i = (int)a % points; double f = a - Math.Floor(a); f = f * f * (3 - 2 * f);
            return (Random(seed, (uint)i + 11) * (1 - f) + Random(seed, (uint)((i + 1) % points) + 11) * f) * 2 - 1;
        }
    }

    public sealed partial class MeshEdit
    {
        /// <summary>Triangles without paint. Part of <see cref="Tris"/> when the caller wants to show them in another material.</summary>
        public List<int> BareMetal;
        /// <summary>After <see cref="Strike"/>: where the triangles that lost their paint now start in that list, and the directions of the hit in the plate.</summary>
        public int BareFrom; public V3 AlongPath, AcrossPath;
        readonly HashSet<long> _rimKeys = new HashSet<long>();

        /// <summary>
        /// Gives the plate the form of a hit: a hole (<paramref name="throughM"/> above 0) or a scoop, its lip, and bare metal around it. Everything
        /// follows from the position of a vertex alone, so seams in the mesh stay closed. Returns the number of triangles removed. When
        /// <paramref name="maxNew"/> leaves the plate too coarse for the form, nothing changes and <see cref="TooCoarse"/> is set.
        /// </summary>
        public int Strike(V3 centre, in Impact h, double throughM, double edgeM, int maxNew)
        {
            var d = h.In.Unit; var u = h.Along; var v = V3.Cross(d, u);
            double reach = h.ReachM, r = h.RadiusM, wide = h.Stretch;
            // Rounds of this kind only touch the skin itself, not what bulges a hand's width in front of or behind it.
            double band = Math.Max(0.025, r * 0.8);
            // Fine along the outline, coarser where the lip runs out, and nothing in the middle, which is cut away.
            _framed = true; _fx = u * (1 / wide); _fy = v; _core = throughM > 0 ? r * 0.5 : 0;
            double inner = r * (1 + h.Rough * 0.6) * 1.12;
            _fz = d * (reach / (band + throughM)); Refine(centre, reach, edgeM * 1.8, 16, maxNew);
            _fz = d * (inner / (band + throughM)); Refine(centre, inner, edgeM * (1.1 - 0.1 * Math.Min(wide, 3)), 10, maxNew);
            _framed = false; _core = 0;
            int removed = 0; Rim.Clear();
            V3 lx = u * (1 / wide), lz = d * (reach / (band + throughM)); double limit = edgeM * 4.5, sure = 0.9 * reach;
            foreach (var t in Tris)
                for (int i = 0; i < t.Count; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2]; var m = (P[a] + P[b] + P[c]) * (1.0 / 3) - centre;
                    double x = V3.Dot(m, lx), y = V3.Dot(m, v), z = V3.Dot(m, lz);
                    if (a != b && x * x + y * y + z * z < sure * sure && Large(a, b, c, limit, lx, v, lz)) { TooCoarse = true; return 0; }
                }
            if (throughM > 0)
            {
                _cutEdges.Clear();
                foreach (var t in Tris)
                {
                    int w = 0;
                    for (int i = 0; i < t.Count; i += 3)
                    {
                        int a = t[i], b = t[i + 1], c = t[i + 2];
                        if (Place((P[a] + P[b] + P[c]) * (1.0 / 3) - centre, h, d, u, v, out double ax, out _, out _) < 1 && ax > -band && ax < band + throughM && !Large(a, b, c, limit, lx, v, lz))
                        {
                            removed++;
                            long ka = Key(P[a]), kb = Key(P[b]), kc = Key(P[c]);
                            _cutEdges[(ka, kb)] = (a, b); _cutEdges[(kb, kc)] = (b, c); _cutEdges[(kc, ka)] = (c, a);
                            continue;
                        }
                        t[w++] = a; t[w++] = b; t[w++] = c;
                    }
                    t.RemoveRange(w, t.Count - w);
                }
                RemovedTriangles += removed;
                foreach (var e in _cutEdges) if (!_cutEdges.ContainsKey((e.Key.Item2, e.Key.Item1))) Rim.Add(e.Value);
                if (removed == 0) return 0;

                // Triangles leave a saw-tooth edge; pull it onto the outline.
                _rimKeys.Clear();
                foreach (var (a, b) in Rim) { _rimKeys.Add(Key(P[a])); _rimKeys.Add(Key(P[b])); }
                for (int i = 0; i < P.Count; i++)
                {
                    if (!_rimKeys.Contains(Key(P[i]))) continue;
                    double q = Place(P[i] - centre, h, d, u, v, out _, out double x, out double y);
                    if (q < 1e-3) continue;
                    double f = Ballistics.Clamp(1 / q, 0.6, 1.6) - 1;
                    P[i] += u * (x * f) + v * (y * f); Moved.Add(i);
                }
            }
            for (int i = 0; i < P.Count; i++)
            {
                double q = Place(P[i] - centre, h, d, u, v, out double ax, out double x, out double y);
                if (q >= h.LipWidth || ax < -band || ax > band) continue;
                double angle = Math.Atan2(y, x / wide), push = -h.LipM(q, angle) * (q < 1 && throughM <= 0 ? q * q : 1);
                if (throughM <= 0) push += h.ScoopM(q, x, y);
                if (Math.Abs(push) < 1e-6) continue;
                P[i] += d * push; Moved.Add(i);
            }
            AlongPath = u; AcrossPath = v;
            if (BareMetal != null)
            {
                BareFrom = BareMetal.Count;
                // The same for the border of the bare metal, or it follows the triangles.
                double near = edgeM * 0.6 / r;
                for (int i = 0; i < P.Count; i++)
                {
                    double q = Place(P[i] - centre, h, d, u, v, out double ax, out double x, out double y);
                    if (q < 1.03 || q > 3 || ax < -2 * band || ax > 2 * band) continue;
                    double b = h.BareTo(Math.Atan2(y, x / wide));
                    if (b < 1.03 || Math.Abs(q - b) > near) continue;
                    P[i] += u * (x * (b / q - 1)) + v * (y * (b / q - 1)); Moved.Add(i);
                }
                foreach (var t in Tris)
                {
                    if (ReferenceEquals(t, BareMetal)) continue;
                    int w = 0;
                    for (int i = 0; i < t.Count; i += 3)
                    {
                        int a = t[i], b = t[i + 1], c = t[i + 2];
                        double q = Place((P[a] + P[b] + P[c]) * (1.0 / 3) - centre, h, d, u, v, out double ax, out double x, out double y);
                        if (ax > -2 * band && ax < 2 * band && q < h.BareTo(Math.Atan2(y, x / wide)) && !Large(a, b, c, limit, lx, v, lz)) { BareMetal.Add(a); BareMetal.Add(b); BareMetal.Add(c); continue; }
                        t[w++] = a; t[w++] = b; t[w++] = c;
                    }
                    t.RemoveRange(w, t.Count - w);
                }
            }
            return removed;
        }

        /// <summary>Where a point lies in the form: 1 is the outline. Also gives the distance into the plate and the position in it.</summary>
        static double Place(V3 rel, in Impact h, V3 d, V3 u, V3 v, out double ax, out double x, out double y)
        {
            ax = V3.Dot(rel, d); x = V3.Dot(rel, u); y = V3.Dot(rel, v);
            double s = x / h.Stretch;
            return Math.Sqrt(s * s + y * y) / (h.RadiusM * h.Edge(Math.Atan2(y, s)));
        }
    }
}
