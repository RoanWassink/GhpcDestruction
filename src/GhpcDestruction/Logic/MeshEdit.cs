using System;
using System.Collections.Generic;

namespace GhpcDestruction.Logic
{
    /// <summary>
    /// Local editing of a triangle mesh: refine around a point, push plate in, cut a ragged hole. Positions are in metres in one common
    /// frame. New vertices are always midpoints of an edge, so the caller can fill in UVs, bone weights etc. from the two parents.
    /// </summary>
    public sealed partial class MeshEdit
    {
        public List<V3> P { get; private set; }
        public List<V3> N { get; private set; }
        public IReadOnlyList<List<int>> Tris { get; private set; }
        /// <summary>Parents of the vertices that were added, in order. Vertex index = OriginalCount + position in this list.</summary>
        public readonly List<(int A, int B)> Added = new List<(int, int)>();
        public int OriginalCount { get; private set; }
        /// <summary>Vertices whose position changed.</summary>
        public readonly HashSet<int> Moved = new HashSet<int>();
        public int RemovedTriangles { get; private set; }
        /// <summary>The last hole was left out: there was no room to refine the mesh, so whole plates would have gone instead of a hole.</summary>
        public bool TooCoarse { get; private set; }

        public MeshEdit() { }
        public MeshEdit(List<V3> positions, List<V3> normals, IReadOnlyList<List<int>> tris) => Begin(positions, normals, tris);

        /// <summary>Starts a new edit. One object can serve many, which keeps the garbage collector quiet.</summary>
        public void Begin(List<V3> positions, List<V3> normals, IReadOnlyList<List<int>> tris)
        {
            P = positions; N = normals; Tris = tris; OriginalCount = positions.Count; RemovedTriangles = 0; TooCoarse = false;
            Added.Clear(); Moved.Clear(); Rim.Clear(); BareFrom = int.MaxValue;
        }

        readonly Dictionary<long, int> _mid = new Dictionary<long, int>();
        readonly Dictionary<int, (V3 Old, V3 New)> _touched = new Dictionary<int, (V3, V3)>();
        readonly Dictionary<(long, long), (int, int)> _cutEdges = new Dictionary<(long, long), (int, int)>();

        /// <summary>
        /// Splits every edge longer than <paramref name="edge"/> that passes within <paramref name="radius"/> of the centre. The decision depends
        /// only on the two end positions, so triangles on both sides of a UV seam split the same way and no cracks appear.
        /// </summary>
        public void Refine(V3 centre, double radius, double edge, int passes, int maxNew)
        {
            Pierce(centre, radius, maxNew);
            for (int pass = 0; pass < passes && Added.Count < maxNew; pass++)
            {
                var mid = _mid; mid.Clear();
                bool any = false;
                foreach (var t in Tris)
                {
                    int end = t.Count;
                    for (int i = 0; i < end; i += 3)
                    {
                        int a = t[i], b = t[i + 1], c = t[i + 2];
                        if (a == b || b == c || a == c || Far(centre, radius, a, b, c)) continue;
                        int ab = Split(a, b, centre, radius, edge, mid), bc = Split(b, c, centre, radius, edge, mid), ca = Split(c, a, centre, radius, edge, mid);
                        int n = (ab >= 0 ? 1 : 0) + (bc >= 0 ? 1 : 0) + (ca >= 0 ? 1 : 0);
                        if (n == 0) continue;
                        any = true;
                        if (n == 3) { Set(t, i, a, ab, ca); Add(t, ab, b, bc); Add(t, ca, bc, c); Add(t, ab, bc, ca); }
                        else if (n == 1)
                        {
                            if (ab >= 0) { Set(t, i, a, ab, c); Add(t, ab, b, c); }
                            else if (bc >= 0) { Set(t, i, a, b, bc); Add(t, a, bc, c); }
                            else { Set(t, i, a, b, ca); Add(t, ca, b, c); }
                        }
                        else
                        {
                            // Two edges split: rotate so the unsplit edge is a-b.
                            if (ab >= 0 && bc >= 0) { int x = a, m1 = bc, m2 = ab; a = c; c = b; b = x; bc = m2; ca = m1; }
                            else if (ab >= 0 && ca >= 0) { int x = a, m1 = ab, m2 = ca; a = b; b = c; c = x; ca = m1; bc = m2; }
                            Set(t, i, a, b, bc); Add(t, a, bc, ca); Add(t, ca, bc, c);
                        }
                    }
                }
                if (!any) break;
            }
        }

        int Split(int a, int b, V3 c, double radius, double edge, Dictionary<long, int> mid)
        {
            V3 p = Seen(P[a] - c), q = Seen(P[b] - c), d = q - p;
            if (V3.Dot(d, d) <= edge * edge || Distance2(p, q) > radius * radius) return -1;
            if (_core > 0 && p.X * p.X + p.Y * p.Y < _core * _core && q.X * q.X + q.Y * q.Y < _core * _core) return -1;
            long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            if (mid.TryGetValue(key, out int m)) return m;
            return mid[key] = Middle(a, b);
        }

        int Middle(int a, int b) { P.Add((P[a] + P[b]) * 0.5); N.Add((N[a] + N[b]).Unit); Added.Add((a, b)); return P.Count - 1; }

        /// <summary>Squared distance from the origin to the line piece between two points.</summary>
        static double Distance2(V3 p, V3 q)
        {
            var d = q - p; double l2 = V3.Dot(d, d);
            var near = l2 < 1e-18 ? p : p + d * Ballistics.Clamp(-V3.Dot(p, d) / l2, 0, 1);
            return V3.Dot(near, near);
        }

        // How refining measures: as it is, or in the frame of an impact, where an oval counts as a circle and only a thin layer takes part.
        bool _framed; V3 _fx, _fy, _fz; double _core;
        V3 Seen(V3 rel) => _framed ? new V3(V3.Dot(rel, _fx), V3.Dot(rel, _fy), V3.Dot(rel, _fz)) : rel;

        /// <summary>
        /// A point in the middle of a large triangle has no edge nearby to split. Puts vertices inside such triangles until there is one; their
        /// outer edges stay as they are, so the neighbours need not know.
        /// </summary>
        void Pierce(V3 centre, double radius, int maxNew)
        {
            double r2 = radius * radius;
            for (int pass = 0; pass < 16; pass++)
            {
                bool any = false;
                foreach (var t in Tris)
                {
                    int end = t.Count;
                    for (int i = 0; i < end && Added.Count < maxNew; i += 3)
                    {
                        int a = t[i], b = t[i + 1], c = t[i + 2];
                        if (a == b || b == c || a == c || Far(centre, radius, a, b, c)) continue;
                        V3 p = Seen(P[a] - centre), q = Seen(P[b] - centre), r = Seen(P[c] - centre), n = V3.Cross(q - p, r - p);
                        double area = n.Length; if (area < 1e-12) continue;
                        n *= 1 / area;
                        if (Math.Abs(V3.Dot(p, n)) > radius || V3.Dot(V3.Cross(p, q), n) < 0 || V3.Dot(V3.Cross(q, r), n) < 0 || V3.Dot(V3.Cross(r, p), n) < 0) continue;
                        if (Distance2(p, q) <= r2 || Distance2(q, r) <= r2 || Distance2(r, p) <= r2) continue;
                        // Half way from one corner to the middle of the other side: take the corner that comes closest.
                        double da = (p * 0.5 + (q + r) * 0.25).Length, db = (q * 0.5 + (r + p) * 0.25).Length, dc = (r * 0.5 + (p + q) * 0.25).Length;
                        int m = da <= db && da <= dc ? Middle(a, Middle(b, c)) : db <= dc ? Middle(b, Middle(c, a)) : Middle(c, Middle(a, b));
                        Set(t, i, a, b, m); Add(t, b, c, m); Add(t, c, a, m);
                        any = true;
                    }
                }
                if (!any) return;
            }
        }

        bool Far(V3 c, double radius, int a, int b, int d)
        {
            V3 p = Seen(P[a] - c), q = Seen(P[b] - c), r = Seen(P[d] - c);
            return Math.Min(p.X, Math.Min(q.X, r.X)) > radius || Math.Max(p.X, Math.Max(q.X, r.X)) < -radius
                || Math.Min(p.Y, Math.Min(q.Y, r.Y)) > radius || Math.Max(p.Y, Math.Max(q.Y, r.Y)) < -radius
                || Math.Min(p.Z, Math.Min(q.Z, r.Z)) > radius || Math.Max(p.Z, Math.Max(q.Z, r.Z)) < -radius;
        }

        static void Set(List<int> t, int i, int a, int b, int c) { t[i] = a; t[i + 1] = b; t[i + 2] = c; }
        static void Add(List<int> t, int a, int b, int c) { t.Add(a); t.Add(b); t.Add(c); }

        /// <summary>Pushes the surface in along <paramref name="dir"/>. Only what faces the push and lies within the reach moves, so the far wall stays put.</summary>
        public int Dent(V3 centre, V3 dir, double radius, double depth, uint seed)
        {
            var d = dir.Unit; var u = d.AnyPerpendicular; var v = V3.Cross(d, u);
            double reach = Math.Max(0.12, radius * 0.6);
            int n = 0;
            for (int i = 0; i < P.Count; i++)
            {
                var rel = P[i] - centre;
                double ax = V3.Dot(rel, d);
                if (ax < -reach || ax > reach) continue;
                double x = V3.Dot(rel, u), y = V3.Dot(rel, v), s2 = (x * x + y * y) / (radius * radius);
                if (s2 >= 1 || V3.Dot(N[i], d) > 0.35) continue;
                double k = 1 - s2;
                P[i] += d * (depth * k * k * (1 + 0.18 * Ragged(Math.Atan2(y, x), seed) * Math.Sqrt(s2)));
                Moved.Add(i); n++;
            }
            return n;
        }

        /// <summary>Edges along the hole of the last <see cref="Cut"/>, in the direction of the removed triangles.</summary>
        public readonly List<(int A, int B)> Rim = new List<(int, int)>();

        /// <summary>Position on a grid of 0.05 mm, 21 bits per axis: good for 50 m around the hit.</summary>
        static long Key(V3 p) => ((long)Math.Round(p.X * 20000) & 0x1FFFFF) << 42 | ((long)Math.Round(p.Y * 20000) & 0x1FFFFF) << 21 | ((long)Math.Round(p.Z * 20000) & 0x1FFFFF);

        static readonly double[] FunnelAt = { 0, 0.35, 0.8, 1 }, FunnelWide = { 1, 0.92, 0.6, 0 }, ConeAt = { 0, 1 }, ConeWide = { 1, 0 };
        // The same with the cut face of the plate in front of it, which is bare metal.
        static readonly double[] PlateAt = { 0, 0, 0.35, 0.8, 1 }, PlateWide = { 1, 0.94, 0.86, 0.55, 0 }, PlateConeAt = { 0, 0, 1 }, PlateConeWide = { 1, 0.92, 0 };
        static readonly int[] Strip = { 0, 1, 3, 0, 3, 2, 0, 3, 1, 0, 2, 3 };

        /// <summary>
        /// Wall and bottom behind the hole, grown from its own torn edge: starts exactly on the rim and only goes inward and narrower, so it can
        /// never stick out of the plate. Triangles are double sided. <paramref name="from"/> gets the rim vertex that each new vertex belongs to.
        /// A small hole gets a plain cone. The first <paramref name="wallM"/> metres are the cut face of the plate and go to <paramref name="wall"/>.
        /// </summary>
        public bool Funnel(V3 centre, V3 dir, double depth, bool small, List<V3> verts, List<V3> normals, List<int> from, List<int> tris, double wallM = 0, List<int> wall = null)
        {
            if (Rim.Count < 3) return false;
            var d = dir.Unit;
            double low = 0;
            foreach (var (a, b) in Rim) { low = Math.Max(low, Math.Max(V3.Dot(P[a] - centre, d), V3.Dot(P[b] - centre, d))); }
            if (low + depth <= 0) return false;
            bool cut = wall != null && wallM > 0; double face = cut ? Math.Min(1, wallM / Math.Max(0.01, depth)) : 0;
            double[] at = cut ? small ? PlateConeAt : PlateAt : small ? ConeAt : FunnelAt, wide = cut ? small ? PlateConeWide : PlateWide : small ? ConeWide : FunnelWide;
            foreach (var (a, b) in Rim)
            {
                V3 p = P[a], q = P[b];
                int start = verts.Count;
                for (int k = 0; k < at.Length; k++)
                    for (int e = 0; e < 2; e++)
                    {
                        var x = e == 0 ? p : q;
                        var rel = x - centre; double ax = V3.Dot(rel, d); var side = rel - d * ax;
                        double share = cut && k > 0 ? face + (1 - face) * at[k] : at[k];
                        verts.Add(centre + side * wide[k] + d * (ax + (low + depth - ax) * share));
                        normals.Add(cut && k < 2 ? (-side.Unit * 0.95 - d * 0.3).Unit : (-side.Unit * 0.8 - d * 0.6).Unit); from.Add(e == 0 ? a : b);
                    }
                for (int k = 0; k + 1 < at.Length; k++)
                {
                    int i = start + k * 2;
                    foreach (int j in Strip) (cut && k == 0 ? wall : tris).Add(i + j);
                }
            }
            return true;
        }

        /// <summary>Whether a side of this triangle is longer than the limit, measured along three directions that carry their own scale.</summary>
        bool Large(int a, int b, int c, double limit, V3 x, V3 y, V3 z)
        {
            double Long(V3 e) { double i = V3.Dot(e, x), j = V3.Dot(e, y), k = V3.Dot(e, z); return i * i + j * j + k * k; }
            return Math.Max(Long(P[a] - P[b]), Math.Max(Long(P[b] - P[c]), Long(P[c] - P[a]))) > limit * limit;
        }

        /// <summary>
        /// Removes the triangles in a ragged disc and bends the edge inward. Returns the number of triangles removed. Triangles with
        /// a side longer than <paramref name="largest"/> stay; when there is one at the surface, the mesh is too coarse for this hole and nothing changes.
        /// </summary>
        public int Cut(V3 centre, V3 dir, double radius, double throughM, double curl, uint seed, double largest = double.MaxValue)
        {
            var d = dir.Unit; var u = d.AnyPerpendicular; var v = V3.Cross(d, u);
            double front = Math.Max(0.06, radius * 0.5), back = throughM + Math.Max(0.04, radius * 0.4);
            int removed = 0;
            bool Inside(int a, int b, int c)
            {
                var rel = (P[a] + P[b] + P[c]) * (1.0 / 3) - centre;
                double ax = V3.Dot(rel, d); if (ax <= -front || ax >= back) return false;
                double x = V3.Dot(rel, u), y = V3.Dot(rel, v), r = radius * Edge(Math.Atan2(y, x), seed);
                return x * x + y * y < r * r;
            }
            bool limited = largest < double.MaxValue;
            if (limited)
                foreach (var t in Tris)
                    for (int i = 0; i < t.Count; i += 3)
                    {
                        int a = t[i], b = t[i + 1], c = t[i + 2];
                        if (((P[a] + P[b] + P[c]) * (1.0 / 3) - centre).Length < radius * 1.5 && Inside(a, b, c) && Large(a, b, c, largest, u, v, d)) { TooCoarse = true; Rim.Clear(); return 0; }
                    }
            var cutEdges = _cutEdges; cutEdges.Clear();
            foreach (var t in Tris)
            {
                int w = 0;
                for (int i = 0; i < t.Count; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2];
                    if (Inside(a, b, c) && !(limited && Large(a, b, c, largest, u, v, d)))
                    {
                        removed++;
                        var ka = Key(P[a]); var kb = Key(P[b]); var kc = Key(P[c]);
                        cutEdges[(ka, kb)] = (a, b); cutEdges[(kb, kc)] = (b, c); cutEdges[(kc, ka)] = (c, a);
                        continue;
                    }
                    t[w++] = a; t[w++] = b; t[w++] = c;
                }
                t.RemoveRange(w, t.Count - w);
            }
            RemovedTriangles += removed;
            Rim.Clear();
            // An edge whose other side was removed too lies inside the hole.
            foreach (var e in cutEdges) if (!cutEdges.ContainsKey((e.Key.Item2, e.Key.Item1))) Rim.Add(e.Value);
            // Triangles leave a saw-tooth edge; pull it onto the ragged outline.
            _rimKeys.Clear();
            foreach (var (a, b) in Rim) { _rimKeys.Add(Key(P[a])); _rimKeys.Add(Key(P[b])); }
            for (int i = 0; i < P.Count && Rim.Count > 0; i++)
            {
                if (!_rimKeys.Contains(Key(P[i]))) continue;
                var rel = P[i] - centre; double x = V3.Dot(rel, u), y = V3.Dot(rel, v), s = Math.Sqrt(x * x + y * y);
                if (s < radius * 0.05) continue;
                double wish = radius * Edge(Math.Atan2(y, x), seed) / s, ax = V3.Dot(rel, d);
                // Skin that lies along the hole ends where the hole does, in a straight line instead of on the outline.
                if (wish > 1.4 && Math.Abs(ax + front) < radius * 0.4) { P[i] -= d * (ax + front); Moved.Add(i); continue; }
                if (wish > 1.4 && Math.Abs(ax - back) < radius * 0.4) { P[i] -= d * (ax - back); Moved.Add(i); continue; }
                double f = Ballistics.Clamp(wish, 0.7, 1.4) - 1;
                P[i] += u * (x * f) + v * (y * f); Moved.Add(i);
            }
            if (removed > 0 && curl > 0)
                for (int i = 0; i < P.Count; i++)
                {
                    var rel = P[i] - centre;
                    double ax = V3.Dot(rel, d);
                    if (ax < -front || ax > back) continue;
                    double x = V3.Dot(rel, u), y = V3.Dot(rel, v), th = Math.Atan2(y, x), r = radius * Edge(th, seed), s = Math.Sqrt(x * x + y * y);
                    double k = 1 - Math.Max(0, s - r * 0.9) / (radius * 0.55);
                    if (k <= 0) continue;
                    P[i] += d * (curl * Math.Min(1, k * k) * (1 + 0.45 * Ragged(th * 2 + 1, seed ^ 0x9E37)));
                    Moved.Add(i);
                }
            return removed;
        }

        /// <summary>Radius of the ragged edge in this direction, as a factor of the hole radius (0.72 .. 1.28).</summary>
        public static double Edge(double angle, uint seed) => 1 + 0.28 * Ragged(angle, seed);

        /// <summary>Smooth periodic noise in -1..1.</summary>
        static double Ragged(double a, uint seed)
        {
            double p1 = (seed & 0xFF) / 40.0, p2 = ((seed >> 8) & 0xFF) / 40.0, p3 = ((seed >> 16) & 0xFF) / 40.0, p4 = (seed >> 24) / 40.0;
            return (Math.Sin(2 * a + p1) + 0.9 * Math.Sin(3 * a + p2) + 0.8 * Math.Sin(5 * a + p3) + 0.6 * Math.Sin(9 * a + p4)) / 3.3;
        }

        /// <summary>
        /// Turns the stored normals along with the surface: each normal gets the rotation of its surrounding faces, so hard edges stay hard.
        /// Call with the positions from before the change; vertices added later must be present in that list too.
        /// </summary>
        public void UpdateNormals(List<V3> before)
        {
            if (Moved.Count == 0) return;
            var touched = _touched; touched.Clear();
            foreach (var t in Tris)
                for (int i = 0; i < t.Count; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2];
                    if (!Moved.Contains(a) && !Moved.Contains(b) && !Moved.Contains(c)) continue;
                    var o = V3.Cross(before[b] - before[a], before[c] - before[a]);
                    var n = V3.Cross(P[b] - P[a], P[c] - P[a]);
                    Acc(touched, a, o, n); Acc(touched, b, o, n); Acc(touched, c, o, n);
                }
            foreach (var kv in touched)
            {
                if (kv.Value.Old.Length < 1e-12 || kv.Value.New.Length < 1e-12) continue;
                V3 o = kv.Value.Old.Unit, n = kv.Value.New.Unit, axis = V3.Cross(o, n);
                double s = axis.Length, c = V3.Dot(o, n);
                if (s < 1e-6) continue;
                var k = axis * (1 / s); var x = N[kv.Key];
                N[kv.Key] = (x * c + V3.Cross(k, x) * s + k * (V3.Dot(k, x) * (1 - c))).Unit;
            }
        }

        static void Acc(Dictionary<int, (V3 Old, V3 New)> d, int i, V3 o, V3 n) { d.TryGetValue(i, out var v); d[i] = (v.Old + o, v.New + n); }
    }
}
