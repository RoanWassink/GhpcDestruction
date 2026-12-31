using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GHPC;
using GHPC.PhysicsHelpers;
using GhpcDestruction.Logic;
using UnityEngine;

namespace GhpcDestruction.Runtime
{
    /// <summary>
    /// Works dents, craters and holes into the visible meshes. The game's thread only notes where a hit was and later hands the finished mesh
    /// to the graphics card; finding the skin and bending it happens on a thread of its own, in batches. A hit shows a few frames late.
    /// </summary>
    static class MeshDamage
    {
        enum What { Dent, Shot, Breach, Gouge, Gear, Pass, Tube, Open, Wheel, Track }

        sealed class Job
        {
            public What What; public Component Plate; public Unit Unit; public Vector3 Point, Normal, Dir; // plate pose
            public float Radius, Depth, Through; public bool Cavity; public uint Seed;
            /// <summary>For a round: thickness of the plate, how deep the round came, and whether it was a jet.</summary>
            public float Plate_m, Deep; public bool Jet, Aluminium, Out, Splinter;
            /// <summary>The sticker the game puts on the same spot. It covers the moment until the real hole is on screen.</summary>
            public GameObject Mark; public Vector3 At; public int Frame;
            /// <summary>Loose gear within reach of an explosion or in the path of a round, or the gun whose tube gives way at this many metres.</summary>
            public List<GearPart> Targets; public float Tnt; public Gun Gun; public float TubeAt, Angle, Way; public bool Snap; public Transform UnitPose;
            /// <summary>For an explosion near gear: the middle and height of every item, seen from the vehicle. Known after a first round past the worker.</summary>
            public List<(Vector3 At, float High)> Spots; public Cover Cover;
            public WheelPart Wheel; public WheelHarm Was; public WheelHit Hit; public bool Rubber; public TrackPart Track;
        }

        /// <summary>One renderer of a vehicle at the moment the batch was made.</summary>
        sealed class Body
        {
            public Renderer Renderer; public DamagedMesh Mesh; public Vector3 Min, Max;
            public bool Near(Vector3 p, float margin) => p.x > Min.x - margin && p.x < Max.x + margin && p.y > Min.y - margin && p.y < Max.y + margin && p.z > Min.z - margin && p.z < Max.z + margin;
        }

        /// <summary>A job in world space, with the bodies that may be touched. The worker needs nothing else from the game.</summary>
        sealed class Order { public Job J; public int Detail; public string Note; public bool Shown, Open, Looking; public Vector3 UnitAt; public Quaternion UnitTurned; public Vector3 Point, Normal, Dir; public readonly List<DamagedMesh> Skins = new List<DamagedMesh>(), Beside = new List<DamagedMesh>();
            public List<GearPart> Gear; public Cover Cover; public Tube Tube; public Vector3 Middle; public Quaternion Frame; public List<Piece> Off; public List<Puff> Puffs; public WheelWork Wheel; public TrackWork Track; public List<(int Wheel, int Rubber)> Bones; }

        sealed class Batch
        {
            public readonly List<Order> Orders = new List<Order>(); public readonly HashSet<DamagedMesh> Meshes = new HashSet<DamagedMesh>();
            public readonly List<Exception> Errors = new List<Exception>(); public int Done, Missed; public double Milliseconds;
            public volatile bool Finished;
        }

        static readonly List<Job> _jobs = new List<Job>();
        static readonly Dictionary<int, DamagedMesh> _meshes = new Dictionary<int, DamagedMesh>();
        static readonly List<UnityEngine.Object> _made = new List<UnityEngine.Object>();
        static readonly Dictionary<int, List<Body>> _bodies = new Dictionary<int, List<Body>>();
        static readonly Queue<DamagedMesh> _uploads = new Queue<DamagedMesh>();
        static readonly List<GameObject> _marks = new List<GameObject>();
        static Batch _batch;
        static uint _seed = 1;
        /// <summary>Vertices one round may add, so a glancing hit along many small parts does not use up the detail of the vehicle.</summary>
        const int MaxPerHole = 4000;
        const int MaxQueue = 200, MaxBatch = 24, MaxReadsPerFrame = 2;
        const double PlanBudgetMs = 0.4, UploadBudgetMs = 0.5;

        /// <summary>For the test bed: jobs done, jobs that found no surface, time on the game's thread, time of the worker.</summary>
        public static int Done, Missed, Uploads; public static double Milliseconds, Longest, WorkerMilliseconds;
        public static int Pending => _jobs.Count + _uploads.Count + (_batch != null ? 1 : 0) + Debris.Waiting;

        public static void Clear()
        {
            // A batch that is still running only touches its own data; nobody looks at the result any more.
            _batch = null;
            Debris.Clear(); Puffs.Clear(); _openings.Clear(); DamagedMesh.Forget(); _jobs.Clear(); _meshes.Clear(); _bodies.Clear(); _uploads.Clear(); _marks.Clear();
            foreach (var o in _made) if (o) UnityEngine.Object.Destroy(o);
            _made.Clear();
        }

        internal static T Keep<T>(T o) where T : UnityEngine.Object { _made.Add(o); return o; }

        public static void Dent(IArmor a, Vector3 point, Vector3 normal, float radius, float depth) => Add(What.Dent, a, point, normal, -normal, radius, depth * Settings.DentDepth, 0, false);

        public static void Breach(IArmor a, Vector3 point, Vector3 normal, float radius, float depth, float through, bool cavity) => Add(What.Breach, a, point, normal, -normal, radius, depth * Settings.DentDepth, through, cavity);

        /// <summary>
        /// A dart, shell body, jet or fragment that is big enough to see. <paramref name="los"/> is the plate along the path in metres and
        /// <paramref name="share"/> how much of it the round got through.
        /// </summary>
        public static void Shot(IArmor a, Vector3 point, Vector3 normal, Vector3 dir, float radius, bool through, float share, float los, bool jet, bool splinter = false)
        {
            if (radius < 0.0065f) return;
            // A hole wider than the tube it is in would take the whole tube away; that is up to the break.
            if (a.Unit is Unit owner && UnitParts.Of(owner).GunAt(a, point) is Gun gun) radius = Mathf.Min(radius, gun.CalibreMm * 0.0005f);
            dir = dir.normalized; float straight = Mathf.Abs(Vector3.Dot(dir, normal)), deep = through ? los : los * Mathf.Clamp01(share), plate = los * straight;
            // A dart that gets far into thick armour leaves the same hole as one that gets through, only with a bottom in it. Anything that comes
            // less deep digs an open crater, with metal walls you can see.
            bool hole = through || deep > radius * 5f;
            var j = Add(What.Shot, a, point, normal, dir, radius, hole ? 0f : Mathf.Clamp(deep * straight, radius * 0.35f, radius * 2.2f), hole ? 0.02f : 0f, hole && !BlastDamage.IsSheet(a, plate));
            if (j == null) return;
            j.Plate_m = plate; j.Out = through; j.Splinter = splinter; j.Deep = through ? 0f : deep; j.Jet = jet; j.Rubber = WheelDamage.IsRubber(a, point); j.Aluminium = ArmorState.KindOf(a) == ArmorKind.Aluminium;
        }

        public static void Gouge(IArmor a, Vector3 point, Vector3 normal, Vector3 dir, float radius)
        {
            var j = radius >= 0.004f ? Add(What.Gouge, a, point, normal, dir.normalized, radius, 0, 0, false) : null;
            if (j != null) j.Aluminium = ArmorState.KindOf(a) == ArmorKind.Aluminium;
        }

        /// <summary>An explosion at <paramref name="from"/> near this gear. The effective charge is in kg TNT.</summary>
        public static void Gear(Unit u, Vector3 from, float tnt, bool jet, List<GearPart> targets) => AddLoose(new Job { What = What.Gear, Tnt = tnt, Jet = jet, Targets = targets, Radius = 0 }, u, from, Vector3.up, Vector3.up);

        /// <summary>A round flew through this gear, or at least through the box around it, over the last <paramref name="way"/> metres before <paramref name="to"/>.</summary>
        public static void Pass(Unit u, Vector3 to, Vector3 dir, float way, float radius, float push, List<GearPart> targets) => AddLoose(new Job { What = What.Pass, Radius = radius, Depth = push, Way = way, Targets = targets }, u, to, -dir, dir);

        /// <summary>The tube of a gun bends, or breaks off.</summary>
        public static void Tube(Unit u, Gun gun, float at, Vector3 push, float angle, bool snap) => AddLoose(new Job { What = What.Tube, Gun = gun, TubeAt = at, Angle = angle, Snap = snap }, u, gun.Muzzle.position, push, push);

        /// <summary>A wheel is damaged or comes off.</summary>
        public static void Wheel(Unit u, WheelPart w, Vector3 from, WheelHarm was, WheelHit hit) => AddLoose(new Job { What = What.Wheel, Wheel = w, Was = was, Hit = hit }, u, from, Vector3.up, Vector3.up);

        /// <summary>A track breaks near this spot and loses this many metres.</summary>
        public static void Track(Unit u, TrackPart t, Vector3 near, float length, float speed) => AddLoose(new Job { What = What.Track, Track = t, Way = length, Depth = speed }, u, near, Vector3.up, Vector3.up);

        /// <summary>A lid of this size has come off: what is under it is in plain sight now.</summary>
        public static void Open(Unit u, Transform on, Vector3 at, float radius)
        {
            if (!_openings.TryGetValue(u.GetInstanceID(), out var list)) _openings[u.GetInstanceID()] = list = new List<(Transform, Vector3, float)>();
            list.Add((on, on.InverseTransformPoint(at), radius)); AddLoose(new Job { What = What.Open, Radius = radius }, u, at, Vector3.up, Vector3.up);
        }
        static readonly Dictionary<int, List<(Transform On, Vector3 At, float Radius)>> _openings = new Dictionary<int, List<(Transform, Vector3, float)>>();
        static bool InOpening(Unit u, Vector3 p)
        {
            if (_openings.Count == 0 || !_openings.TryGetValue(u.GetInstanceID(), out var list)) return false;
            foreach (var o in list) if (o.On && (o.On.TransformPoint(o.At) - p).sqrMagnitude < o.Radius * o.Radius) return true;
            return false;
        }

        /// <summary>Takes a mark of the game away.</summary>
        public static void Hide(GameObject mark) => _marks.Add(mark);

        static void AddLoose(Job j, Unit u, Vector3 point, Vector3 normal, Vector3 dir)
        {
            if (!Settings.Visuals || _jobs.Count >= MaxQueue) return;
            var inv = Quaternion.Inverse(u.transform.rotation); j.Plate = u; j.Unit = u; j.At = point; j.Frame = Time.frameCount; j.Seed = _seed = _seed * 1664525 + 1013904223;
            j.Point = inv * (point - u.transform.position); j.Normal = inv * normal; j.Dir = inv * dir; _jobs.Add(j);
        }

        /// <summary>The game has put its own mark on a hit; it goes once the hole is there.</summary>
        public static void Mark(GameObject mark, Vector3 at)
        {
            Job best = null; float near = 0.04f;
            for (int i = _jobs.Count - 1, n = 0; i >= 0 && n < 24; i--, n++)
            {
                var j = _jobs[i];
                if (j.Frame != Time.frameCount || j.Mark || j.What != What.Shot && j.What != What.Gouge) continue;
                float d = (j.At - at).sqrMagnitude; if (d < near) { near = d; best = j; }
            }
            if (best != null) best.Mark = mark;
        }

        static Job Add(What w, IArmor a, Vector3 point, Vector3 normal, Vector3 dir, float radius, float depth, float through, bool cavity)
        {
            if (!Settings.Visuals || _jobs.Count >= MaxQueue || !(a is Component c) || !(a.Unit is Unit u) || !u) return null;
            var inv = Quaternion.Inverse(c.transform.rotation);
            var j = new Job { At = point, Frame = Time.frameCount, What = w, Plate = c, Unit = u, Point = inv * (point - c.transform.position), Normal = inv * normal, Dir = inv * dir, Radius = radius, Depth = depth, Through = through, Cavity = cavity, Seed = _seed = _seed * 1664525 + 1013904223 };
            _jobs.Add(j);
            return j;
        }

        // ---- the game's thread

        public static void Tick()
        {
            if (_batch == null && _uploads.Count == 0 && _jobs.Count == 0 && !Debris.Busy || AarController.InAar) return;
            var t = System.Diagnostics.Stopwatch.StartNew();
            if (_batch != null)
            {
                if (!_batch.Finished) return;
                foreach (var m in _batch.Meshes) if (m.Changed) _uploads.Enqueue(m);
                foreach (var e in _batch.Errors) Plugin.Report("mesh damage", e);
                if (Settings.Debug) foreach (var o in _batch.Orders) Plugin.Log("  mesh: " + o.J.What + " r=" + o.J.Radius.ToString("0.000") + " " + (o.Note ?? "found no skin"));
                int again = 0;
                foreach (var o in _batch.Orders) { if (o.Shown && o.J.Mark) _marks.Add(o.J.Mark); if (o.Off != null) foreach (var p in o.Off) Debris.Add(p); if (o.Puffs != null) Blow(o); if (o.Looking) again++; }
                if (again > 0) { int at = 0; foreach (var o in _batch.Orders) if (o.Looking && o.J.Spots != null) _jobs.Insert(at++, o.J); }
                Done += _batch.Done; Missed += _batch.Missed; WorkerMilliseconds += _batch.Milliseconds;
                _batch = null;
            }
            // The worker gets nothing new until everything is on screen: both use the same buffers.
            while (_uploads.Count > 0 && t.Elapsed.TotalMilliseconds < UploadBudgetMs) { _uploads.Dequeue().Upload(); Uploads++; }
            if (_uploads.Count == 0 && _marks.Count > 0) { foreach (var m in _marks) if (m) m.SetActive(false); _marks.Clear(); }
            // What came off appears when the vehicle no longer shows it.
            if (_uploads.Count == 0) Debris.Tick(t, UploadBudgetMs);
            if (_uploads.Count == 0 && _jobs.Count > 0) Plan(t);
            Milliseconds += t.Elapsed.TotalMilliseconds;
            Longest = Math.Max(Longest, t.Elapsed.TotalMilliseconds);
        }

        /// <summary>Dust and shreds appear together with the hole. The vehicle drove on while that was worked out.</summary>
        static void Blow(Order o)
        {
            if (!o.J.Unit) return;
            var now = o.J.Unit.transform; var turn = now.rotation * Quaternion.Inverse(o.UnitTurned);
            for (int i = 0; i < o.Puffs.Count && i < 4; i++) { var p = o.Puffs[i]; p.At = now.position + turn * (p.At - o.UnitAt); p.Out = turn * p.Out; Puffs.Show(p); }
        }

        static readonly HashSet<int> _waiting = new HashSet<int>();

        /// <summary>
        /// Turns waiting jobs into a batch. When a mesh is still on its way from the graphics card, all later jobs on that vehicle wait too:
        /// the tear of a missile has to come before the small hole of its jet, or there is no skin left to tear.
        /// </summary>
        static void Plan(System.Diagnostics.Stopwatch t)
        {
            var batch = new Batch(); double until = t.Elapsed.TotalMilliseconds + PlanBudgetMs; int reads = 0;
            _bodies.Clear(); _waiting.Clear();
            int kept = 0;
            for (int i = 0; i < _jobs.Count; i++)
            {
                var j = _jobs[i];
                if (batch.Orders.Count >= MaxBatch || t.Elapsed.TotalMilliseconds >= until) { _jobs[kept++] = j; continue; }
                if (!j.Plate || !j.Unit) continue;
                if (j.What == What.Gear || j.What == What.Pass || j.What == What.Tube || j.What == What.Open || j.What == What.Wheel || j.What == What.Track)
                {
                    // Loose things do not hold up the damage to the vehicle itself while they are read.
                    var x = PlanLoose(j, ref reads, t, until);
                    if (x == null) { _jobs[kept++] = j; continue; }
                    foreach (var m in x.Skins) if (m != null && batch.Meshes.Add(m)) m.Snapshot();
                    batch.Orders.Add(x); continue;
                }
                int unit = j.Unit.GetInstanceID();
                if (_waiting.Contains(unit)) { _jobs[kept++] = j; continue; }
                var pose = j.Plate.transform;
                var o = new Order { J = j, Detail = Settings.MeshDetail, Point = pose.position + pose.rotation * j.Point, Normal = pose.rotation * j.Normal, Dir = pose.rotation * j.Dir }; o.Open = InOpening(j.Unit, o.Point);
                bool wide = j.What == What.Dent || j.What == What.Breach, wait = false;
                foreach (var b in BodiesOf(j.Unit))
                {
                    bool skin = b.Near(o.Point, Reach(j) * 0.5f);
                    if (!skin && !(wide && b.Near(o.Point, j.Radius * 0.7f + Reach(j)))) continue;
                    if (b.Mesh == null)
                    {
                        if (!_meshes.TryGetValue(b.Renderer.GetInstanceID(), out b.Mesh))
                        {
                            if (reads >= MaxReadsPerFrame) { wait = true; continue; }
                            reads++;
                            _meshes[b.Renderer.GetInstanceID()] = b.Mesh = new DamagedMesh(b.Renderer);
                        }
                    }
                    if (b.Mesh.Loading) { wait = true; continue; }
                    if (j.Aluminium) b.Mesh.Aluminium = true;
                    if (b.Mesh.Usable) (skin ? o.Skins : o.Beside).Add(b.Mesh);
                }
                if (wait) { _waiting.Add(unit); _jobs[kept++] = j; continue; }
                foreach (var m in o.Skins) if (batch.Meshes.Add(m)) m.Snapshot();
                foreach (var m in o.Beside) if (batch.Meshes.Add(m)) m.Snapshot();
                batch.Orders.Add(o);
            }
            _jobs.RemoveRange(kept, _jobs.Count - kept);
            if (batch.Orders.Count == 0) return;
            _batch = batch;
            Give(batch);
        }

        /// <summary>The mesh of a renderer, or null while it still has to come from the graphics card.</summary>
        static bool Ready(Renderer r, ref int reads, out DamagedMesh mesh)
        {
            if (_meshes.TryGetValue(r.GetInstanceID(), out mesh)) return !mesh.Loading;
            if (reads >= MaxReadsPerFrame) return false;
            reads++; _meshes[r.GetInstanceID()] = mesh = new DamagedMesh(r);
            return !mesh.Loading;
        }

        static Order PlanLoose(Job j, ref int reads, System.Diagnostics.Stopwatch t, double until)
        {
            var pose = j.Unit.transform; bool wait = false;
            var o = new Order { J = j, Detail = Settings.MeshDetail, Point = pose.position + pose.rotation * j.Point, Normal = pose.rotation * j.Normal, Dir = pose.rotation * j.Dir, Middle = j.Unit.Center ? j.Unit.Center.position : pose.position, Frame = pose.rotation, Off = new List<Piece>(), UnitAt = pose.position, UnitTurned = pose.rotation }; j.UnitPose = pose;
            if (j.What == What.Tube)
            {
                if (!j.Gun.Muzzle) { o.Note = "gun is gone"; return o; }
                o.Tube = j.Gun.Tube; o.Frame = Quaternion.LookRotation(j.Gun.Muzzle.forward, j.Gun.Muzzle.up);
                var parts = UnitParts.Of(j.Unit); var tip = j.Gun.Muzzle.position; var middle = tip - j.Gun.Muzzle.forward * (o.Tube.Length > j.TubeAt ? (float)(o.Tube.Length - j.TubeAt) * 0.5f : 0);
                foreach (var r in parts.Bodies.Concat(parts.Gear.Where(g => g.Kind != GearKind.Net).Select(g => g.Renderer)).Distinct())
                {
                    if (!UnitParts.Shown(r)) continue;
                    var box = BoundsOf(j.Unit, r); if (box.SqrDistance(middle) > 0.1f && box.SqrDistance(tip) > 0.1f) continue;
                    // A rigid model has no bones that tell what turns with the gun: it has to sit around the tube.
                    if (!(r is SkinnedMeshRenderer) && o.Tube.Off(ArmorState.V(r.bounds.center)) > 0.35) continue;
                    if (!Ready(r, ref reads, out var m)) { wait = true; continue; }
                    if (m.Usable) o.Skins.Add(m);
                }
                return wait ? null : o;
            }
            if (j.What == What.Wheel)
            {
                var w = j.Wheel; if (!w.Node || !w.Controller) { o.Note = "wheel is gone"; return o; }
                foreach (var r in w.Skins)
                {
                    if (!UnitParts.Shown(r)) continue;
                    if (!Ready(r, ref reads, out var m)) { wait = true; continue; }
                    if (m.Usable) o.Skins.Add(m);
                }
                if (wait) return null;
                o.Bones = new List<(int, int)>(); foreach (var m in o.Skins) o.Bones.Add((m.BoneOf(w.Node), w.Rubber ? m.AddBone(w.Node, w.Rubber) : -1));
                Vector3 side = w.Out, down = -w.Controller.transform.up;
                o.Wheel = new WheelWork { Hub = w.Node.position, From = o.Point, Was = j.Was, Now = j.Hit.Harm, Radius = w.Radius, Strength = (float)j.Hit.Strength, Speed = (float)j.Hit.Speed, Tyre = w.Tyre, Seed = j.Seed, Out = side, Down = down, Ahead = Vector3.Cross(side, down).normalized };
                o.Frame = Quaternion.LookRotation(o.Wheel.Ahead, -down);
                return o;
            }
            if (j.What == What.Track)
            {
                foreach (var r in j.Track.Models)
                {
                    if (!UnitParts.Shown(r)) continue;
                    if (!Ready(r, ref reads, out var m)) { wait = true; continue; }
                    if (m.Usable) o.Skins.Add(m);
                }
                if (wait) return null;
                // Under the wheels: there the track lies on the ground and stays where it is when it breaks.
                float at = Vector3.Dot(o.Point - pose.position, pose.forward), first = float.MaxValue, last = float.MinValue;
                foreach (var w in UnitParts.Of(j.Unit).Wheels) if (w.Left == j.Track.Left && w.Node) { float z = Vector3.Dot(w.Node.position - pose.position, pose.forward); first = Math.Min(first, z); last = Math.Max(last, z); }
                at = first > last ? 0 : Mathf.Clamp(at, first + 0.2f, last - 0.2f);
                o.Track = new TrackWork { Centre = pose.position + pose.forward * at, Out = pose.right * (j.Track.Left ? -1 : 1), Up = pose.up, Ahead = pose.forward, Length = j.Way, Speed = j.Depth, Seed = j.Seed };
                return o;
            }
            if (j.What == What.Open)
            {
                foreach (var m in _meshes.Values) if (m.Usable && m.Renderer && BoundsOf(j.Unit, m.Renderer).SqrDistance(o.Point) < 0.01f) o.Skins.Add(m);
                return o;
            }
            o.Gear = new List<GearPart>();
            foreach (var g in j.Targets)
            {
                if (!UnitParts.Shown(g.Renderer)) continue;
                if (!Ready(g.Renderer, ref reads, out var m)) { wait = true; continue; }
                if (m.Usable) { o.Skins.Add(m); o.Gear.Add(g); }
            }
            if (wait) return null;
            if (j.What == What.Gear)
            {
                if (j.Spots == null) { o.Looking = true; return o; }
                // The game has to switch armour on for this, which takes long for a whole vehicle. What does not fit goes on in the next frame.
                o.Cover = j.Cover = j.Cover ?? new Cover(); var done = j.Cover.Points;
                while (done.Count < j.Spots.Count)
                {
                    if (t.Elapsed.TotalMilliseconds >= until) return null;
                    var (at, high) = j.Spots[done.Count]; Look(o, pose.position + pose.rotation * at, high);
                }
            }
            return o;
        }

        static readonly int _plates = LayerMask.GetMask("Penetrable") | RaycastColliderUtils.RAYCAST_LAYER_MASK;
        /// <summary>
        /// Looks from the explosion to the middle of an item. A big explosion is no point but a ball of fire: what its upper half can see over the
        /// edge of the hull, or of which only the top sticks out, is half covered.
        /// </summary>
        static void Look(Order o, Vector3 at, float high)
        {
            float cover = 0;
            if (Hidden(o.Point, at)) cover = !Hidden(o.Point + Vector3.up * (float)Logic.Gear.BallM(o.J.Tnt), at) || high > 0.12f && !Hidden(o.Point, at + Vector3.up * (high * 0.4f)) ? 0.5f : 1f;
            o.Cover.Points.Add((at, cover));
        }

        /// <summary>
        /// Whether armour is in between. The game keeps armour switched off until one of its own searches comes near, so a plain ray of Unity
        /// finds a vehicle one time and misses it the next.
        /// </summary>
        static bool Hidden(Vector3 from, Vector3 at)
        {
            var way = (at - from).normalized; float far = (at - from).magnitude - 0.25f;
            for (int step = 0; step < 6 && far > 0.05f; step++)
            {
                if (!RaycastColliderUtils.Raycast(new Ray(from, way), out var hit, far, _plates)) return false;
                if (!BlastDamage.IsAir(hit.collider)) return true;
                from = hit.point + way * 0.01f; far -= hit.distance + 0.01f;
            }
            return false;
        }

        static void RunLoose(Order o)
        {
            var j = o.J; o.Note = ""; int i = 0;
            if (j.What == What.Open) foreach (var m in o.Skins) { int n = m.Open(o.Point, j.Radius); if (n > 0) o.Note += $"{m.Name} opened, {n} triangles, "; }
            else if (j.What == What.Wheel)
            {
                if (o.Wheel == null) return;
                foreach (var m in o.Skins) { var b = o.Bones[i++]; m.Wheel(o.Wheel, b.Wheel, b.Rubber, o.Frame, o.Detail, o.Off, ref o.Note); }
                OneOfEach(o.Off);
            }
            else if (j.What == What.Track)
            {
                foreach (var m in o.Skins) m.CutTrack(o.Track, o.Frame, o.Off, ref o.Note);
                OneOfEach(o.Off);
            }
            else if (j.What == What.Tube)
            {
                Piece longest = null; if (o.Skins.Count == 0) o.Note = "no model of the tube";
                foreach (var m in o.Skins)
                {
                    if (!j.Snap) { m.BendTube(o.Tube, j.TubeAt, o.Dir, j.Angle, o.Detail, ref o.Note); continue; }
                    var p = m.BreakTube(o.Tube, j.TubeAt, o.Frame, j.Seed, o.Detail, ref o.Note); if (p == null) continue;
                    p.MassKg = 200; p.Velocity = o.Dir * 2.2f + new Vector3(0, 0.8f, 0); p.Spin = 0.5f; o.Off.Add(p);
                    if (longest == null || p.Size.z > longest.Size.z) longest = p;
                }
            }
            else if (o.Looking)
            {
                var spots = new List<(Vector3 At, float High)>(); foreach (var m in o.Skins) { var g = o.Gear[i++]; m.Spots(g.Kind, g.Parts, spots); }
                var back = Quaternion.Inverse(o.UnitTurned); for (int k = 0; k < spots.Count; k++) spots[k] = (back * (spots[k].At - o.UnitAt), spots[k].High);
                j.Spots = spots; o.Note = spots.Count + " items to look at";
            }
            else foreach (var m in o.Skins)
            {
                var g = o.Gear[i++]; uint seed = j.Seed + (uint)i * 7919;
                if (j.What == What.Gear) m.Blast(o.Point, j.Tnt, j.Jet, g.Kind, g.Parts, o.Cover, o.Middle, o.Frame, seed, o.Detail / 3, o.Off, ref o.Note);
                else m.Pass(o.Point - o.Dir * j.Way, o.Point, j.Radius, g.Kind, g.Parts, j.Depth, o.Frame, seed, o.Off, o.Puffs = o.Puffs ?? new List<Puff>(), ref o.Note);
            }
            if (o.Cover != null) o.Note += $"in sight {o.Cover.Points.Count(x => x.Behind == 0)}, half {o.Cover.Points.Count(x => x.Behind == 0.5f)}, behind {o.Cover.Points.Count(x => x.Behind == 1)}";
            foreach (var p in o.Off) { p.Unit = j.UnitPose; p.UnitAt = o.UnitAt; p.UnitTurned = o.UnitTurned; }
            if (o.Note == "") o.Note = "nothing";
        }

        /// <summary>A vehicle that has a coarser model for far away loses the same wheel from both; only the best one falls.</summary>
        static void OneOfEach(List<Piece> all)
        {
            for (int i = all.Count - 1; i >= 0; i--)
                foreach (var b in all)
                {
                    var a = all[i]; if (a == b || a.Wheel != b.Wheel || a.Source == b.Source || (a.Centre - b.Centre).sqrMagnitude > 0.02f || Math.Abs(a.Size.y - b.Size.y) > b.Size.y * 0.25f || a.Count > b.Count) continue;
                    all.RemoveAt(i); break;
                }
        }

        public static Bounds BoundsOf(Unit u, Renderer r) { _meshes.TryGetValue(r.GetInstanceID(), out var m); return DamagedMesh.WhereIs(r, m, u.transform); }

        static List<Body> BodiesOf(Unit u)
        {
            int id = u.GetInstanceID();
            if (_bodies.TryGetValue(id, out var list)) return list;
            list = new List<Body>();
            foreach (var r in UnitParts.Of(u).Bodies)
            {
                if (!UnitParts.Shown(r)) continue;
                var b = BoundsOf(u, r); list.Add(new Body { Renderer = r, Min = b.min, Max = b.max });
            }
            return _bodies[id] = list;
        }

        /// <summary>A round also passes seats and boxes inside. Those may not mark the skin next to them, so for rounds the skin has to be close by.</summary>
        static float Reach(Job j) => j.What == What.Shot || j.What == What.Gouge ? 0.15f : 0.3f;

        static Material _steel, _aluminium;
        internal static Material Metal(bool aluminium)
        {
            ref var m = ref aluminium ? ref _aluminium : ref _steel;
            if (m) return m;
            m = new Material(Soot()) { name = "GhpcDestruction bare metal", color = aluminium ? new Color(0.72f, 0.72f, 0.71f, 1) : new Color(0.55f, 0.54f, 0.52f, 1) };
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.45f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.7f);
            if (!_colour) { var torn = new TornMetal(256); _colour = Picture(torn.Colour, torn.Size, false); _bump = Picture(torn.Normal, torn.Size, true); _gloss = Picture(torn.Gloss, torn.Size, true); }
            m.mainTexture = _colour;
            if (m.HasProperty("_BumpMap")) { m.SetTexture("_BumpMap", _bump); m.EnableKeyword("_NORMALMAP"); }
            if (m.HasProperty("_MetallicGlossMap")) { m.SetTexture("_MetallicGlossMap", _gloss); m.EnableKeyword("_METALLICGLOSSMAP"); if (m.HasProperty("_GlossMapScale")) m.SetFloat("_GlossMapScale", 1); }
            return m;
        }

        /// <summary>Makes the pictures while a mission loads, not at the first hit.</summary>
        public static void Prepare() { if (Settings.Visuals) { Metal(false); Metal(true); } }

        static Texture2D _colour, _bump, _gloss;
        static Texture2D Picture(byte[] pixels, int size, bool data)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, true, data) { name = "GhpcDestruction torn metal", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4, hideFlags = HideFlags.DontUnloadUnusedAsset };
            t.SetPixelData(pixels, 0); t.Apply(true, true);
            return t;
        }

        static Material _soot;
        internal static Material Soot()
        {
            if (_soot) return _soot;
            _soot = new Material(Shader.Find("Standard (FLIR)") ?? Shader.Find("Standard")) { name = "GhpcDestruction soot", color = new Color(0.018f, 0.016f, 0.014f, 1) };
            if (_soot.HasProperty("_Glossiness")) _soot.SetFloat("_Glossiness", 0.05f);
            if (_soot.HasProperty("_Metallic")) _soot.SetFloat("_Metallic", 0f);
            return _soot;
        }

        // ---- the worker

        static Thread _thread; static readonly Queue<Batch> _inbox = new Queue<Batch>();

        static void Give(Batch b)
        {
            lock (_inbox) { _inbox.Enqueue(b); Monitor.Pulse(_inbox); }
            if (_thread != null) return;
            _thread = new Thread(Work) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "GhpcDestruction meshes" };
            _thread.Start();
        }

        static void Work()
        {
            while (true)
            {
                Batch b;
                lock (_inbox) { while (_inbox.Count == 0) Monitor.Wait(_inbox); b = _inbox.Dequeue(); }
                var t = System.Diagnostics.Stopwatch.StartNew();
                foreach (var o in b.Orders)
                {
                    try { if (o.Off != null) { RunLoose(o); b.Done++; } else if (Run(o)) b.Done++; else b.Missed++; }
                    catch (Exception e) { b.Errors.Add(e); foreach (var m in o.Skins) m.GiveUp(); foreach (var m in o.Beside) m.GiveUp(); }
                }
                foreach (var m in b.Meshes) if (m.Changed) try { m.Finish(); } catch (Exception e) { b.Errors.Add(e); m.GiveUp(); }
                b.Milliseconds = t.Elapsed.TotalMilliseconds;
                b.Finished = true;
            }
        }

        static readonly List<(DamagedMesh M, float T)> _found = new List<(DamagedMesh, float)>();

        /// <summary>Finds the visible skin that belongs to a hit on the armour model. The two differ by some centimetres.</summary>
        static bool FindSkin(Order o, Vector3 normal, float reach, out Ray ray, out float first, float solid = 0)
        {
            _found.Clear(); first = float.MaxValue;
            ray = new Ray(o.Point + normal * reach, -normal);
            foreach (var m in o.Skins)
            {
                // Once the exact spot is known only a net may still hang further out.
                float skip = solid > 0 && !m.Net ? reach - solid : 0, t = m.Usable ? m.Surface(new Ray(ray.GetPoint(skip), ray.direction), (reach - skip) * 2) : -1;
                if (t < 0) continue;
                t += skip;
                _found.Add((m, t)); if (!m.Net) first = Math.Min(first, t);
            }
            if (first < float.MaxValue || o.J.What == What.Shot || o.J.What == What.Gouge) return first < float.MaxValue;
            // An older hole in the middle: the plate around it still tears or bends.
            Sides(normal, out var u, out var v);
            foreach (var m in o.Skins)
            {
                if (!m.Usable || m.Net) continue;
                float near = float.MaxValue;
                for (int i = 0; i < 6; i++) { float t = m.Surface(new Ray(ray.origin + Around(u, v, i) * (o.J.Radius * 0.6f), ray.direction), reach * 2); if (t >= 0) near = Math.Min(near, t); }
                if (near == float.MaxValue) continue;
                _found.RemoveAll(f => f.M == m); _found.Add((m, near)); first = Math.Min(first, near);
            }
            return first < float.MaxValue;
        }

        static void Sides(Vector3 normal, out Vector3 u, out Vector3 v) { u = Vector3.Cross(normal, Math.Abs(normal.y) < 0.9f ? new Vector3(0, 1, 0) : new Vector3(1, 0, 0)).normalized; v = Vector3.Cross(normal, u); }
        static Vector3 Around(Vector3 u, Vector3 v, int i) { double a = i * Math.PI / 3; return u * (float)Math.Cos(a) + v * (float)Math.Sin(a); }

        /// <summary>
        /// Which way the visible plate lies, where that differs from the armour: a hole cut at a slant through a flat deck gets straight sides with
        /// teeth. Only where the plate is flat over most of the hole; on an edge the armour knows best.
        /// </summary>
        static bool Facing(Order o, Ray ray, Vector3 normal, float first, out Vector3 flat)
        {
            flat = default; DamagedMesh skin = null;
            foreach (var (m, t) in _found) if (!m.Net && t == first) skin = m;
            if (skin == null || skin.Surface(ray, first + 0.01f) < 0) return false;
            var n = skin.FoundNormal.normalized; if (Vector3.Angle(n, normal) < 15) return false;
            Sides(n, out var u, out var v); var at = ray.GetPoint(first); float far = o.J.Radius; var p = new Vector3[6];
            for (int i = 0; i < 6; i++) { var from = at + n * far + Around(u, v, i) * (o.J.Radius * 0.6f); float t = skin.Surface(new Ray(from, -n), far * 2); if (t < 0) return false; p[i] = from - n * t; }
            var a = p[0] - p[3]; var b = p[1] - p[4]; var c = p[2] - p[5]; flat = (Vector3.Cross(a, b) + Vector3.Cross(b, c)).normalized; if (Vector3.Dot(flat, n) < 0) flat = -flat;
            var middle = (p[0] + p[1] + p[2] + p[3] + p[4] + p[5]) / 6;
            foreach (var x in p) if (Math.Abs(Vector3.Dot(x - middle, flat)) > o.J.Radius * 0.2f) return false;
            return Vector3.Dot(flat, normal) > -0.2f;
        }

        /// <summary>
        /// A dent or breach is wider than the line it was found with. Panels beside that line (a float under the hull side, the next skirt plate)
        /// bend along, around the same centre, or a gap would open between them.
        /// </summary>
        static void AddNeighbours(Order o, Ray ray, Vector3 normal, float first, float along)
        {
            Sides(normal, out var u, out var v);
            foreach (var list in new[] { o.Skins, o.Beside })
                foreach (var m in list)
                {
                    if (!m.Usable || _found.Exists(f => f.M == m)) continue;
                    for (int i = 0; i < 6; i++)
                    {
                        float t = m.Surface(new Ray(ray.origin + Around(u, v, i) * (o.J.Radius * 0.65f), ray.direction), first + along);
                        // In line with the plate that was hit; a turret above a dented deck keeps its shape.
                        if (t < 0 || t < first - Math.Max(0.05f, o.J.Radius * 0.2f)) continue;
                        _found.Add((m, first));
                        break;
                    }
                }
        }

        /// <summary>
        /// Whether you would look into the empty shell of the vehicle through a hole here. Behind a skirt you see the side of the hull instead.
        /// The name of the plate does not tell: the exhaust of a BMP-2 is part of the hull.
        /// </summary>
        static bool Hollow(Order o, Vector3 at, Vector3 into)
        {
            var ray = new Ray(at + into * 0.03f, into); float front = float.MaxValue, back = float.MaxValue;
            foreach (var list in new[] { o.Skins, o.Beside })
                foreach (var m in list)
                {
                    if (!m.Usable || m.Net) continue;
                    float f = m.Surface(ray, 3f), b = m.Surface(ray, 3f, true);
                    if (f >= 0) front = Math.Min(front, f); if (b >= 0) back = Math.Min(back, b);
                }
            return back < front;
        }

        /// <summary>How deep a cavity the size of the hole can go this way before it comes out of another plate.</summary>
        static float Room(DamagedMesh m, Vector3 at, Vector3 into, Vector3 normal, float radius)
        {
            float room = m.Surface(new Ray(at + into * 0.02f, into), 3f, true);
            if (room < 0) room = 3f;
            Sides(normal, out var u, out var v);
            for (int i = 0; i < 6 && radius > 0.05f; i++)
            {
                var ray = new Ray(at + Around(u, v, i) * (radius * 0.75f) + into * 0.02f, into);
                float b = m.Surface(ray, room, true), f = m.Surface(ray, room);
                // Meeting an outside first means this side of the hole is already past the edge of the plate.
                if (f >= 0 && (b < 0 || f < b)) continue;
                if (b >= 0) room = Math.Min(room, Math.Max(b, 0.05f));
            }
            return room;
        }

        /// <summary>
        /// Follows the path of a round to the skin that belongs to this plate. The layers inside the armour lie behind the same skin; the path then
        /// leads through the hole that is there already, so they do not make another one next to it. For <paramref name="exit"/> it looks back
        /// from behind the plate.
        /// </summary>
        static bool FindOnPath(Order o, Vector3 normal, bool exit, out Ray ray, out float first)
        {
            const float solid = 0.03f;
            var dir = exit ? -o.Dir : o.Dir; float straight = Math.Abs(Vector3.Dot(dir, normal)), far = Reach(o.J) / Math.Max(0.5f, straight), best = float.MaxValue; var hit = o.Point;
            foreach (var m in o.Skins)
            {
                if (!m.Usable || m.Net) continue;
                float t = 0;
                for (int i = 0; i < 8 && t < far * 2; i++, t += 0.004f)
                {
                    float d = m.Surface(new Ray(o.Point + dir * (t - far), dir), far * 2 - t);
                    if (d < 0) break;
                    t += d;
                    if (Math.Abs(t - far) >= best) continue;
                    // It has to lie the same way as the plate: no brackets or splash boards that stand on it.
                    var at = o.Point + dir * (t - far); float up = m.Surface(new Ray(at + normal * solid, -normal), solid * 2);
                    if (up < 0 || Math.Abs(up - solid) > 0.012f) continue;
                    best = Math.Abs(t - far); hit = at;
                }
            }
            ray = default; first = float.MaxValue;
            if (best == float.MaxValue) return false;
            o.Point = hit;
            return FindSkin(o, normal, Reach(o.J), out ray, out first, solid);
        }

        static bool Run(Order o)
        {
            var j = o.J; var normal = o.Normal; float reach = Reach(j); bool exit = false; Ray ray; float first;
            if (j.What == What.Shot)
            {
                // A round on its way out hits the plate from behind.
                if (!FindOnPath(o, normal, false, out ray, out first))
                {
                    if (!j.Out || !FindOnPath(o, -normal, true, out ray, out first)) return false;
                    normal = -normal; exit = true;
                }
            }
            else
            {
                if (!FindSkin(o, normal, reach, out ray, out first)) return false;
                if (j.What == What.Breach && Facing(o, ray, normal, first, out var flat))
                {
                    var at = o.Point; o.Point = ray.GetPoint(first);
                    if (FindSkin(o, flat, reach, out var other, out float nearest)) { o.Note += $"turned {Vector3.Angle(flat, normal):0} degrees, "; normal = flat; ray = other; first = nearest; }
                    else { o.Point = at; if (!FindSkin(o, normal, reach, out ray, out first)) return false; }
                }
            }
            // The outermost surface takes the hit; what lies just behind it (a lid, a bracket, the inner skin) is damaged along with it.
            float along = Math.Max(0.03f, j.What == What.Breach ? j.Radius * 0.6f : j.What == What.Dent ? j.Radius * 0.35f : 0.02f);
            if (j.What == What.Dent || j.What == What.Breach) AddNeighbours(o, ray, normal, first, along);
            // Deepest first: the burnt funnel belongs behind the last skin that is holed, or you look past it into the vehicle.
            _found.Sort((a, b) => b.T.CompareTo(a.T));
            // Small hits and splinters come in dozens; they leave detail for the hits that matter.
            float share = j.What == What.Dent || j.What == What.Breach ? 1 : j.Radius < 0.012f ? 0.6f : j.Splinter ? 0.8f : 1;
            if (share < 1) { o.Detail = (int)(o.Detail * share); if (_found.Exists(f => f.M.Added >= o.Detail)) { o.Note += "no detail left, "; return false; } }
            bool cavity = !o.Open && (j.Cavity || j.Through > 0 && Hollow(o, ray.GetPoint(first), -normal)); int detail = o.Detail;
            bool round = j.What == What.Shot || j.What == What.Gouge; Impact form = default;
            if (round) form = j.What == What.Gouge ? Impact.Groove(ArmorState.V(normal), ArmorState.V(o.Dir), j.Radius, j.Seed) : j.Through > 0 ? Impact.Hole(ArmorState.V(normal), ArmorState.V(o.Dir), j.Radius, exit, j.Plate_m, j.Jet, j.Seed) : Impact.Crater(ArmorState.V(normal), ArmorState.V(o.Dir), j.Radius, j.Depth, j.Seed);
            foreach (var (m, t) in _found) o.Note += $"{m.Name} at {t - reach:0.000}{(t > first + along ? " (too deep)" : "")}, ";

            foreach (var (m, t) in _found)
            {
                if (t > first + along) continue;
                // A camouflage net does not bend, it is torn away over a hole.
                if (m.Net && j.Through <= 0) continue;
                var at = ray.GetPoint(t);
                var into = Vector3.Dot(o.Dir, -normal) > 0.35f ? o.Dir.normalized : -normal;
                Cavity? hole = null;
                if (cavity && !m.Net)
                {
                    // How far it is to the opposite skin, seen from just inside.
                    float room = Room(m, at, into, normal, j.Radius);
                    // Little space, such as a hole beside the edge of a deck: turn towards the middle of the vehicle. A wide hole only when it must: a
                    // slanting inside comes up through the dented plate next to it.
                    if (room < (round ? Math.Max(0.12f, j.Radius) : 0.12f))
                    {
                        var middle = (m.Centre - at).normalized;
                        foreach (var way in new[] { -normal, (middle - normal).normalized, round ? middle : (middle * 0.5f - normal).normalized })
                        {
                            // Not too far sideways: the bottom of a wide hole would end up in the plate itself.
                            float r = Vector3.Dot(way, normal) < (round ? -0.1f : -0.65f) ? Room(m, at, way, normal, j.Radius) : 0;
                            if (r > room * 1.3f) { room = r; into = way; }
                        }
                    }
                    float deep = Math.Min(room * 0.6f, Math.Min(0.45f, Math.Max(0.05f, j.Radius * (round ? 5f : 1.6f))));
                    if (j.Deep > 0) deep = Math.Min(deep, Math.Max(0.03f, j.Deep));
                    // Thick plate shows its cut face first.
                    float wall = !round || j.Rubber || j.Plate_m < 0.008f ? 0 : Math.Min(deep * 0.6f, Math.Min(j.Plate_m, j.Radius * 1.5f));
                    if (!round) o.Note += $"[{m.Name}: room {room:0.00}, straight {-Vector3.Dot(into, normal):0.00}, deep {deep:0.00}] ";
                    if (deep > 0.04f) hole = new Cavity { Into = into, Depth = deep, HoleRadius = j.Radius, Wall = wall };
                }
                m.Rubber = j.Rubber;
                bool made = m.Edit(at, round ? (float)(form.ReachM * form.Stretch * 1.05) : j.Radius * 2.2f, edit =>
                {
                    V3 c = default, n = ArmorState.V(-normal);
                    if (m.Net) { edit.Cut(c, n, j.Radius * 1.3, 0.1, 0, j.Seed); return; }
                    if (round)
                    {
                        // Fine enough to see the edge; bullet holes with less, they come in dozens.
                        int cut = edit.Strike(c, form, j.Through, form.RadiusM < 0.015 ? Math.Max(0.005, form.RadiusM / 1.9) : form.RadiusM / 3.2, Math.Min(MaxPerHole, detail - m.Added));
                        o.Shown |= edit.Moved.Count > 0;
                        o.Note += $"[{m.Name}: size {form.RadiusM * 1000:0} mm x {form.Stretch:0.00}, {(exit ? "out" : "in")}, cut {cut}, rim {edit.Rim.Count}, moved {edit.Moved.Count}, bare {edit.BareMetal.Count / 3}, added {edit.Added.Count}, plate {j.Plate_m * 1000:0} mm, mark {(j.Mark != null)}{(edit.TooCoarse ? ", too coarse" : "")}] ";
                        return;
                    }
                    switch (j.What)
                    {
                        case What.Dent:
                            edit.Refine(c, j.Radius, Math.Max(0.025, j.Radius / 7), 5, detail - m.Added);
                            edit.Dent(c, n, j.Radius, j.Depth, j.Seed);
                            break;
                        case What.Breach:
                            edit.Refine(c, j.Radius * 2.0, Math.Max(0.02, j.Radius / 6), 12, detail - m.Added);
                            edit.Dent(c, n, j.Radius * 2.0, j.Depth * 0.6, j.Seed);
                            edit.Cut(c + n * (j.Depth * 0.5), n, j.Radius, j.Through + j.Depth, j.Radius * 0.35, j.Seed, Math.Max(j.Radius, Math.Max(0.02, j.Radius / 6) * 4.5));
                            if (edit.TooCoarse) o.Note += $"[{m.Name}: too coarse] ";
                            break;
                    }
                }, hole);
                if (made) cavity = false;
            }
            return true;
        }
    }
}
