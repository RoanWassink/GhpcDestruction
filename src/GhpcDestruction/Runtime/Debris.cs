using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;

namespace GhpcDestruction.Runtime
{
    /// <summary>
    /// Pieces that came off a vehicle. They fall and tumble for some seconds and then lie still without costing anything but a draw call.
    /// They only touch the ground: vehicles drive over them and rounds do not notice them.
    /// </summary>
    static class Debris
    {
        sealed class Thing { public GameObject Object; public Rigidbody Body; public Collider Collider; public Mesh Mesh; public float Until; }
        static readonly Queue<Piece> _waiting = new Queue<Piece>();
        static readonly List<Thing> _things = new List<Thing>();
        static int _moving;
        const float MovesFor = 9f; const int MaxWaiting = 120;

        public static int Waiting => _waiting.Count;
        public static bool Busy => _waiting.Count > 0 || _moving > 0;
        /// <summary>For the test bed.</summary>
        public static int Made;

        public static void Clear()
        {
            foreach (var t in _things) Remove(t);
            _things.Clear(); _waiting.Clear(); _moving = 0;
        }

        public static void Add(Piece p) { if (_waiting.Count < MaxWaiting) _waiting.Enqueue(p); }

        public static void Tick(Stopwatch t, double budgetMs)
        {
            double until = t.Elapsed.TotalMilliseconds + budgetMs;
            while (_waiting.Count > 0 && t.Elapsed.TotalMilliseconds < until) Make(_waiting.Dequeue());
            if (_moving == 0) return;
            _moving = 0;
            for (int i = _things.Count - 1; i >= 0; i--)
            {
                var x = _things[i]; if (!x.Body) continue;
                bool lost = x.Body.position.y < -150;
                if (!lost && Time.time < x.Until && !x.Body.IsSleeping()) { _moving++; continue; }
                // Still falling after all this time: there is no ground under it.
                if (lost || x.Body.velocity.y < -6) { Remove(x); _things.RemoveAt(i); continue; }
                UnityEngine.Object.Destroy(x.Collider); UnityEngine.Object.Destroy(x.Body); x.Body = null;
            }
        }

        static void Remove(Thing t) { if (t.Object) UnityEngine.Object.Destroy(t.Object); if (t.Mesh) UnityEngine.Object.Destroy(t.Mesh); }

        static Mesh _drum;
        /// <summary>A drum of one by one metre with its axle along x, for wheels.</summary>
        static Mesh Drum()
        {
            if (_drum) return _drum;
            const int n = 18; var at = new Vector3[n * 2]; var t = new List<int>();
            for (int i = 0; i < n; i++) { float a = i * 2 * Mathf.PI / n; at[i] = new Vector3(-0.5f, Mathf.Cos(a) * 0.5f, Mathf.Sin(a) * 0.5f); at[i + n] = at[i] + Vector3.right; }
            for (int i = 0; i < n; i++) { int j = (i + 1) % n; t.AddRange(new[] { i, j, i + n, j, j + n, i + n }); if (i > 1) t.AddRange(new[] { 0, i, i - 1, n, n + i - 1, n + i }); }
            return _drum = new Mesh { name = "GhpcDestruction drum", vertices = at, triangles = t.ToArray(), hideFlags = HideFlags.HideAndDontSave };
        }

        static void Make(Piece p)
        {
            var source = p.Source.Renderer; int most = Settings.Debris;
            if (!source || most == 0 || p.Count == 0) return;
            while (_things.Count >= most) { Remove(_things[0]); _things.RemoveAt(0); }
            var mesh = new Mesh { name = p.Source.Name + " (piece)" };
            mesh.SetVertexBufferParams(p.Count, p.Source.Attributes);
            for (int s = 0; s < p.Streams.Length; s++) mesh.SetVertexBufferData(p.Streams[s], 0, 0, p.Count * p.Source.Strides[s], s, MeshUpdateFlags.DontRecalculateBounds);
            mesh.indexFormat = p.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            var all = source.sharedMaterials; var mats = new List<Material>(); var parts = new List<List<int>>();
            for (int i = 0; i < p.Parts.Length; i++) if (p.Parts[i].Count > 0) { mats.Add(p.Source.MaterialOf(i, all)); parts.Add(p.Parts[i]); }
            mesh.subMeshCount = parts.Count;
            for (int i = 0; i < parts.Count; i++) mesh.SetTriangles(parts[i], i, false);
            mesh.bounds = new Bounds(Vector3.zero, p.Size + Vector3.one * 0.02f);

            var go = new GameObject("GhpcDestruction piece") { layer = source.gameObject.layer };
            Vector3 at = p.Centre, speed = p.Velocity; var turned = p.Frame;
            if (p.Unit)
            {
                // The vehicle drove on while this was worked out.
                var turn = p.Unit.rotation * Quaternion.Inverse(p.UnitTurned);
                at = p.Unit.position + turn * (at - p.UnitAt); turned = turn * turned; speed = turn * speed;
                var hull = p.Unit.GetComponent<Rigidbody>(); if (hull) speed += hull.velocity;
            }
            go.transform.SetPositionAndRotation(at, turned);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterials = mats.ToArray(); r.shadowCastingMode = source.shadowCastingMode;

            int ground = LayerMask.GetMask("Terrain");
            // A flat piece that starts halfway in the ground, such as a length of track, could sink through it.
            Vector3 x = turned * Vector3.right, y = turned * Vector3.up, z = turned * Vector3.forward; float half = (Mathf.Abs(x.y) * p.Size.x + Mathf.Abs(y.y) * p.Size.y + Mathf.Abs(z.y) * p.Size.z) / 2;
            if (Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out var floor, 1.5f + half + 0.03f, ground)) go.transform.position = at = new Vector3(at.x, floor.point.y + half + 0.03f, at.z);
            // The solid part sits on a layer of its own, so nothing in the game that looks for vehicles or armour finds it.
            var solid = new GameObject("solid") { layer = 2 }; solid.transform.SetParent(go.transform, false);
            Collider box;
            if (p.Wheel) { var round = solid.AddComponent<MeshCollider>(); round.convex = true; round.sharedMesh = Drum(); solid.transform.localScale = new Vector3(p.Size.x * 0.9f, p.Size.y, p.Size.z); box = round; }
            else { var flat = solid.AddComponent<BoxCollider>(); flat.size = Vector3.Max(p.Size * 0.86f, Vector3.one * 0.03f); box = flat; }
            box.includeLayers = ground; box.excludeLayers = ~ground;
            var body = go.AddComponent<Rigidbody>(); body.mass = Mathf.Max(1, p.MassKg); body.drag = 0.05f; body.angularDrag = 0.6f; body.interpolation = RigidbodyInterpolation.Interpolate; body.collisionDetectionMode = CollisionDetectionMode.Continuous;
            body.velocity = speed; body.maxAngularVelocity = 12; body.angularVelocity = UnityEngine.Random.onUnitSphere * p.Spin;
            _things.Add(new Thing { Object = go, Body = body, Collider = box, Mesh = mesh, Until = Time.time + MovesFor }); _moving++; Made++;
            if (Settings.Debug) Plugin.Log($"  piece of {p.Source.Name}: {p.Count} vertices, {p.Size.x:0.00}x{p.Size.y:0.00}x{p.Size.z:0.00} m, {p.MassKg:0} kg, {speed.magnitude:0.0} m/s");
        }
    }
}
