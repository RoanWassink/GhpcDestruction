using System;
using System.Collections.Generic;
using GhpcDestruction.Logic;
using UnityEngine;

namespace GhpcDestruction.Runtime
{
    /// <summary>What has to happen to one wheel, in world space at the moment the batch was made.</summary>
    sealed class WheelWork
    {
        public Vector3 Hub, From; public WheelHarm Was, Now; public float Radius, Strength, Speed; public bool Tyre; public uint Seed;
        /// <summary>Along the axle away from the vehicle, straight down, and forward.</summary>
        public Vector3 Out, Down, Ahead;
    }

    sealed partial class DamagedMesh
    {
        bool _moreBones;

        // ---- main: bones

        public int BoneOf(Transform t) => _bones == null ? -1 : Array.IndexOf(_bones, t);

        /// <summary>
        /// main: gives the mesh one more bone, in the place of an existing one. The rubber of a flat tyre hangs on it: that stays flat at the
        /// bottom while the wheel inside goes on turning.
        /// </summary>
        public int AddBone(Transform like, Transform bone)
        {
            int k = BoneOf(like), n = _bones?.Length ?? 0, at = BoneOf(bone);
            if (at >= 0 || k < 0 || n > 250 || _bind.Length < n) return at;
            Array.Resize(ref _bones, n + 1); _bones[n] = bone;
            var bind = new Matrix4x4[n + 1]; Array.Copy(_bind, bind, n); bind[n] = bone.worldToLocalMatrix * like.localToWorldMatrix * _bind[k]; _bind = bind;
            if (_pose != null) { Array.Resize(ref _pose, n + 1); Array.Resize(ref _inverse, n + 1); Array.Resize(ref _hasInverse, n + 1); _pose[n] = bone.localToWorldMatrix * bind[n]; }
            _moreBones = true; return n;
        }

        // ---- worker

        static double Turned(Vector3 p, WheelWork w) => Math.Atan2(Vector3.Dot(p, w.Ahead), Vector3.Dot(p, w.Down));

        /// <summary>
        /// worker: damages the wheel on this bone, or takes it off. <paramref name="rubber"/> is the bone for a flat tyre. Returns the number of
        /// vertices of the wheel in this mesh.
        /// </summary>
        public int Wheel(WheelWork w, int bone, int rubber, Quaternion frame, int detail, List<Piece> off, ref string note)
        {
            if (_state == State.Failed) return 0; Rubber = false; World(); int found = 0; float radius = 0;
            // A model without bones is one wheel and nothing else.
            bool On(int v) => _w == null || _w[v].boneIndex0 == bone || rubber >= 0 && _w[v].boneIndex0 == rubber;
            bool Soft(int v) => _w != null && _w[v].boneIndex0 == rubber;
            for (int i = 0; i < _v.Count; i++) if (On(i)) { found++; var p = _world[i] - w.Hub; radius = Math.Max(radius, (p - w.Out * Vector3.Dot(p, w.Out)).magnitude); }
            if (found == 0) return 0;
            bool whole = radius > w.Radius * 0.7f; uint seed = w.Seed; float rim = (float)Wheels.RimM(whole ? radius : w.Radius, w.Tyre);
            // Small parts that turn with the wheel, such as a mudguard, only come off along with it.
            int room = Math.Min(4000, detail - Added);
            if (whole && w.Tyre && w.Now >= WheelHarm.Flat && w.Now != WheelHarm.Off && w.Was < WheelHarm.Flat && rubber >= 0) { Loosen(w, bone, rubber, rim); LetAirOut(w, radius, Soft, room); note += $"{Name}: flat, "; }
            if (whole && w.Tyre && w.Now == WheelHarm.Torn && rubber >= 0) Rip(w, bone, radius, rim, Soft, frame, room, off, ref seed, ref note);
            if (whole && (w.Now == WheelHarm.Scarred || w.Now == WheelHarm.Off)) Scar(w, radius, rim, On, room, ref seed, ref note);
            if (w.Now != WheelHarm.Off) return found;
            var piece = TakeOut((a, b, c) => On(a), true, false, frame, false); if (piece == null) return found;
            piece.Wheel = whole; piece.MassKg = whole ? (float)Wheels.MassKg(w.Radius, piece.Size.x, w.Tyre) : 5; piece.Spin = 1.5f + 3 * Side(ref seed);
            // The blast throws it against the hull or the ground, and from there it can only go outwards.
            var along = w.Ahead * Mathf.Clamp(Vector3.Dot(w.Hub - w.From, w.Ahead), -1, 1);
            piece.Velocity = (w.Out * (0.7f + 0.5f * Side(ref seed)) + along * 0.5f - w.Down * (0.35f + 0.5f * Side(ref seed))).normalized * w.Speed;
            off.Add(piece); note += $"{Name}: wheel off, {piece.Count} vertices, {piece.Size.x:0.00}x{piece.Size.y:0.00} m, {piece.MassKg:0} kg, {w.Speed:0.0} m/s, ";
            return found;
        }

        /// <summary>
        /// The rubber goes to a bone of its own. It is what hangs together and reaches further out than the rim; the disc of a truck wheel is a
        /// separate thing.
        /// </summary>
        void Loosen(WheelWork w, int bone, int rubber, float rim)
        {
            var up = new Dictionary<int, int>(); var same = new Dictionary<(int, int, int), int>(); var far = new HashSet<int>();
            int Top(int i) { while (up[i] != i) { up[i] = up[up[i]]; i = up[i]; } return i; }
            void Join(int a, int b) { a = Top(a); b = Top(b); if (a != b) up[b] = a; }
            for (int i = 0; i < _v.Count; i++)
            {
                if (_w[i].boneIndex0 != bone) continue;
                up[i] = i; var p = _world[i]; var key = ((int)Math.Round(p.x * 2000), (int)Math.Round(p.y * 2000), (int)Math.Round(p.z * 2000));
                if (same.TryGetValue(key, out int o)) Join(o, i); else same[key] = i;
            }
            foreach (var t in _tris) for (int i = 0; i < t.Count; i += 3) if (t[i] != t[i + 1] && up.ContainsKey(t[i]) && up.ContainsKey(t[i + 1]) && up.ContainsKey(t[i + 2])) { Join(t[i], t[i + 1]); Join(t[i], t[i + 2]); }
            var mine = new List<int>(up.Keys); foreach (int i in mine) { var p = _world[i] - w.Hub; if ((p - w.Out * Vector3.Dot(p, w.Out)).magnitude > rim * 1.25f) far.Add(Top(i)); }
            _v.Find(VertexData.BlendIndices, out var bi); bool weighted = _v.Find(VertexData.BlendWeight, out var bw);
            foreach (int i in mine)
            {
                if (!far.Contains(Top(i))) continue;
                var n = ArmorState.V(At(i).MultiplyVector(ArmorState.U(_v.GetV(_normal, i)))).Unit;
                _w[i] = new BoneWeight { boneIndex0 = rubber, weight0 = 1 };
                for (int c = 0; c < bi.Dimension; c++) _v.Set(bi, i, c, c == 0 ? rubber : 0);
                if (weighted) for (int c = 0; c < bw.Dimension; c++) _v.Set(bw, i, c, c == 0 ? 1 : 0);
                Place(i, _world[i], n);
            }
            Changed = true;
        }

        void LetAirOut(WheelWork w, float radius, Func<int, bool> soft, int room)
        {
            var at = w.Down * (radius * 0.8f); double stands = Wheels.StandsM(radius, w.Now);
            Edit(w.Hub + at, radius * 0.85f, e =>
            {
                e.Refine(default, radius * 0.85, 0.08, 2, Math.Min(900, room));
                for (int i = 0; i < e.P.Count; i++)
                {
                    var p = ArmorState.U(e.P[i]) + at; double x = Vector3.Dot(p, w.Out), y = Vector3.Dot(p, w.Down), z = Vector3.Dot(p, w.Ahead);
                    if (!Wheels.Sag(ref x, ref y, ref z, radius, stands)) continue;
                    e.P[i] = ArmorState.V(w.Out * (float)x + w.Down * (float)y + w.Ahead * (float)z - at); e.Moved.Add(i);
                }
            }, null, soft);
        }

        /// <summary>Rips a piece out of the tyre. What is left hangs around the rim, and you can see the inside.</summary>
        void Rip(WheelWork w, int bone, float radius, float rim, Func<int, bool> soft, Quaternion frame, int room, List<Piece> off, ref uint seed, ref string note)
        {
            // On the side of the explosion. From straight beside the wheel any side will do, but the hole should show.
            var to = w.From - w.Hub; to -= w.Out * Vector3.Dot(to, w.Out); double middle = to.magnitude > 0.35f ? Turned(to, w) : (Side(ref seed) * 2 - 1) * 2.6, half = Wheels.TearAngle(w.Strength, Side(ref seed)); uint form = seed;
            var towards = w.Down * (float)Math.Cos(middle) + w.Ahead * (float)Math.Sin(middle);
            Edit(w.Hub + towards * (radius * 0.6f), radius * 0.95f, e => e.Refine(default, radius * 0.95, 0.065, 3, Math.Min(2600, room)), null, soft);
            bool Gone(int a, int b, int c)
            {
                if (!soft(a)) return false;
                var p = (_world[a] + _world[b] + _world[c]) / 3 - w.Hub; float x = Vector3.Dot(p, w.Out), r = (p - w.Out * x).magnitude;
                return r > rim * 1.06f && Wheels.InTear(Turned(p, w), middle, half, r, x, form);
            }
            var piece = TakeOut(Gone, true, true, frame);
            if (piece != null)
            {
                piece.MassKg = (float)(Wheels.MassKg(radius, 0.35, true) * 0.6 * half / Math.PI); piece.Spin = 4; piece.Velocity = (towards * 0.4f + w.Out * (0.5f + 0.4f * Side(ref seed)) - w.Down * (0.6f + 0.4f * Side(ref seed))).normalized * Math.Max(2.5f, w.Speed);
                off.Add(piece); note += $"{Name}: {half * 114.6:0} degrees of tyre gone, ";
            }
            if (w.Was >= WheelHarm.Torn) return;
            // The rubber has an inside now, and the rim a bed.
            foreach (var t in _tris) for (int i = 0; i < t.Count; i += 3) if (t[i] != t[i + 1] && soft(t[i])) { _soot.Add(t[i]); _soot.Add(t[i + 2]); _soot.Add(t[i + 1]); }
            Bed(w, bone, rim);
        }

        /// <summary>The metal ring between the two edges of the rim, which nobody could see before. It gets the paint of the rim.</summary>
        void Bed(WheelWork w, int bone, float rim)
        {
            int like = -1, part = -1; float near = float.MaxValue, lo = float.MaxValue, hi = float.MinValue, r = 0;
            for (int s = 0; s < _subs.Length; s++)
                foreach (int i in _tris[s])
                {
                    if (_w[i].boneIndex0 != bone) continue;
                    var p = _world[i] - w.Hub; float x = Vector3.Dot(p, w.Out), q = (p - w.Out * x).magnitude; if (q < rim * 0.75f || q > rim * 1.2f) continue;
                    lo = Math.Min(lo, x); hi = Math.Max(hi, x); r = Math.Max(r, q); if (Math.Abs(q - rim) < near) { near = Math.Abs(q - rim); like = i; part = s; }
                }
            // On a small tyre the rim is one with the rubber; that has a closed inside of its own.
            if (like < 0 || hi - lo < 0.08f) return;
            const int around = 28; int first = _v.Count, from = _tris[part].Count; r *= 0.97f;
            for (int i = 0; i <= around; i++)
            {
                double a = i * 2 * Math.PI / around; var way = w.Down * (float)Math.Cos(a) + w.Ahead * (float)Math.Sin(a);
                foreach (float x in new[] { lo, hi }) { int g = _v.Copy(like); Room(); Follow(g, like); Place(g, w.Hub + way * r + w.Out * x, ArmorState.V(way)); }
            }
            bool flip = Vector3.Dot(Vector3.Cross(_world[first + 1] - _world[first], _world[first + 2] - _world[first]), w.Down) < 0;
            for (int i = 0; i < around; i++)
            {
                int a = first + i * 2, b = a + 1, c = a + 2, d = a + 3;
                foreach (var (x, y, z) in new[] { (a, b, c), (b, d, c) }) { _tris[part].Add(x); _tris[part].Add(flip ? z : y); _tris[part].Add(flip ? y : z); }
            }
            Bound(part, from); Changed = true;
        }

        /// <summary>Bites out of the rubber band, a bent disc and splinter holes.</summary>
        void Scar(WheelWork w, float radius, float rim, Func<int, bool> on, int room, ref uint seed, ref string note)
        {
            float strength = Math.Min(1.2f, w.Strength), wide = 0; uint form = seed; var way = (w.From - w.Hub).normalized;
            for (int i = 0; i < _v.Count; i++) if (on(i)) wide = Math.Max(wide, Vector3.Dot(_world[i] - w.Hub, w.Out));
            float ahead = Side(ref seed) - 0.5f, up = Side(ref seed) - 0.5f;
            Edit(w.Hub, radius * 1.2f, e =>
            {
                e.Refine(default, radius * 1.2, w.Tyre ? 0.09 : 0.036, 4, Math.Min(2400, room));
                var face = w.Out * (wide * 0.8f) + (w.Ahead * ahead + w.Down * up) * radius; var into = (-w.Out * 1.2f - way).normalized;
                e.Dent(ArmorState.V(face), ArmorState.V(into), radius * 0.75, (0.02 + 0.045 * strength) * (radius / 0.33), form);
                if (w.Tyre) return;
                for (int i = 0; i < e.P.Count; i++)
                {
                    var p = ArmorState.U(e.P[i]); float x = Vector3.Dot(p, w.Out); var flat = p - w.Out * x; float r = flat.magnitude; if (r < rim * 0.98f) continue;
                    // The two halves of a road wheel are not bitten in the same place.
                    double bite = Wheels.Bite(Turned(flat, w), form + (x > 0 ? 0u : 77u), strength); if (bite <= 0) continue;
                    e.P[i] = ArmorState.V(w.Out * x + flat * ((r - (r - rim * 0.98f) * (float)bite) / r)); e.Moved.Add(i);
                }
            }, null, on);
            int holes = 2 + (int)(4 * strength * Side(ref seed));
            for (int i = 0; i < holes; i++)
            {
                double a = Side(ref seed) * 6.283; float r = radius * (0.25f + 0.5f * Side(ref seed));
                var at = w.Hub + w.Out * (wide * 0.7f) + (w.Down * (float)Math.Cos(a) + w.Ahead * (float)Math.Sin(a)) * r; var start = at + (w.Out + way * 0.6f).normalized * 0.5f;
                Splinter(start, at - w.Out * 0.05f, 0.006f + 0.012f * Side(ref seed), seed, 0.6f);
            }
            note += $"{Name}: scarred {strength:0.00}, ";
        }
    }
}
