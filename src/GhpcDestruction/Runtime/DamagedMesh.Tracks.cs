using System;
using System.Collections.Generic;
using GhpcDestruction.Logic;
using UnityEngine;

namespace GhpcDestruction.Runtime
{
    /// <summary>Where a track breaks, in world space at the moment the batch was made.</summary>
    sealed class TrackWork { public Vector3 Centre, Out, Up, Ahead; public float Length, Speed; public uint Seed; }

    sealed partial class DamagedMesh
    {
        // ---- worker

        /// <summary>
        /// worker: takes a piece out of the part of the track that lies on the ground and lets the two ends stand out a little. The stretches
        /// between the wheels are single long faces, so they are cut across first.
        /// </summary>
        public bool CutTrack(TrackWork w, Quaternion frame, List<Piece> off, ref string note)
        {
            if (_state == State.Failed) return false; World(); uint seed = w.Seed;
            float Along(int v) => Vector3.Dot(_world[v] - w.Centre, w.Ahead);
            float High(int v) => Vector3.Dot(_world[v] - w.Centre, w.Up);
            float low = float.MaxValue, high = float.MinValue, back = float.MaxValue, front = float.MinValue;
            for (int i = 0; i < _v.Count; i++) { float h = High(i), a = Along(i); low = Math.Min(low, h); high = Math.Max(high, h); back = Math.Min(back, a); front = Math.Max(front, a); }
            // Spare links and guards also have a track in their name.
            if (front - back < 2.5f || high - low < 0.35f) { note += $"{Name}: no whole track, "; return false; }
            float half = w.Length * 0.5f, top = low + (high - low) * 0.42f; const float bend = 0.36f; int before = _v.Count;
            bool Below(int a, int b, int c) => High(a) < top && High(b) < top && High(c) < top;
            foreach (float at in new[] { -half, half, -half - bend * 0.33f, half + bend * 0.33f, -half - bend * 0.66f, half + bend * 0.66f, -half - bend, half + bend }) Slice(v => Along(v) - at, Below);
            bool Gone(int a, int b, int c) => Below(a, b, c) && Math.Abs(Along(a) + Along(b) + Along(c)) < w.Length * 1.5f;
            var piece = TakeOut(Gone, true, false, frame, false); if (piece == null) { note += $"{Name}: nothing to cut, "; return false; }
            // You look into the ends, and the model is a hollow shell. The back gets the picture of the track too: its teeth are cut out of flat
            // strips, which would turn into black walls.
            foreach (var p in piece.Parts) for (int i = 0, n = p.Count; i < n; i += 3) { p.Add(p[i]); p.Add(p[i + 2]); p.Add(p[i + 1]); }
            piece.MassKg = (float)Wheels.TrackKg(piece.Size.z, piece.Size.x); piece.Spin = 1 + 2 * Side(ref seed);
            piece.Velocity = (w.Out * (0.8f + 0.5f * Side(ref seed)) + w.Up * (0.25f + 0.5f * Side(ref seed)) + w.Ahead * (Side(ref seed) - 0.5f)).normalized * w.Speed; off.Add(piece);
            // The ends are no longer under tension.
            foreach (int end in new[] { -1, 1 })
            {
                float lift = 0.01f + 0.05f * Side(ref seed), aside = 0.02f + 0.08f * Side(ref seed); var moved = new HashSet<int>();
                for (int s = 0; s < _subs.Length; s++)
                {
                    var t = _tris[s];
                    for (int i = 0, n = t.Count; i < n; i += 3)
                    {
                        if (t[i] == t[i + 1] || !Below(t[i], t[i + 1], t[i + 2])) continue;
                        bool near = true; for (int k = 0; k < 3; k++) { float d = Along(t[i + k]) * end - half; near &= d > -0.01f && d < bend + 0.01f; }
                        if (!near) continue;
                        t.Add(t[i]); t.Add(t[i + 2]); t.Add(t[i + 1]);
                        for (int k = 0; k < 3; k++) moved.Add(t[i + k]);
                    }
                }
                var to = new List<(int, Vector3)>();
                foreach (int v in moved) { float k = Mathf.Clamp01(1 - (Along(v) * end - half) / bend); to.Add((v, _world[v] + (w.Up * lift + w.Out * aside) * (k * k))); }
                foreach (var (v, p) in to) Place(v, p, ArmorState.V(At(v).MultiplyVector(ArmorState.U(_v.GetV(_normal, v)))).Unit);
            }
            for (int s = 0; s < _tris.Length; s++) Bound(s, 0);
            Changed = true; note += $"{Name}: {piece.Size.z:0.00} m of track gone, {piece.Count} vertices, {_v.Count - before} added, {piece.MassKg:0} kg, {w.Speed:0.0} m/s, ";
            return true;
        }

        /// <summary>
        /// Cuts triangles in two along a plane, given as the distance of a vertex to it. Each new edge is shared by both sides, so nothing shows
        /// until one of them is taken away.
        /// </summary>
        void Slice(Func<int, float> side, Func<int, int, int, bool> which)
        {
            const float close = 0.002f; var cut = new Dictionary<(int, int), int>();
            int Cross(int a, int b)
            {
                var key = a < b ? (a, b) : (b, a); if (cut.TryGetValue(key, out int g)) return g;
                a = key.Item1; b = key.Item2; float x = side(a), y = side(b), t = x / (x - y);
                g = _v.Between(a, b, t); Room(); Follow(g, a); Added++; _world[g] = Vector3.Lerp(_world[a], _world[b], t);
                if (_bones == null || _w[a].Equals(_w[b])) _local[g] = Vector3.Lerp(_local[a], _local[b], t);
                else { _local[g] = Inverse(g).MultiplyPoint3x4(_world[g]); _v.SetV(_position, g, ArmorState.V(_local[g])); }
                return cut[key] = g;
            }
            foreach (var t in _tris)
                for (int i = 0, n = t.Count; i < n; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2]; if (a == b || !which(a, b, c)) continue;
                    float x = side(a), y = side(b), z = side(c);
                    if (Math.Min(x, Math.Min(y, z)) > -close || Math.Max(x, Math.Max(y, z)) < close) continue;
                    // Turn it so that the corner that is alone on its side comes first.
                    if (y > 0 == z > 0) { } else if (x > 0 == z > 0) { int k = a; a = b; b = c; c = k; } else { int k = a; a = c; c = b; b = k; }
                    int ab = Cross(a, b), ac = Cross(a, c);
                    t[i] = a; t[i + 1] = ab; t[i + 2] = ac; t.Add(ab); t.Add(b); t.Add(c); t.Add(ab); t.Add(c); t.Add(ac);
                }
        }
    }
}
