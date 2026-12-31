using System;
using System.Collections.Generic;
using GhpcDestruction.Logic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GhpcDestruction.Runtime
{
    /// <summary>What goes behind a hole: the cut face of the plate, <see cref="Wall"/> metres of bare metal, and a burnt funnel along this direction.</summary>
    struct Cavity { public Vector3 Into; public float Depth, HoleRadius, Wall; }

    /// <summary>
    /// A private, editable copy of the mesh of one renderer. The meshes of the game are shared between vehicles and mostly locked for the
    /// CPU, so the data comes back from the graphics card first.
    /// Three kinds of members: those marked "main" may only run on the game's thread, those marked "worker" only on the thread of
    /// <see cref="MeshDamage"/>. The two never touch a mesh at the same time.
    /// </summary>
    sealed partial class DamagedMesh
    {
        enum State { Loading, Loaded, Ready, Failed }

        public readonly Renderer Renderer;
        public readonly bool Net;
        public string Name => _name + (Net ? " [net]" : "");
        /// <summary>Vertices that refining has added so far.</summary>
        public int Added { get; private set; }
        public bool Loading => _state == State.Loading;
        public bool Usable => _state == State.Loaded || _state == State.Ready;
        /// <summary>Middle of the part in the world, as of the last snapshot.</summary>
        public Vector3 Centre { get; private set; }
        /// <summary>main: bare metal shows aluminium instead of steel. Counts until the first damage is on screen.</summary>
        public bool Aluminium;
        /// <summary>Set by the worker when the visible mesh has to follow.</summary>
        public bool Changed { get; private set; }

        volatile State _state;
        readonly SkinnedMeshRenderer _skin; readonly MeshFilter _filter;
        readonly string _name; readonly Bounds _bounds;
        readonly VertexAttributeDescriptor[] _attributes; readonly VertexField[] _fields; readonly int[] _strides; readonly SubMeshDescriptor[] _subs;
        Transform[] _bones; Matrix4x4[] _bind;
        readonly byte[][] _streams; byte[] _rawIndices; readonly bool _wideSource; readonly int _sourceCount;
        int _waiting;

        // Worker data.
        VertexData _v; VertexField _position, _normal, _tangent, _uv; bool _textured;
        Vector3[] _local, _world; BoneWeight[] _w;
        /// <summary>The parts of the original, and one more for metal that lost its paint.</summary>
        List<int>[] _tris; readonly List<int> _soot = new List<int>(), _wall = new List<int>();
        Matrix4x4[] _pose, _inverse; bool[] _hasInverse; bool _worldValid;
        /// <summary>Bounds of every run of 64 triangles, so a hit only looks at the triangles near it. Removed triangles stay in the list, folded to a point.</summary>
        struct Box { public float X0, Y0, Z0, X1, Y1, Z1; }
        const int Run = 192;
        List<Box>[] _boxes; int[] _gone;
        ushort[] _narrow = new ushort[0]; int[] _wide = new int[0]; bool _useWide; int _indexCount; int[] _starts, _counts;

        // Main thread data.
        Mesh _mesh; int _vertexRoom, _indexRoom; bool _roomWide, _extraShown;
        const MeshUpdateFlags Quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;

        // ---- main: reading the original

        public DamagedMesh(Renderer r)
        {
            Renderer = r; Net = UnitParts.IsNet(r);
            _skin = r as SkinnedMeshRenderer; _filter = _skin ? null : r.GetComponent<MeshFilter>();
            var m = _skin ? _skin.sharedMesh : _filter ? _filter.sharedMesh : null;
            if (!m) { _state = State.Failed; return; }
            _name = m.name; _bounds = m.bounds; _sourceCount = m.vertexCount; _wideSource = m.indexFormat == IndexFormat.UInt32;
            _attributes = m.GetVertexAttributes(); _fields = new VertexField[_attributes.Length];
            for (int i = 0; i < _fields.Length; i++) { var a = _attributes[i]; _fields[i] = new VertexField((int)a.attribute, (int)a.format, a.dimension, a.stream, m.GetVertexAttributeOffset(a.attribute)); }
            _subs = new SubMeshDescriptor[m.subMeshCount];
            for (int i = 0; i < _subs.Length; i++) { _subs[i] = m.GetSubMesh(i); if (_subs[i].topology != MeshTopology.Triangles) { _state = State.Failed; return; } }
            var mats = r.sharedMaterials; for (int i = 0; i < _subs.Length && i < 31; i++) { var own = mats.Length > 0 ? mats[Math.Min(i, mats.Length - 1)] : null; if (own && Gear.HasCanvas(own.name)) _canvas |= 1u << i; }
            if (_skin && _skin.bones.Length > 0 && m.bindposes.Length > 0) { _bones = _skin.bones; _bind = m.bindposes; }
            _streams = new byte[m.vertexBufferCount][]; _strides = new int[_streams.Length];
            _waiting = _streams.Length + 1;
            for (int i = 0; i < _streams.Length; i++) { int k = i; _strides[i] = m.GetVertexBufferStride(i); Request(m.GetVertexBuffer(i), d => _streams[k] = d); }
            Request(m.GetIndexBuffer(), d => _rawIndices = d);
        }

        /// <summary>Asks the graphics card for a buffer. The answer comes some frames later, so the game never waits for it.</summary>
        void Request(GraphicsBuffer buffer, Action<byte[]> store)
        {
            if (!SystemInfo.supportsAsyncGPUReadback)
            {
                var d = new byte[buffer.count * buffer.stride]; buffer.GetData(d); buffer.Dispose(); store(d); Arrived(true);
                return;
            }
            AsyncGPUReadback.Request(buffer, q =>
            {
                bool ok = false;
                try { if (!q.hasError) { store(q.GetData<byte>().ToArray()); ok = true; } }
                catch (Exception e) { Plugin.Report("reading mesh " + _name, e); }
                finally { buffer.Dispose(); Arrived(ok); }
            });
        }

        void Arrived(bool ok)
        {
            _waiting--;
            if (!ok && _state != State.Failed) { _state = State.Failed; Plugin.Log("could not read mesh " + _name); }
            else if (_waiting == 0 && _state == State.Loading) { _state = State.Loaded; Plugin.Log($"read mesh {Name}: {_sourceCount} vertices, {_subs.Length} parts, {(_bones == null ? "rigid" : _bones.Length + " bones")}"); }
        }

        /// <summary>main: records where hull, turret and bones are now; the worker cannot ask the game.</summary>
        public void Snapshot()
        {
            if (_pose == null) { int n = _bones == null ? 1 : _bones.Length; _pose = new Matrix4x4[n]; _inverse = new Matrix4x4[n]; _hasInverse = new bool[n]; }
            Centre = Renderer.bounds.center;
            var own = Renderer.transform.localToWorldMatrix;
            if (_bones == null) _pose[0] = own;
            else for (int i = 0; i < _pose.Length; i++) _pose[i] = _bones[i] && i < _bind.Length ? _bones[i].localToWorldMatrix * _bind[i] : own;
            Array.Clear(_hasInverse, 0, _hasInverse.Length); _worldValid = false;
        }

        // ---- worker

        void Parse()
        {
            _v = new VertexData(_fields, _strides, _streams, _sourceCount);
            if (!_v.Find(VertexData.Position, out _position) || !_v.Find(VertexData.Normal, out _normal)) throw new InvalidOperationException("mesh has no normals");
            // Texture positions that can only lie between 0 and 1 cannot repeat a picture.
            _textured = _v.Find(VertexData.Tangent, out _tangent) & _v.Find(VertexData.TexCoord, out _uv) && _uv.Format <= 1;
            _local = new Vector3[_v.Count + _v.Count / 4 + 256];
            for (int i = 0; i < _v.Count; i++) _local[i] = ArmorState.U(_v.GetV(_position, i));
            if (_bones != null)
            {
                if (!_v.Find(VertexData.BlendIndices, out var bi)) throw new InvalidOperationException("mesh has no bone indices");
                bool weighted = _v.Find(VertexData.BlendWeight, out var bw);
                _w = new BoneWeight[_local.Length];
                for (int i = 0; i < _v.Count; i++)
                    _w[i] = new BoneWeight
                    {
                        boneIndex0 = (int)_v.Get(bi, i, 0), boneIndex1 = (int)_v.Get(bi, i, 1), boneIndex2 = (int)_v.Get(bi, i, 2), boneIndex3 = (int)_v.Get(bi, i, 3),
                        weight0 = weighted ? (float)_v.Get(bw, i, 0) : 1, weight1 = weighted ? (float)_v.Get(bw, i, 1) : 0, weight2 = weighted ? (float)_v.Get(bw, i, 2) : 0, weight3 = weighted ? (float)_v.Get(bw, i, 3) : 0
                    };
            }
            _tris = new List<int>[_subs.Length + 1]; _tris[_subs.Length] = new List<int>();
            for (int s = 0; s < _subs.Length; s++)
            {
                var d = _subs[s]; var t = _tris[s] = new List<int>(d.indexCount + d.indexCount / 4);
                for (int i = d.indexStart; i < d.indexStart + d.indexCount; i++)
                    t.Add(d.baseVertex + (_wideSource ? BitConverter.ToInt32(_rawIndices, i * 4) : BitConverter.ToUInt16(_rawIndices, i * 2)));
            }
            _rawIndices = null;
            _gone = new int[_tris.Length]; _boxes = new List<Box>[_tris.Length];
            for (int s = 0; s < _boxes.Length; s++) _boxes[s] = new List<Box>(_tris[s].Count / Run + 16);
            if (_bones != null)
            {
                var min = new Vector3[_bones.Length]; var max = new Vector3[_bones.Length];
                for (int b = 0; b < min.Length; b++) { min[b] = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); max[b] = -min[b]; }
                void Grow(int b, float weight, Vector3 p) { if (weight < 0.01f || (uint)b >= (uint)min.Length) return; min[b] = Vector3.Min(min[b], p); max[b] = Vector3.Max(max[b], p); }
                for (int i = 0; i < _v.Count; i++) { Grow(_w[i].boneIndex0, _w[i].weight0, _local[i]); Grow(_w[i].boneIndex1, _w[i].weight1, _local[i]); Grow(_w[i].boneIndex2, _w[i].weight2, _local[i]); Grow(_w[i].boneIndex3, _w[i].weight3, _local[i]); }
                _boneMax = max; _boneMin = min;
            }
            _state = State.Ready;
        }

        Vector3[] _boneMax; volatile Vector3[] _boneMin; Bounds _where; int _whereFrame = -1;

        /// <summary>
        /// main: where the model is now. For a model on bones Unity turns the box of the parked vehicle along with the hull: a gun that points
        /// sideways sticks far out of it.
        /// </summary>
        static readonly Dictionary<int, bool> _boned = new Dictionary<int, bool>();
        public static void Forget() => _boned.Clear();
        public static Bounds WhereIs(Renderer r, DamagedMesh mesh, Transform vehicle)
        {
            var b = r.bounds;
            if (!(r is SkinnedMeshRenderer s) || mesh != null && mesh._bones == null) return b;
            if (mesh?._boneMin == null)
            {
                // Not read yet: everywhere the turret could point.
                int id = r.GetInstanceID(); if (!_boned.TryGetValue(id, out bool boned)) _boned[id] = boned = s.bones.Length >= 2; // the list of bones is a new copy every time
                if (!boned) return b;
                Vector3 c = b.center - vehicle.position, e = b.extents; float far = Mathf.Sqrt((Mathf.Abs(c.x) + e.x) * (Mathf.Abs(c.x) + e.x) + (Mathf.Abs(c.z) + e.z) * (Mathf.Abs(c.z) + e.z));
                return new Bounds(new Vector3(vehicle.position.x, b.center.y, vehicle.position.z), new Vector3(far * 2, b.size.y + 1.5f, far * 2));
            }
            if (mesh._whereFrame == Time.frameCount) return mesh._where;
            var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); var hi = -lo; var min = mesh._boneMin; var max = mesh._boneMax;
            for (int i = 0; i < min.Length; i++)
            {
                if (min[i].x > max[i].x || !mesh._bones[i] || i >= mesh._bind.Length) continue;
                var m = mesh._bones[i].localToWorldMatrix * mesh._bind[i]; Vector3 c = m.MultiplyPoint3x4((min[i] + max[i]) * 0.5f), e = (max[i] - min[i]) * 0.5f;
                var h = new Vector3(Mathf.Abs(m.m00) * e.x + Mathf.Abs(m.m01) * e.y + Mathf.Abs(m.m02) * e.z, Mathf.Abs(m.m10) * e.x + Mathf.Abs(m.m11) * e.y + Mathf.Abs(m.m12) * e.z, Mathf.Abs(m.m20) * e.x + Mathf.Abs(m.m21) * e.y + Mathf.Abs(m.m22) * e.z);
                lo = Vector3.Min(lo, c - h); hi = Vector3.Max(hi, c + h);
            }
            if (lo.x > hi.x) return b;
            b.SetMinMax(lo, hi); mesh._where = b; mesh._whereFrame = Time.frameCount;
            return b;
        }

        /// <summary>worker: the mesh cannot be used after all; what is on screen stays as it is.</summary>
        public void GiveUp() { _state = State.Failed; Changed = false; }

        Vector3[] World()
        {
            if (_state == State.Loaded) Parse();
            if (_worldValid) return _world;
            if (_world == null || _world.Length < _local.Length) _world = new Vector3[_local.Length];
            int n = _v.Count;
            if (_bones == null) for (int i = 0; i < n; i++) Move(ref _pose[0], ref _local[i], ref _world[i]);
            else for (int i = 0; i < n; i++)
                {
                    if (_w[i].weight0 > 0.999f) { Move(ref _pose[_w[i].boneIndex0], ref _local[i], ref _world[i]); continue; }
                    var m = At(i); Move(ref m, ref _local[i], ref _world[i]);
                }
            _worldValid = true;
            for (int s = 0; s < _tris.Length; s++)
            {
                var t = _tris[s];
                if (_gone[s] * 12 > t.Count)
                {
                    int w = 0;
                    for (int i = 0; i < t.Count; i += 3) { if (t[i] == t[i + 1]) continue; if (w != i) { t[w] = t[i]; t[w + 1] = t[i + 1]; t[w + 2] = t[i + 2]; } w += 3; }
                    t.RemoveRange(w, t.Count - w); _gone[s] = 0;
                }
                Bound(s, 0);
            }
            return _world;
        }

        static void Move(ref Matrix4x4 m, ref Vector3 p, ref Vector3 r)
        {
            r.x = m.m00 * p.x + m.m01 * p.y + m.m02 * p.z + m.m03;
            r.y = m.m10 * p.x + m.m11 * p.y + m.m12 * p.z + m.m13;
            r.z = m.m20 * p.x + m.m21 * p.y + m.m22 * p.z + m.m23;
        }

        /// <summary>Works out the bounds of all runs from the one that holds index <paramref name="from"/>.</summary>
        void Bound(int s, int from)
        {
            var t = _tris[s]; var boxes = _boxes[s]; int run = from / Run;
            boxes.RemoveRange(run, boxes.Count - run);
            for (int a = run * Run; a < t.Count; a += Run)
            {
                var b = new Box { X0 = float.MaxValue, Y0 = float.MaxValue, Z0 = float.MaxValue, X1 = float.MinValue, Y1 = float.MinValue, Z1 = float.MinValue };
                for (int i = a, end = Math.Min(a + Run, t.Count); i < end; i++)
                {
                    if (i % 3 == 0 && t[i] == t[i + 1]) { i += 2; continue; }
                    ref var p = ref _world[t[i]];
                    if (p.x < b.X0) b.X0 = p.x; if (p.x > b.X1) b.X1 = p.x;
                    if (p.y < b.Y0) b.Y0 = p.y; if (p.y > b.Y1) b.Y1 = p.y;
                    if (p.z < b.Z0) b.Z0 = p.z; if (p.z > b.Z1) b.Z1 = p.z;
                }
                boxes.Add(b);
            }
        }

        static bool Slab(float o, float d, float low, float high, ref float t0, ref float t1)
        {
            if (d < 1e-7f && d > -1e-7f) return o >= low && o <= high;
            float a = (low - o) / d, b = (high - o) / d;
            if (a > b) { float x = a; a = b; b = x; }
            if (a > t0) t0 = a; if (b < t1) t1 = b;
            return t0 <= t1 + 1e-4f;
        }

        Matrix4x4 At(int v)
        {
            if (_bones == null) return _pose[0];
            var w = _w[v];
            if (w.weight0 > 0.999f) return _pose[w.boneIndex0];
            var m = new Matrix4x4();
            Mix(ref m, w.boneIndex0, w.weight0); Mix(ref m, w.boneIndex1, w.weight1); Mix(ref m, w.boneIndex2, w.weight2); Mix(ref m, w.boneIndex3, w.weight3);
            return m;
        }

        void Mix(ref Matrix4x4 m, int bone, float w)
        {
            if (w <= 0) return;
            var b = _pose[bone];
            m.m00 += b.m00 * w; m.m01 += b.m01 * w; m.m02 += b.m02 * w; m.m03 += b.m03 * w; m.m10 += b.m10 * w; m.m11 += b.m11 * w; m.m12 += b.m12 * w; m.m13 += b.m13 * w;
            m.m20 += b.m20 * w; m.m21 += b.m21 * w; m.m22 += b.m22 * w; m.m23 += b.m23 * w; m.m33 = 1;
        }

        Matrix4x4 Inverse(int v)
        {
            int bone = _bones == null ? 0 : _w[v].boneIndex0;
            if (_bones != null && _w[v].weight0 <= 0.999f) return At(v).inverse;
            if (!_hasInverse[bone]) { _inverse[bone] = _pose[bone].inverse; _hasInverse[bone] = true; }
            return _inverse[bone];
        }

        /// <summary>worker: distance along the ray to the first triangle that faces it (or, for <paramref name="back"/>, faces away), or -1. <paramref name="parts"/> says which materials count.</summary>
        public float Surface(Ray ray, float max, bool back = false, uint parts = uint.MaxValue)
        {
            var world = World();
            float best = -1; Vector3 dir = ray.direction, o = ray.origin;
            for (int s = 0; s < _tris.Length; s++)
            {
                if ((parts >> Math.Min(s, 31) & 1) == 0) continue;
                var t = _tris[s]; var boxes = _boxes[s];
                for (int i = 0; i < t.Count; i += 3)
                {
                    if (i % Run == 0)
                    {
                        var k = boxes[i / Run]; float t0 = 0, t1 = max;
                        if (!Slab(o.x, dir.x, k.X0, k.X1, ref t0, ref t1) || !Slab(o.y, dir.y, k.Y0, k.Y1, ref t0, ref t1) || !Slab(o.z, dir.z, k.Z0, k.Z1, ref t0, ref t1)) { i += Run - 3; continue; }
                    }
                    Vector3 p0 = world[t[i]], p1 = world[t[i + 1]], p2 = world[t[i + 2]];
                    float e1x = p1.x - p0.x, e1y = p1.y - p0.y, e1z = p1.z - p0.z, e2x = p2.x - p0.x, e2y = p2.y - p0.y, e2z = p2.z - p0.z;
                    float hx = dir.y * e2z - dir.z * e2y, hy = dir.z * e2x - dir.x * e2z, hz = dir.x * e2y - dir.y * e2x;
                    float det = e1x * hx + e1y * hy + e1z * hz;
                    if (back ? det > -1e-10f : det < 1e-10f) continue;
                    float f = 1 / det, sx = o.x - p0.x, sy = o.y - p0.y, sz = o.z - p0.z, u = f * (sx * hx + sy * hy + sz * hz);
                    if (u < 0 || u > 1) continue;
                    float qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x, v = f * (dir.x * qx + dir.y * qy + dir.z * qz);
                    if (v < 0 || u + v > 1) continue;
                    float d = f * (e2x * qx + e2y * qy + e2z * qz);
                    if (d >= 0 && d <= max && (best < 0 || d < best)) { best = d; _foundPart = s; _foundVertex = t[i]; FoundNormal = new Vector3(e1y * e2z - e1z * e2y, e1z * e2x - e1x * e2z, e1x * e2y - e1y * e2x); }
                }
            }
            return best;
        }

        /// <summary>What the last <see cref="Surface"/> found: the material and a corner of the triangle.</summary>
        int _foundPart, _foundVertex;
        /// <summary>Which way that triangle faces, any length.</summary>
        public Vector3 FoundNormal { get; private set; }

        // Shared by all meshes: there is one worker.
        static readonly List<V3> _p = new List<V3>(), _n = new List<V3>(), _before = new List<V3>(), _fv = new List<V3>(), _fn = new List<V3>();
        static readonly List<int> _global = new List<int>(), _from = new List<int>(), _ft = new List<int>(), _fw = new List<int>();
        static readonly Dictionary<int, int> _index = new Dictionary<int, int>();
        static readonly List<List<int>> _sub = new List<List<int>>();
        static readonly MeshEdit _edit = new MeshEdit();

        /// <summary>
        /// worker: lets <paramref name="change"/> work on the part of the mesh within <paramref name="radius"/>, in metres around
        /// <paramref name="centre"/>, and closes the hole with a cavity if one is asked for. Every triangle that touches the sphere takes part,
        /// so edges on its border stay closed. Returns whether a cavity was made.
        /// </summary>
        public bool Edit(Vector3 centre, float radius, Action<MeshEdit> change, Cavity? cavity = null, Func<int, bool> only = null)
        {
            var world = World();
            _p.Clear(); _n.Clear(); _before.Clear(); _global.Clear(); _index.Clear();
            while (_sub.Count < _tris.Length) _sub.Add(new List<int>());
            foreach (var x in _sub) x.Clear();
            float x0 = centre.x - radius, x1 = centre.x + radius, y0 = centre.y - radius, y1 = centre.y + radius, z0 = centre.z - radius, z1 = centre.z + radius;
            for (int s = 0; s < _tris.Length; s++)
            {
                // Triangles far away stay where they are; the others are taken out and come back at the end of the list.
                var t = _tris[s]; var mine = _sub[s]; var boxes = _boxes[s];
                for (int i = 0; i < t.Count; i += 3)
                {
                    if (i % Run == 0) { var k = boxes[i / Run]; if (k.X0 > x1 || k.X1 < x0 || k.Y0 > y1 || k.Y1 < y0 || k.Z0 > z1 || k.Z1 < z0) { i += Run - 3; continue; } }
                    int g0 = t[i], g1 = t[i + 1], g2 = t[i + 2];
                    if (g0 == g1 || only != null && !only(g0)) continue;
                    Vector3 a = world[g0], b = world[g1], c = world[g2];
                    if ((a.x < x0 && b.x < x0 && c.x < x0) || (a.x > x1 && b.x > x1 && c.x > x1) || (a.y < y0 && b.y < y0 && c.y < y0) || (a.y > y1 && b.y > y1 && c.y > y1) || (a.z < z0 && b.z < z0 && c.z < z0) || (a.z > z1 && b.z > z1 && c.z > z1))
                        continue;
                    mine.Add(Take(g0, centre)); mine.Add(Take(g1, centre)); mine.Add(Take(g2, centre));
                    t[i + 1] = t[i + 2] = g0; _gone[s]++;
                }
            }
            if (_p.Count == 0) return false;
            _before.AddRange(_p);
            var edit = _edit; edit.Begin(_p, _n, _sub); edit.BareMetal = _sub[_tris.Length - 1];
            change(edit);
            bool any = edit.Added.Count > 0 || edit.Moved.Count > 0 || edit.RemovedTriangles > 0, made = false;
            foreach (var (la, lb) in edit.Added)
            {
                _before.Add((_before[la] + _before[lb]) * 0.5);
                int a = _global[la], b = _global[lb], g = _v.Middle(a, b);
                Room(); _global.Add(g);
                Follow(g, a);
                _world[g] = (_world[a] + _world[b]) * 0.5f;
                if (_bones == null || _w[a].Equals(_w[b])) _local[g] = (_local[a] + _local[b]) * 0.5f;
                else { _local[g] = Inverse(g).MultiplyPoint3x4(_world[g]); _v.SetV(_position, g, ArmorState.V(_local[g])); }
            }
            Added += edit.Added.Count;
            edit.UpdateNormals(_before);
            foreach (int i in edit.Moved) Place(_global[i], ArmorState.U(_p[i]) + centre, _n[i]);
            if (Rubber) Dull(edit); else if (_textured) Bare(edit, centre);
            for (int s = 0; s < _tris.Length; s++)
            {
                int from = _tris[s].Count;
                foreach (int i in _sub[s]) _tris[s].Add(_global[i]);
                if (_tris[s].Count > from) Bound(s, from);
            }
            if (cavity is Cavity h && edit.Rim.Count > 2) made = AddCavity(edit, centre, h);
            if (any) Changed = true;
            return made;
        }

        /// <summary>
        /// Metal that just lost its paint gets vertices of its own, with the picture of torn metal laid over it along the path of the round. The
        /// picture on the paint next to it stays where it was.
        /// </summary>
        void Bare(MeshEdit edit, Vector3 centre)
        {
            var t = _sub[_tris.Length - 1];
            if (edit.BareFrom >= t.Count) return;
            _index.Clear(); Shift(centre, out double su, out double sv);
            for (int i = edit.BareFrom; i < t.Count; i++)
            {
                int l = t[i];
                if (!_index.TryGetValue(l, out int own))
                {
                    int a = _global[l], g = _v.Copy(a);
                    Room(); Follow(g, a); _local[g] = _local[a]; _world[g] = _world[a];
                    _index[l] = own = _global.Count; _global.Add(g);
                    Lay(g, _n[l], edit.AlongPath, V3.Dot(_p[l], edit.AlongPath) / TornMetal.TileM + su, V3.Dot(_p[l], edit.AcrossPath) / TornMetal.TileM + sv, -1);
                }
                t[i] = own;
            }
        }

        /// <summary>The next change is to rubber: no metal comes to light there, the inside is dull black.</summary>
        public bool Rubber;

        void Dull(MeshEdit edit)
        {
            var t = _sub[_tris.Length - 1]; if (edit.BareFrom >= t.Count) return;
            for (int i = edit.BareFrom; i < t.Count; i++) _soot.Add(_global[t[i]]);
            t.RemoveRange(edit.BareFrom, t.Count - edit.BareFrom); Changed = true;
        }

        /// <summary>Another part of the picture for every hit.</summary>
        static void Shift(Vector3 centre, out double u, out double v) { u = centre.x * 7.3 + centre.y * 3.1; v = centre.z * 5.7 - centre.y * 4.3; u -= Math.Floor(u); v -= Math.Floor(v); }

        void Lay(int g, V3 normal, V3 along, double u, double v, double hand)
        {
            _v.Set(_uv, g, 0, u); _v.Set(_uv, g, 1, v);
            _v.SetDirection(_tangent, g, ArmorState.V(Inverse(g).MultiplyVector(ArmorState.U((along - normal * V3.Dot(along, normal)).Unit)))); _v.Set(_tangent, g, 3, hand);
        }

        int Take(int g, Vector3 centre)
        {
            if (_index.TryGetValue(g, out int l)) return l;
            _index[g] = l = _p.Count; _global.Add(g);
            _p.Add(ArmorState.V(_world[g] - centre)); _n.Add(ArmorState.V(At(g).MultiplyVector(ArmorState.U(_v.GetV(_normal, g)))).Unit);
            return l;
        }

        void Place(int g, Vector3 world, V3 normal)
        {
            var inv = Inverse(g);
            _world[g] = world; _local[g] = inv.MultiplyPoint3x4(world);
            _v.SetV(_position, g, ArmorState.V(_local[g])); _v.SetDirection(_normal, g, ArmorState.V(inv.MultiplyVector(ArmorState.U(normal))));
        }

        /// <summary>Keeps the lists beside the vertex buffer as long as the buffer itself.</summary>
        void Room()
        {
            if (_v.Count <= _local.Length) return;
            int n = _v.Count + _v.Count / 4 + 256;
            Array.Resize(ref _local, n); Array.Resize(ref _world, n); if (_w != null) Array.Resize(ref _w, n); if (_item != null) Array.Resize(ref _item, n);
        }

        /// <summary>
        /// The vehicles are hollow shells without an inside. A burnt funnel that starts on the torn edge keeps you from looking straight through.
        /// It belongs to the mesh itself, on the same bones as the edge, so it costs one draw call per vehicle part however many holes there are.
        /// </summary>
        /// <summary>
        /// Depth at which the burnt inside of a large hole stays inside. A hole over an edge has skin on more than one side, and a funnel straight
        /// down would come out again below it, or above a sloping deck. The bottom has to be in sight from nearly the whole edge of the hole.
        /// Returns false where there is no inside at all, such as below a turret of which the blast only took the edge.
        /// </summary>
        bool Fit(MeshEdit edit, Vector3 centre, ref Cavity h)
        {
            var into = h.Into.normalized; float low = 0; int n = edit.Rim.Count, step = Math.Max(1, n / 16);
            foreach (var (a, b) in edit.Rim) low = Math.Max(low, Vector3.Dot(ArmorState.U(_p[a]), into));
            float deep = low + h.Depth;
            for (int tries = 0; tries < 7; tries++, deep *= 0.62f)
            {
                var bottom = centre + into * deep; int seen = 0, behind = 0; if (!Inside(bottom, into)) continue;
                for (int i = 0; i < n; i += step)
                {
                    var from = ArmorState.U(_p[edit.Rim[i].Item1]) + centre; var way = bottom - from; float far = way.magnitude; if (far < 0.06f) continue;
                    way /= far; seen++; if (Surface(new Ray(from + way * 0.025f, way), far - 0.025f, true) >= 0) behind++;
                }
                if (behind * 8 <= seen || deep < 0.05f) { h.Depth = deep - low; return true; }
            }
            return false;
        }

        /// <summary>Whether this point can be within the skin: around it you do not mostly see the outside of plates. Many models have no floor or back.</summary>
        bool Inside(Vector3 at, Vector3 into)
        {
            var u = Vector3.Cross(into, Math.Abs(into.y) < 0.9f ? Vector3.up : Vector3.forward).normalized; var v = Vector3.Cross(into, u); int score = 0;
            foreach (var way in new[] { into, -into, u, -u, v, -v })
            {
                var ray = new Ray(at, way); float back = Surface(ray, 4, true), front = Surface(ray, back < 0 ? 4 : back);
                if (front >= 0) score--; else if (back >= 0) score++;
            }
            return score >= 0;
        }

        bool AddCavity(MeshEdit edit, Vector3 centre, Cavity h)        {
            if (_soot.Count > 400000) return false;
            Swallow(_soot, centre, h); Swallow(_wall, centre, h);
            if (h.HoleRadius > 0.05f && !Fit(edit, centre, ref h)) return false;
            _fv.Clear(); _fn.Clear(); _from.Clear(); _ft.Clear(); _fw.Clear();
            if (!edit.Funnel(default, ArmorState.V(h.Into), h.Depth, h.HoleRadius < 0.015f, _fv, _fn, _from, _ft, h.Wall, _fw)) return false;
            int first = _v.Count;
            for (int i = 0; i < _fv.Count; i++)
            {
                int a = _global[_from[i]], g = _v.Copy(a);
                Room(); Follow(g, a);
                Place(g, ArmorState.U(_fv[i]) + centre, _fn[i]);
                // Around the hole and into the plate; four vertices at a time are the two levels of the cut face.
                if (_textured && h.Wall > 0) Lay(g, _fn[i], ArmorState.V(h.Into), V3.Dot(_fv[i], ArmorState.V(h.Into)) / TornMetal.TileM, Math.Atan2(V3.Dot(_fv[i], edit.AcrossPath), V3.Dot(_fv[i], edit.AlongPath)) * h.HoleRadius / TornMetal.TileM, 1);
            }
            foreach (int i in _ft) _soot.Add(first + i);
            foreach (int i in _fw) _wall.Add(first + i);
            return true;
        }

        /// <summary>What older, smaller holes left inside a new one goes.</summary>
        void Swallow(List<int> t, Vector3 centre, Cavity h)
        {
            int w = 0; float r2 = h.HoleRadius * h.HoleRadius * 0.7f;
            for (int i = 0; i < t.Count; i += 3)
            {
                var rel = (_world[t[i]] + _world[t[i + 1]] + _world[t[i + 2]]) / 3 - centre; float along = Vector3.Dot(rel, h.Into);
                if (along > -0.1f && along < h.Depth && (rel - h.Into * along).sqrMagnitude < r2) continue;
                if (w != i) { t[w] = t[i]; t[w + 1] = t[i + 1]; t[w + 2] = t[i + 2]; }
                w += 3;
            }
            t.RemoveRange(w, t.Count - w);
        }

        /// <summary>worker: writes the triangles in the form the graphics card wants, last step before <see cref="Upload"/>.</summary>
        public void Finish()
        {
            int total = _soot.Count + _wall.Count; foreach (var t in _tris) total += t.Count;
            _useWide = _v.Count > 65535; _indexCount = 0;
            if (_useWide) { if (_wide.Length < total) _wide = new int[total + total / 4]; } else if (_narrow.Length < total) _narrow = new ushort[total + total / 4];
            _starts = _starts ?? new int[_tris.Length + 1]; _counts = _counts ?? new int[_tris.Length + 1];
            for (int s = 0; s <= _tris.Length; s++)
            {
                _starts[s] = _indexCount;
                Write(s < _tris.Length ? _tris[s] : _soot);
                if (s == _tris.Length - 1) Write(_wall);
                _counts[s] = _indexCount - _starts[s];
            }
        }

        void Write(List<int> t)
        {
            for (int i = 0; i < t.Count; i++)
            {
                int g = t[i];
                if (i % 3 == 0 && g == t[i + 1]) { i += 2; continue; }
                if ((uint)g >= (uint)_v.Count) throw new InvalidOperationException("index outside the mesh");
                if (_useWide) _wide[_indexCount++] = g; else _narrow[_indexCount++] = (ushort)g;
            }
        }

        // ---- main: showing the result

        public void Upload()
        {
            Changed = false;
            if (!Renderer || _state != State.Ready) return;
            bool first = !_mesh;
            if (first) _mesh = MeshDamage.Keep(new Mesh { name = _name + " (damaged)" });
            // A new buffer is filled to the end: what is left unwritten holds garbage, and Unity counts that in when it works out the size of the
            // mesh. The part then lies "outside the view" and is not drawn at all.
            int send = _v.Count;
            if (send > _vertexRoom) { send = _vertexRoom = _v.Room; _mesh.SetVertexBufferParams(_vertexRoom, _attributes); }
            for (int s = 0; s < _strides.Length; s++) _mesh.SetVertexBufferData(_v.Streams[s], 0, 0, send * _strides[s], s, Quiet);
            if (_indexCount > _indexRoom || _roomWide != _useWide) { _indexRoom = _indexCount + _indexCount / 4 + 256; _roomWide = _useWide; _mesh.SetIndexBufferParams(_indexRoom, _useWide ? IndexFormat.UInt32 : IndexFormat.UInt16); }
            if (_useWide) _mesh.SetIndexBufferData(_wide, 0, 0, _indexCount, Quiet); else _mesh.SetIndexBufferData(_narrow, 0, 0, _indexCount, Quiet);

            // A renderer with more materials than parts draws the last part again with each extra one; bare metal and soot come after those.
            int own = _subs.Length;
            var mats = !_extraShown && (_soot.Count > 0 || _counts[own] > 0) ? Renderer.sharedMaterials : null;
            if (mats != null)
            {
                _slots = Math.Max(own, mats.Length);
                var all = new Material[_slots + 2]; Array.Copy(mats, all, mats.Length);
                for (int i = mats.Length; i < all.Length; i++) all[i] = MeshDamage.Soot();
                all[_slots] = MeshDamage.Metal(Aluminium);
                _drawn = Math.Min(own, mats.Length); _extraShown = true;
                mats = all;
            }
            int parts = _extraShown ? _slots + 2 : own;
            if (_table == null || _table.Length != parts) _table = new SubMeshDescriptor[parts];
            for (int i = 0; i < parts; i++)
            {
                int k = _extraShown && i >= _slots ? own + i - _slots : Math.Min(i, own - 1);
                bool hidden = _extraShown && i < own && i >= _drawn;
                _table[i] = new SubMeshDescriptor(_starts[k], hidden ? 0 : _counts[k]) { bounds = _bounds, firstVertex = 0, vertexCount = _v.Count };
            }
            // One by one, each part tells whatever draws the mesh that it changed, and now and then Unity waits up to 14 ms for the drawing thread.
            // Setting the size below still tells them, once.
            _mesh.SetSubMeshes(_table, Quiet | MeshUpdateFlags.DontNotifyMeshUsers);
            // Changing the number of parts makes Unity forget the size it was given.
            _mesh.bounds = _bounds;
            if (first)
            {
                if (_bones != null) _mesh.bindposes = _bind;
                if (_skin && _skin.GetComponent("Cloth") is Component cloth) UnityEngine.Object.Destroy(cloth); // It keeps drawing the old shape over the new one.
                if (_skin) { var b = _skin.localBounds; _skin.sharedMesh = _mesh; _skin.localBounds = b; } else _filter.sharedMesh = _mesh;
            }
            if (_moreBones) { _moreBones = false; _mesh.bindposes = _bind; _skin.bones = _bones; }
            if (mats != null) Renderer.sharedMaterials = mats;
            if (_indexCount == 0) Renderer.enabled = false;
            if (Settings.Debug)
            {
                int before = 0, now = _counts[own]; foreach (var d in _subs) before += d.indexCount;
                for (int i = 0; i < own; i++) now += _counts[i];
                Plugin.Log($"  shown: {Name} {before / 3} > {now / 3} triangles, {_v.Count} vertices, parts {string.Join("/", _counts)}, materials {string.Join(";", System.Linq.Enumerable.Select(Renderer.sharedMaterials, x => x ? x.name : "none"))}, renderer {(Renderer.enabled ? "on" : "off")}{(Renderer.isPartOfStaticBatch ? " batched" : "")}");
                if (now < before * 0.6 && !_taken && _bounds.size.magnitude * Renderer.transform.lossyScale.magnitude > 1) Plugin.Log("  error: lost a large part of " + Name);
                if ((Renderer.bounds.center - Renderer.transform.position).magnitude > 30 || Renderer.bounds.size.magnitude > 60) Plugin.Log("  error: wrong size for " + Name + " " + Renderer.bounds);
            }
        }

        int _slots, _drawn; SubMeshDescriptor[] _table;
    }
}
