using System;
using System.Collections.Generic;
using GhpcDestruction.Logic;
using UnityEngine;

namespace GhpcDestruction.Runtime
{
    /// <summary>Something that came off a vehicle: its triangles, in metres around its own middle, ready for the graphics card.</summary>
    sealed class Piece
    {
        public DamagedMesh Source; public int Count; public byte[][] Streams;
        /// <summary>Per material of the source; the last two are bare metal and soot.</summary>
        public List<int>[] Parts;
        public Vector3 Centre, Size, Velocity; public Quaternion Frame; public float MassKg, Spin;
        /// <summary>It rolls: round, with the axle along its first direction.</summary>
        public bool Wheel;
        /// <summary>The vehicle, and where it was when the piece was worked out. It may have driven on since.</summary>
        public Transform Unit; public Vector3 UnitAt; public Quaternion UnitTurned;
    }

    /// <summary>What an explosion can reach: a point for every item or part of a net, and how far the vehicle is in between (0 to 1).</summary>
    sealed class Cover
    {
        public readonly List<(Vector3 At, float Behind)> Points = new List<(Vector3, float)>();
        public float Behind(Vector3 p) { float best = float.MaxValue, r = 0; foreach (var (at, b) in Points) { float d = (at - p).sqrMagnitude; if (d < best) { best = d; r = b; } } return r; }
    }

    sealed partial class DamagedMesh
    {
        /// <summary>One loose item in the mesh. Several often share a mesh: crates on a rack, tools on a fender.</summary>
        sealed class Item { public Vector3 Min, Max; public bool Off, Canvas; public int Holes; public readonly TightBox Tight = new TightBox(); public Vector3 Centre => (Min + Max) * 0.5f; public Vector3 Size => Max - Min; }
        List<Item> _items; int[] _item; uint _parts, _canvas;

        /// <summary>A rolled tarp often sits in one mesh with the tools and the log.</summary>
        static GearKind KindOf(Item x, GearKind kind) => kind == GearKind.Tool && x.Canvas ? GearKind.Soft : kind;

        void Follow(int g, int a) { if (_bones != null) _w[g] = _w[a]; if (_item != null) _item[g] = _item[a]; }

        // ---- worker: loose items

        /// <summary>
        /// Finds what hangs together. Vertices in the same place count as one, and a small piece inside the box of a bigger one (a cap, a strap,
        /// a handle) belongs to it. A box says little about a long thing: a cable along the side has all the tools of that side in it. There only
        /// what touches it counts.
        /// </summary>
        void FindItems(uint parts)
        {
            if (_items != null && _parts == parts) return;
            _parts = parts; int n = _v.Count; var up = new int[n]; for (int i = 0; i < n; i++) up[i] = -1;
            int Top(int i) { while (up[i] != i) { up[i] = up[up[i]]; i = up[i]; } return i; }
            void Join(int a, int b) { a = Top(a); b = Top(b); if (a != b) up[b] = a; }
            var same = new Dictionary<(int, int, int), int>();
            for (int s = 0; s < _subs.Length; s++)
            {
                if ((parts >> Math.Min(s, 31) & 1) == 0) continue;
                var t = _tris[s];
                for (int i = 0; i < t.Count; i += 3)
                {
                    if (t[i] == t[i + 1]) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int v = t[i + k]; if (up[v] >= 0) continue;
                        up[v] = v; var p = _world[v]; var key = ((int)Math.Round(p.x * 500), (int)Math.Round(p.y * 500), (int)Math.Round(p.z * 500));
                        if (same.TryGetValue(key, out int o)) Join(o, v); else same[key] = v;
                    }
                    Join(t[i], t[i + 1]); Join(t[i], t[i + 2]);
                }
            }
            var ids = new Dictionary<int, int>(); var found = new List<Item>(); _item = new int[_local.Length];
            for (int i = 0; i < _item.Length; i++) _item[i] = -1;
            for (int i = 0; i < n; i++)
            {
                if (up[i] < 0) continue;
                int top = Top(i);
                if (!ids.TryGetValue(top, out int id)) { ids[top] = id = found.Count; found.Add(new Item { Min = _world[i], Max = _world[i] }); }
                var it = found[id]; it.Min = Vector3.Min(it.Min, _world[i]); it.Max = Vector3.Max(it.Max, _world[i]); _item[i] = id;
            }
            var tris = new List<int>[found.Count]; var skin = new double[found.Count * 2];
            for (int s = 0; s < _subs.Length; s++)
            {
                if ((parts >> Math.Min(s, 31) & 1) == 0) continue;
                var t = _tris[s]; bool canvas = _textured && (_canvas >> Math.Min(s, 31) & 1) != 0;
                for (int i = 0; i < t.Count; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2]; if (a == b) continue;
                    int id = _item[a]; var own = tris[id] ?? (tris[id] = new List<int>()); own.Add(a); own.Add(b); own.Add(c);
                    if (!canvas) continue;
                    double area = Vector3.Cross(_world[b] - _world[a], _world[c] - _world[a]).magnitude;
                    skin[id * 2] += area; if (Gear.IsCanvas((_v.Get(_uv, a, 0) + _v.Get(_uv, b, 0) + _v.Get(_uv, c, 0)) / 3, (_v.Get(_uv, a, 1) + _v.Get(_uv, b, 1) + _v.Get(_uv, c, 1)) / 3)) skin[id * 2 + 1] += area;
                }
            }
            // Biggest first; the rest looks for a home.
            var order = new List<int>(); for (int i = 0; i < found.Count; i++) order.Add(i);
            float Volume(Item x) => (x.Size.x + 0.02f) * (x.Size.y + 0.02f) * (x.Size.z + 0.02f);
            order.Sort((a, b) => Volume(found[b]).CompareTo(Volume(found[a])));
            bool Touch(Item a, Item b) { const float gap = 0.02f; return a.Min.x < b.Max.x + gap && a.Max.x > b.Min.x - gap && a.Min.y < b.Max.y + gap && a.Max.y > b.Min.y - gap && a.Min.z < b.Max.z + gap && a.Max.z > b.Min.z - gap; }
            // Whether a point of the one lies against a face of the other.
            bool Reaches(int i, int j)
            {
                const float gap = 0.05f; Vector3 lo = found[j].Min - Vector3.one * gap, hi = found[j].Max + Vector3.one * gap; var mine = tris[i]; var other = tris[j]; int step = Math.Max(1, mine.Count / 60);
                for (int m = 0; m < mine.Count; m += step)
                {
                    var p = _world[mine[m]]; if (p.x < lo.x || p.x > hi.x || p.y < lo.y || p.y > hi.y || p.z < lo.z || p.z > hi.z) continue;
                    var at = ArmorState.V(p);
                    for (int k = 0; k < other.Count; k += 3) if (V3.ToTriangle(at, ArmorState.V(_world[other[k]]), ArmorState.V(_world[other[k + 1]]), ArmorState.V(_world[other[k + 2]])) < gap) return true;
                }
                return false;
            }
            bool Belongs(int i, int j) { var size = found[j].Size; return Math.Max(size.x, Math.Max(size.y, size.z)) < 1 || Reaches(i, j) || Reaches(j, i); }
            var home = new int[found.Count]; var kept = new List<int>();
            foreach (int i in order)
            {
                home[i] = -1; var c = found[i].Centre; float v = Volume(found[i]);
                foreach (int k in kept)
                {
                    var b = found[k];
                    if (v > Volume(b) * 0.4f || c.x < b.Min.x - 0.04f || c.x > b.Max.x + 0.04f || c.y < b.Min.y - 0.04f || c.y > b.Max.y + 0.04f || c.z < b.Min.z - 0.04f || c.z > b.Max.z + 0.04f || !Belongs(i, k)) continue;
                    home[i] = k; break;
                }
                // A tow cable ends in a sleeve and the sleeve in an eye, each just outside the box of the one before.
                if (home[i] < 0)
                    foreach (int j in order)
                    {
                        if (j == i) break;
                        if (v < Volume(found[home[j]]) * 0.05f && Touch(found[i], found[j]) && Belongs(i, j)) { home[i] = home[j]; break; }
                    }
                if (home[i] < 0) { home[i] = i; kept.Add(i); }
            }
            var number = new int[found.Count]; _items = new List<Item>();
            for (int i = 0; i < found.Count; i++) if (home[i] != i) { skin[home[i] * 2] += skin[i * 2]; skin[home[i] * 2 + 1] += skin[i * 2 + 1]; }
            foreach (int k in kept) { number[k] = _items.Count; _items.Add(found[k]); found[k].Canvas = skin[k * 2 + 1] > skin[k * 2] * 0.5; }
            for (int i = 0; i < n; i++) if (_item[i] >= 0) _item[i] = number[home[_item[i]]];
        }

        /// <summary>Where the items are now; the turret turns and the vehicle drives.</summary>
        void MeasureItems()
        {
            foreach (var x in _items) { x.Min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); x.Max = -x.Min; x.Tight.Clear(); }
            for (int i = 0; i < _v.Count; i++) { int k = _item[i]; if (k < 0) continue; var x = _items[k]; x.Min = Vector3.Min(x.Min, _world[i]); x.Max = Vector3.Max(x.Max, _world[i]); x.Tight.Add(ArmorState.V(_world[i])); }
        }

        static float Side(ref uint seed) { seed = seed * 1664525 + 1013904223; return (seed >> 8) / 16777216f; }

        /// <summary>worker: the middle and the height of every item, or of every half metre of a net. The game then looks which of them the explosion can see.</summary>
        public void Spots(GearKind kind, uint parts, List<(Vector3 At, float High)> spots)
        {
            World();
            if (kind != GearKind.Net)
            {
                FindItems(parts); MeasureItems();
                foreach (var it in _items) if (!it.Off && it.Max.x >= it.Min.x) spots.Add((it.Centre, it.Size.y));
                return;
            }
            var cells = new HashSet<(int, int, int)>();
            for (int i = 0; i < _v.Count && cells.Count < 48; i++) { var p = _world[i]; if (cells.Add(((int)Math.Floor(p.x * 2), (int)Math.Floor(p.y * 2), (int)Math.Floor(p.z * 2)))) spots.Add((p, 0)); }
        }

        /// <summary>worker: an explosion works on the gear in this mesh. <paramref name="parts"/> says which materials of it are gear.</summary>
        public void Blast(Vector3 from, float tnt, bool jet, GearKind all, uint parts, Cover cover, Vector3 middle, Quaternion frame, uint seed, int detail, List<Piece> off, ref string note)
        {
            World();
            if (all == GearKind.Net) { Tatter(from, tnt, jet, cover, seed, detail, ref note); return; }
            FindItems(parts); MeasureItems();
            for (int k = 0; k < _items.Count; k++)
            {
                var it = _items[k]; if (it.Off || it.Max.x < it.Min.x) continue;
                var kind = KindOf(it, all);
                var near = Vector3.Max(it.Min, Vector3.Min(it.Max, from)); float d = (near - from).magnitude; var way = it.Centre - from;
                if (d > Gear.ReachM(tnt)) continue;
                var size = it.Tight.Size; way = way.sqrMagnitude > 1e-6f ? way.normalized : Vector3.up;
                double area = it.Tight.Seen(ArmorState.V(way)), kg = Gear.MassKg(kind, size.X, size.Y, size.Z);
                // A whole row of tools does not fly off as one; long things are bolted on.
                if (kind == GearKind.Tool && Math.Max(size.X, Math.Max(size.Y, size.Z)) > 2.2) kg *= 4;
                var hit = Gear.Blast(kind, tnt, d, area, kg, cover.Behind(it.Centre), jet, Side(ref seed));
                if (!hit.Any) continue;
                for (int i = 0; i < hit.Holes && it.Holes < 8 && Added < detail; i++) if (Pepper(it, from, ref seed)) it.Holes++;
                if (hit.Gone) { TakeOut(k, false, frame); it.Off = true; note += $"{Name}#{k} gone, "; continue; }
                if (hit.Speed <= 0) { note += $"{Name}#{k} {hit.Holes} holes, "; continue; }
                var p = TakeOut(k, true, frame); it.Off = true;
                if (p == null) continue;
                p.MassKg = (float)kg; p.Velocity = (Outward(way, it.Centre - middle) + Vector3.up * (0.25f + 0.3f * Side(ref seed))).normalized * (float)hit.Speed; p.Spin = (float)Math.Min(9, hit.Speed / Math.Max(0.3, size.Length));
                off.Add(p); note += $"{Name}#{k} off {hit.Speed:0.0} m/s {kg:0} kg, ";
            }
        }

        /// <summary>Gear on the side of the explosion is pushed against the vehicle and bounces off it; it does not fly through.</summary>
        static Vector3 Outward(Vector3 way, Vector3 side) { side.y = 0; if (side.sqrMagnitude < 0.01f) return way; side = side.normalized; float into = Vector3.Dot(way, side); return into < 0.2f ? way - side * into + side * 0.6f : way; }

        /// <summary>A splinter hole on the side of an item that faces the explosion.</summary>
        bool Pepper(Item it, Vector3 from, ref uint seed)
        {
            var half = it.Size * 0.42f; var at = it.Centre + new Vector3((Side(ref seed) * 2 - 1) * half.x, (Side(ref seed) * 2 - 1) * half.y, (Side(ref seed) * 2 - 1) * half.z);
            return Splinter(from, at, 0.006f + 0.014f * Side(ref seed) * Side(ref seed), seed, it.Size.magnitude);
        }

        bool Splinter(Vector3 from, Vector3 at, float radius, uint seed, float size)
        {
            var dir = (at - from).normalized; float far = (at - from).magnitude, start = Math.Max(0, far - size); var ray = new Ray(from + dir * start, dir);
            float t = Surface(ray, far - start + size); if (t < 0) return false;
            Pierce(ray.GetPoint(t), dir, radius, seed, Math.Min(0.09f, size * 0.3f)); return true;
        }

        void Pierce(Vector3 hit, Vector3 dir, float radius, uint seed, float depth)
        {
            if (Net)
            {
                // A net has no inside: you look right through the tear.
                double r = Math.Max(0.02, radius * 1.7);
                Edit(hit, (float)r * 2.6f, e => { e.Refine(default, r * 1.7, Math.Max(0.012, r / 2), 4, 160); e.Cut(default, ArmorState.V(dir), r, 0.1, 0, seed); }); return;
            }
            var form = Impact.Hole(ArmorState.V(-dir), ArmorState.V(dir), radius, false, 0.002, false, seed);
            Edit(hit, (float)(form.ReachM * form.Stretch * 1.05), e => e.Strike(default, form, 0.02, Math.Max(0.006, radius / 1.8), 220), new Cavity { Into = dir, Depth = depth, HoleRadius = radius });
        }

        /// <summary>
        /// worker: a round flies through gear from one point to another. Every side it crosses gets a hole, also when it started or stopped
        /// halfway: a flight comes in pieces, one per frame.
        /// </summary>
        public bool Pass(Vector3 from, Vector3 to, float radius, GearKind all, uint parts, float push, Quaternion frame, uint seed, List<Piece> off, List<Puff> puffs, ref string note)
        {
            World(); var way = to - from; float far = way.magnitude, at = 0; if (far < 1e-3f) return false;
            var dir = way / far; if (all != GearKind.Net) FindItems(parts);
            var hits = new List<(Vector3 At, bool Exit)>(); var knocked = new List<int>();
            while (hits.Count < 6 && at < far)
            {
                var ray = new Ray(from + dir * at, dir);
                float t = Surface(ray, far - at, false, parts); int part = _foundPart, vertex = _foundVertex;
                float b = Surface(ray, t < 0 ? far - at : t, true, parts); bool exit = b >= 0 && (t < 0 || b < t);
                if (exit) { t = b; part = _foundPart; vertex = _foundVertex; }
                if (t < 0) break;
                var hit = ray.GetPoint(t); at += t + 0.004f;
                // Straps and seams lie on top of each other: that is one hole.
                if (hits.Count > 0 && (hits[hits.Count - 1].At - hit).sqrMagnitude < radius * radius * 4) continue;
                hits.Add((hit, exit));
                int item = -1; float best = 0.04f;
                if (all != GearKind.Net) for (int i = 0; i < _v.Count; i++) if (_item[i] >= 0) { float d = Vector3.Cross(_world[i] - from, dir).sqrMagnitude + Math.Max(0, (_world[i] - hit).sqrMagnitude - 0.25f); if (d < best) { best = d; item = _item[i]; } }
                puffs.Add(new Puff { Source = this, Part = part, Uv = _textured ? new Vector2((float)_v.Get(_uv, vertex, 0), (float)_v.Get(_uv, vertex, 1)) : Vector2.zero, Kind = item >= 0 ? KindOf(_items[item], all) : all, Radius = radius, Exit = exit, At = hit, Out = exit ? dir : -dir });
                if (item >= 0 && !_items[item].Off && !knocked.Contains(item)) knocked.Add(item);
            }
            if (hits.Count == 0) return false;
            // A net has no thickness, but its shreds still fly on with the round.
            if (all == GearKind.Net) for (int i = puffs.Count - 1; i >= 0 && puffs[i].Source == this; i--) { var p = puffs[i]; p.Exit = true; p.Out = dir; puffs[i] = p; }
            foreach (var (hit, exit) in hits) { Pierce(hit, exit ? -dir : dir, radius, seed, exit ? 0.07f : 0.09f); seed = seed * 1664525 + 0x5bd1; }
            note += $"{Name} pierced {hits.Count}x, ";
            if (push <= 0 || knocked.Count == 0) return true;
            MeasureItems();
            foreach (int k in knocked)
            {
                var it = _items[k]; var kind = KindOf(it, all); var size = it.Tight.Size; double kg = Gear.MassKg(kind, size.X, size.Y, size.Z); float speed = push / (float)kg;
                if (!Gear.KnockedOff(kind, speed) || kind == GearKind.Tool && size.Length > 2) continue;
                var p = TakeOut(k, true, frame); it.Off = true; if (p == null) continue;
                p.MassKg = (float)kg; p.Velocity = (dir * -0.5f + Vector3.up * 0.6f + new Vector3(Side(ref seed) - 0.5f, 0, Side(ref seed) - 0.5f)).normalized * Math.Min(speed, 7); p.Spin = 5; off.Add(p);
                note += $"knocked off {speed:0.0} m/s, ";
            }
            return true;
        }

        /// <summary>A net close to the explosion hangs in shreds; further away it is full of tears.</summary>
        void Tatter(Vector3 from, float tnt, bool jet, Cover cover, uint seed, int detail, ref string note)
        {
            int gone = 0; var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); var hi = -lo; float a = (seed & 255) * 0.1f;
            for (int s = 0; s < _subs.Length; s++)
            {
                var t = _tris[s];
                for (int i = 0; i < t.Count; i += 3)
                {
                    if (t[i] == t[i + 1]) continue;
                    var p = (_world[t[i]] + _world[t[i + 1]] + _world[t[i + 2]]) / 3; float d = (p - from).magnitude;
                    lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                    double bar = Gear.PeakBar(tnt, d); if (bar < Gear.NetBar * 0.5) continue;
                    // Strips and rags, not a neat circle.
                    double rag = 1 + 0.42 * Math.Sin(p.x * 7.3 + p.y * 4.1 + a) * Math.Sin(p.z * 6.7 - p.y * 5.3 + a * 1.7) + 0.35 * Math.Sin(p.x * 17 + p.z * 13 + a * 0.6);
                    if (bar * rag < Gear.NetBar || bar * rag * (1 - 0.65 * cover.Behind(p)) < Gear.NetBar) continue;
                    t[i + 1] = t[i + 2] = t[i]; _gone[s]++; gone++;
                }
            }
            if (gone > 0) { Changed = true; _taken = true; }
            if (hi.x < lo.x) return;
            var size = hi - lo; var near = Vector3.Max(lo, Vector3.Min(hi, from)); float away = (near - from).magnitude; int holes = 0;
            int want = away > Gear.ReachM(tnt) ? 0 : Gear.Blast(GearKind.Net, tnt, Math.Max(1, away), size.x * size.z * 0.5 + size.y * (size.x + size.z) * 0.3, 5, 0, jet, Side(ref seed)).Holes;
            for (int i = 0; i < want && Added < detail; i++)
            {
                var at = lo + new Vector3(size.x * Side(ref seed), size.y * Side(ref seed), size.z * Side(ref seed)); if (cover.Behind(at) > 0.6f) continue;
                var dir = (at - from).normalized; float far = (at - from).magnitude, start = Math.Max(0, far - 1.5f), t = Surface(new Ray(from + dir * start, dir), far - start + 1.5f);
                if (t < 0) continue;
                double r = 0.03 + 0.10 * Side(ref seed) * Side(ref seed); uint form = seed;
                Edit(from + dir * (start + t), (float)r * 2.4f, e => { e.Refine(default, r * 1.6, Math.Max(0.025, r / 1.6), 3, 120); e.Cut(default, ArmorState.V(dir), r, 0.1, 0, form); }); holes++;
            }
            if (gone + holes > 0) note += $"{Name} {gone} triangles gone, {holes} tears, ";
        }

        bool _taken;

        // ---- worker: taking triangles out

        /// <summary>Removes an item and, if asked for, returns it as a thing of its own.</summary>
        Piece TakeOut(int item, bool keep, Quaternion frame) => TakeOut((a, b, c) => _item[a] == item, keep, false, frame);

        Piece TakeOut(Func<int, int, int, bool> which, bool keep, bool inside, Quaternion frame, bool fit = true)
        {
            Piece piece = null; var map = new Dictionary<int, int>(); var from = new List<int>(); int own = _subs.Length, taken = 0;
            if (keep) { piece = new Piece { Source = this, Parts = new List<int>[own + 2] }; for (int s = 0; s < piece.Parts.Length; s++) piece.Parts[s] = new List<int>(); }
            int Mine(int g) { if (!map.TryGetValue(g, out int l)) { map[g] = l = from.Count; from.Add(g); } return l; }
            void Gather(List<int> t, int part, Action<int> remove)
            {
                for (int i = 0; i < t.Count; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2];
                    if (a == b || !which(a, b, c)) continue;
                    if (keep)
                    {
                        a = Mine(a); b = Mine(b); c = Mine(c); var p = piece.Parts[part]; p.Add(a); p.Add(b); p.Add(c);
                        // A tube or a can that is open shows its inside.
                        if (inside && part < own) { p = piece.Parts[own + 1]; p.Add(a); p.Add(c); p.Add(b); }
                    }
                    remove(i); taken++;
                }
            }
            for (int s = 0; s < _tris.Length; s++) { var t = _tris[s]; int k = s; Gather(t, s, i => { t[i + 1] = t[i + 2] = t[i]; _gone[k]++; }); }
            // A hole in the plate behind a cable also cut the cable, and its burnt inside then hangs on both. That does not fly along.
            var least = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); var most = -least;
            foreach (int g in from) { least = Vector3.Min(least, _world[g]); most = Vector3.Max(most, _world[g]); }
            var room = new Vector3(0.03f, 0.03f, 0.03f); least -= room; most += room;
            bool Within(int g) { var p = _world[g]; return p.x >= least.x && p.y >= least.y && p.z >= least.z && p.x <= most.x && p.y <= most.y && p.z <= most.z; }
            foreach (var (t, part) in new[] { (_wall, own), (_soot, own + 1) })
            {
                if (keep) for (int i = 0; i < t.Count; i += 3) if (t[i] != t[i + 1] && which(t[i], t[i + 1], t[i + 2]) && !(Within(t[i]) && Within(t[i + 1]) && Within(t[i + 2]))) t[i + 1] = t[i + 2] = t[i];
                Gather(t, part, i => t[i + 1] = t[i + 2] = t[i]);
                int w = 0; for (int i = 0; i < t.Count; i += 3) { if (t[i] == t[i + 1]) continue; if (w != i) { t[w] = t[i]; t[w + 1] = t[i + 1]; t[w + 2] = t[i + 2]; } w += 3; }
                t.RemoveRange(w, t.Count - w);
            }
            if (taken == 0) return null;
            Changed = true; _taken = true;
            if (!keep) return null;
            var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); var hi = -lo;
            if (!inside && fit) frame = Fit(from, frame);
            var back = new Quaternion(-frame.x, -frame.y, -frame.z, frame.w);
            foreach (int g in from) { var p = back * _world[g]; lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            piece.Centre = frame * ((lo + hi) * 0.5f); piece.Frame = frame; piece.Size = hi - lo; piece.Count = from.Count;
            piece.Streams = new byte[_strides.Length][];
            for (int s = 0; s < _strides.Length; s++)
            {
                int n = _strides[s]; var d = piece.Streams[s] = new byte[from.Count * n];
                for (int i = 0; i < from.Count; i++) Buffer.BlockCopy(_v.Streams[s], from[i] * n, d, i * n, n);
            }
            // From the pose of the vehicle to plain metres.
            var v = new VertexData(_fields, _strides, piece.Streams, from.Count);
            for (int i = 0; i < from.Count; i++)
            {
                var m = At(from[i]);
                v.SetV(_position, i, ArmorState.V(back * (_world[from[i]] - piece.Centre))); v.SetDirection(_normal, i, ArmorState.V(back * m.MultiplyVector(ArmorState.U(_v.GetV(_normal, from[i])))));
                if (_v.Find(VertexData.Tangent, out var tan)) v.SetDirection(tan, i, ArmorState.V(back * m.MultiplyVector(ArmorState.U(_v.GetV(tan, from[i])))));
            }
            return piece;
        }

        /// <summary>
        /// The directions in which a box fits closest around these points: those of the vehicle, or along the length of the thing. A whip antenna
        /// that lies askew in a big box would float above the ground.
        /// </summary>
        Quaternion Fit(List<int> points, Quaternion frame)
        {
            var mean = Vector3.zero; foreach (int g in points) mean += _world[g]; mean /= points.Count;
            float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
            foreach (int g in points) { var d = _world[g] - mean; xx += d.x * d.x; xy += d.x * d.y; xz += d.x * d.z; yy += d.y * d.y; yz += d.y * d.z; zz += d.z * d.z; }
            var axis = new Vector3(xx, xy, xz) + new Vector3(xy, yy, yz) * 0.7f + new Vector3(xz, yz, zz) * 0.4f;
            for (int i = 0; i < 24; i++) { axis = new Vector3(xx * axis.x + xy * axis.y + xz * axis.z, xy * axis.x + yy * axis.y + yz * axis.z, xz * axis.x + yz * axis.y + zz * axis.z); float l = axis.magnitude; if (l < 1e-12f) return frame; axis /= l; }
            // Turn the nearest direction of the vehicle onto the axis.
            Vector3 best = Vector3.forward; float most = 0;
            foreach (var a in new[] { Vector3.right, Vector3.up, Vector3.forward }) { float d = Vector3.Dot(frame * a, axis); if (Math.Abs(d) > Math.Abs(most)) { most = d; best = a; } }
            if (most < 0) axis = -axis;
            Vector3 was = frame * best, over = Vector3.Cross(was, axis); float w = 1 + Vector3.Dot(was, axis), n = (float)Math.Sqrt(over.sqrMagnitude + w * w);
            var turned = new Quaternion(over.x / n, over.y / n, over.z / n, w / n) * frame;
            return Volume(points, turned) < Volume(points, frame) * 0.8f ? turned : frame;
        }

        float Volume(List<int> points, Quaternion frame)
        {
            var back = new Quaternion(-frame.x, -frame.y, -frame.z, frame.w); var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); var hi = -lo;
            foreach (int g in points) { var p = back * _world[g]; lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            var s = hi - lo; return (s.x + 0.02f) * (s.y + 0.02f) * (s.z + 0.02f);
        }

        /// <summary>worker: takes the burnt funnels out from under a spot. Where the roof is gone you look into the vehicle itself.</summary>
        public int Open(Vector3 centre, float radius)
        {
            World(); int w = 0;
            for (int i = 0; i < _soot.Count; i += 3)
            {
                if (((_world[_soot[i]] + _world[_soot[i + 1]] + _world[_soot[i + 2]]) / 3 - centre).sqrMagnitude < radius * radius) continue;
                if (w != i) { _soot[w] = _soot[i]; _soot[w + 1] = _soot[i + 1]; _soot[w + 2] = _soot[i + 2]; }
                w += 3;
            }
            int gone = _soot.Count - w; if (gone > 0) { _soot.RemoveRange(w, gone); Changed = true; }
            return gone / 3;
        }

        // ---- worker: the gun tube

        /// <summary>Which vertices belong to the tube: those near its line that move along with the muzzle.</summary>
        bool[] OnTube(Tube tube, double from)
        {
            var on = new bool[_v.Count]; HashSet<int> bones = null; double reach = tube.ReachM;
            if (_bones != null)
            {
                bones = new HashSet<int>();
                for (int i = 0; i < _v.Count; i++) { var p = ArmorState.V(_world[i]); double s = tube.At(p); if (s > tube.Length - 1.2 && s < tube.Length + 1 && tube.Off(p) < reach) bones.Add(_w[i].boneIndex0); }
                if (bones.Count == 0) return null;
            }
            bool any = false;
            for (int i = 0; i < _v.Count; i++)
            {
                if (bones != null && !bones.Contains(_w[i].boneIndex0)) continue;
                var p = ArmorState.V(_world[i]); double s = tube.At(p);
                if (s < from || s > tube.Length + 1 || tube.Off(p) > reach * (Net ? 2.2 : 1)) continue;
                on[i] = any = true;
            }
            return any ? on : null;
        }

        public bool BendTube(Tube tube, double at, Vector3 push, double angle, int detail, ref string note)
        {
            World(); double width = Ballistics.Clamp(tube.CalibreMm * 0.004, 0.12, 0.5); var kink = new Kink(tube, at, ArmorState.V(push), angle, width);
            if (OnTube(tube, Math.Max(0, at - width)) == null) return false;
            // Long smooth pieces of tube have no vertices to bend at.
            if (!Net) Edit(ArmorState.U(tube.Point(at)), (float)(width + tube.ReachM), e => e.Refine(default, width * 0.7 + tube.RadiusM, Math.Max(0.03, width / 7), 5, Math.Min(3500, detail - Added)));
            var on = OnTube(tube, Math.Max(0, at - width)); int n = 0;
            for (int i = 0; i < on.Length; i++)
            {
                if (!on[i]) continue;
                var p = ArmorState.V(_world[i]); if (!kink.Moves(p)) continue;
                var normal = ArmorState.V(At(i).MultiplyVector(ArmorState.U(_v.GetV(_normal, i)))).Unit;
                kink.Apply(ref p, ref normal); Place(i, ArmorState.U(p), normal); n++;
            }
            if (n == 0) return false;
            for (int s = 0; s < _tris.Length; s++) Bound(s, 0);
            Changed = true; note += $"{Name}: tube bent {angle * 57.3:0.0} degrees at {at:0.0} of {tube.Length:0.0} m, {n} vertices, ";
            return true;
        }

        /// <summary>worker: breaks the tube and returns the front half.</summary>
        public Piece BreakTube(Tube tube, double at, Quaternion frame, uint seed, int detail, ref string note)
        {
            World(); var centre = tube.Point(at); var c = ArmorState.U(centre); double jag = Ballistics.Clamp(tube.RadiusM * 0.9, 0.02, 0.09), reach = tube.ReachM;
            if (OnTube(tube, at) == null) { note += $"{Name}: no tube, "; return null; }
            float around = (float)(reach + jag * 3);
            if (!Net) Edit(c, around, e => e.Refine(default, tube.RadiusM * 1.4 + jag, Math.Max(0.012, tube.RadiusM / 4), 6, Math.Min(4000, detail - Added)));
            var on = OnTube(tube, at - jag * 2); if (on == null) { note += $"{Name}: no tube left, "; return null; }
            // The part that flies off is copied first; after that the edge is worked out on what stays.
            bool Off(int x, int y, int z) => x < on.Length && on[x] && y < on.Length && on[y] && z < on.Length && on[z] && MeshEdit.Past((ArmorState.V(_world[x]) + ArmorState.V(_world[y]) + ArmorState.V(_world[z])) * (1.0 / 3) - centre, tube.Dir, reach * (Net ? 2.2 : 1), jag, seed);
            var rim = new List<(int, int)>();
            if (!Net) RimOfBreak(centre, Off, rim);
            var piece = TakeOut(Off, true, !Net, frame);
            if (piece == null) { int n = 0; foreach (bool b in on) if (b) n++; note += $"{Name}: nothing past the break, {n} on the tube, "; return null; }
            if (rim.Count > 2) CapTube(rim, c, -ArmorState.U(tube.Dir), (float)tube.RadiusM);
            note += $"{Name}: tube broken at {at:0.0} of {tube.Length:0.0} m, {piece.Count} vertices off, rim {rim.Count}, ";
            return piece;
        }

        /// <summary>Edges between what goes and what stays, near the break.</summary>
        void RimOfBreak(V3 centre, Func<int, int, int, bool> off, List<(int, int)> rim)
        {
            var edges = new Dictionary<((int, int, int), (int, int, int)), (int, int)>();
            (int, int, int) Key(int g) { var p = _world[g]; return ((int)Math.Round((p.x - centre.X) * 20000), (int)Math.Round((p.y - centre.Y) * 20000), (int)Math.Round((p.z - centre.Z) * 20000)); }
            for (int s = 0; s < _subs.Length; s++)
            {
                var t = _tris[s];
                for (int i = 0; i < t.Count; i += 3)
                {
                    if (t[i] == t[i + 1] || !off(t[i], t[i + 1], t[i + 2])) continue;
                    for (int k = 0; k < 3; k++) { int a = t[i + k], b = t[i + (k + 1) % 3]; edges[(Key(a), Key(b))] = (a, b); }
                }
            }
            foreach (var e in edges)
                if (!edges.ContainsKey((e.Key.Item2, e.Key.Item1)) && (ArmorState.V(_world[e.Value.Item1]) - centre).Length < 0.4) rim.Add(e.Value);
        }

        /// <summary>The broken end: a ring of torn steel, and the dark bore.</summary>
        void CapTube(List<(int A, int B)> rim, Vector3 centre, Vector3 into, float radius)
        {
            _p.Clear(); _n.Clear(); _global.Clear(); _index.Clear(); foreach (var x in _sub) x.Clear();
            while (_sub.Count < _tris.Length) _sub.Add(new List<int>());
            var edit = _edit; edit.Begin(_p, _n, _sub);
            foreach (var (a, b) in rim) edit.Rim.Add((Take(a, centre), Take(b, centre)));
            edit.AlongPath = ArmorState.V(into).AnyPerpendicular; edit.AcrossPath = V3.Cross(ArmorState.V(into), edit.AlongPath);
            AddCavity(edit, centre, new Cavity { Into = into, Depth = radius * 4, HoleRadius = Math.Max(0.016f, radius), Wall = radius * 0.7f });
            Changed = true;
        }

        // ---- main: what a piece needs from the original

        public UnityEngine.Rendering.VertexAttributeDescriptor[] Attributes => _attributes;
        public int[] Strides => _strides;
        public Material MaterialOf(int part, Material[] all) => part >= _subs.Length ? part == _subs.Length ? MeshDamage.Metal(Aluminium) : MeshDamage.Soot() : all.Length == 0 ? null : all[Math.Min(part, all.Length - 1)];
    }
}
