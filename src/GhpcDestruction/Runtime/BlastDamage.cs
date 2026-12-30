using System.Collections.Generic;
using GHPC;
using GHPC.Effects;
using GHPC.PhysicsHelpers;
using GHPC.Vehicle;
using GHPC.Weapons;
using GHPC.World;
using GhpcDestruction.Logic;
using UnityEngine;

namespace GhpcDestruction.Runtime
{
    /// <summary>What an exploding shell, missile or bomb adds to the game's own overpressure and shock: broken plates and heavy fragments.</summary>
    static class BlastDamage
    {
        internal struct Contact { public LiveRound Round; public int RoundId, Frame; public IArmor Armor; public Vector3 Point, Normal; }
        internal static Contact LastContact;

        struct Seen { public IArmor Armor; public Vector3 Point, Normal; public float Distance, Cos; }
        static readonly Dictionary<int, Seen> _seen = new Dictionary<int, Seen>();
        const float MinTnt = 0.03f;
        /// <summary>Rounds in flight that are heavy fragments of the mod: spall for the game, but big enough to leave a mark.</summary>
        static readonly HashSet<int> _heavy = new HashSet<int>();
        public static bool IsHeavyFragment(LiveRound r) => r.IsSpall && _heavy.Count > 0 && _heavy.Contains(r.ID);
        public static void Clear() { _heavy.Clear(); _toThrow.Clear(); _sheets.Clear(); LastContact = default; }
        const int MaxFragmentsPerVehicle = 40, MaxBreachFragments = 60;

        struct Fragment { public LiveRound Parent; public int ParentId; public Vector3 From, Dir; public float Pen, Speed; }
        static readonly Queue<Fragment> _toThrow = new Queue<Fragment>();
        const int MaxWaiting = 600;

        public static void Explode(LiveRound round, bool shaped)
        {
            var info = round.Info;
            float tnt = info.TntEquivalentKg;
            if (tnt < MinTnt) return;
            var c = LastContact;
            bool contact = ReferenceEquals(c.Round, round) && c.RoundId == round.ID && c.Frame == Time.frameCount && c.Armor is Component cc && cc;
            Vector3 from = contact ? c.Point + c.Normal * 0.04f : round.transform.position - round.transform.forward * 0.1f;
            if (Settings.Breach) Plates(round, from, (float)Blast.EffectiveTnt(tnt, shaped), contact, c, info.DoScabEffect);
            GearDamage.Explode(from, (float)Blast.EffectiveTnt(tnt, shaped), shaped);
            if (Settings.Fragments && !shaped && !info.DoScabEffect) ThrowFragments(round, from, tnt, contact ? c.Armor.Unit as Unit : null);
        }

        static void Plates(LiveRound round, Vector3 from, float tnt, bool contact, Contact c, bool squash)
        {
            _seen.Clear();
            if (contact) _seen[((Component)c.Armor).GetInstanceID()] = new Seen { Armor = c.Armor, Point = c.Point, Normal = c.Normal, Distance = 0, Cos = 1 };
            float reach = (float)Blast.ReachM(tnt);
            int mask = ConstantsAndInfoManager.Instance.LiveRoundLayerMask;
            // Look around from the explosion: only what it can see is hit. Small charges matter in contact only.
            int rays = tnt < 0.3f ? 0 : tnt < 3 ? 48 : 96;
            for (int i = 0; i < rays; i++)
            {
                float y = 1 - 2 * (i + 0.5f) / rays, r = Mathf.Sqrt(1 - y * y), a = i * 2.399963f;
                var dir = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
                var p = from; float left = reach, gone = 0;
                for (int step = 0; step < 6 && left > 0.01f; step++)
                {
                    if (!RaycastColliderUtils.Raycast(new Ray(p, dir), out var hit, left, mask)) break;
                    gone += hit.distance; left -= hit.distance + 0.01f; p = hit.point + dir * 0.01f;
                    if (hit.collider.TryGetComponent<IArmor>(out var armor))
                    {
                        if (!ArmorState.IsPlate(armor)) break;
                        int id = ((Component)armor).GetInstanceID();
                        if (!_seen.TryGetValue(id, out var s) || gone < s.Distance) _seen[id] = new Seen { Armor = armor, Point = hit.point, Normal = hit.normal, Distance = gone, Cos = Mathf.Max(0, -Vector3.Dot(hit.normal, dir)) };
                        break;
                    }
                    if (!IsAir(hit.collider)) break;
                    gone += 0.01f;
                }
            }
            int budget = MaxBreachFragments;
            foreach (var s in _seen.Values)
            {
                float mm = ArmorState.NormalMm(s.Armor, s.Point, s.Normal);
                if (mm <= 0.5f) continue;
                if (s.Armor.IsEra)
                {
                    // Bricks do not need to be broken: a heavy blast close by sets them off or strips them.
                    if (!s.Armor.IsDetonated && tnt >= 1f && Blast.ContactBreachMm(tnt) * Blast.Falloff(s.Distance, tnt) > 12) s.Armor.Detonate();
                    continue;
                }
                var res = Blast.OnPlate(tnt, s.Distance, s.Cos, mm, squash, Settings.BreachPower);
                if (res.Effect == BlastEffect.None) continue;
                float phys = ArmorState.PhysicalLos(s.Armor, s.Point, s.Normal, -s.Normal);
                bool thin = IsSheet(s.Armor, phys);
                if (res.Effect == BlastEffect.Breach)
                {
                    if (Settings.ArmorWear) ArmorState.Add(s.Armor, s.Point, -s.Normal, (p, d) => new Wound(p, d, res.Radius, phys * 1.2 + 0.01, res.Radius * 1.6, res.Loss));
                    // A tube is no plate: it gets a hole if the charge went off on it, and otherwise bends or breaks as a whole.
                    if (!OnTube(s.Armor, s.Point)) _holes.Add(new Hole { At = s, Radius = Mathf.Min((float)res.Radius, HalfSize(s.Armor)), Depth = (float)res.Depth, Through = phys, Thin = thin });
                    else if (s.Distance < 0.25f) MeshDamage.Shot(s.Armor, s.Point, s.Normal, -s.Normal, (float)res.Radius, true, 1.2f, phys, false);
                    int n = Mathf.Min(budget, Mathf.RoundToInt(Blast.BreachFragments(tnt, res.Overmatch) * (thin ? 0.35f : 1f) * Mathf.Max(0.3f, Settings.FragmentAmount)));
                    budget -= n;
                    float pen = (float)Blast.BreachFragmentPenMm(tnt);
                    for (int i = 0; i < n; i++)
                        Throw(round, s.Point - s.Normal * (phys + 0.02f), Cone(-s.Normal, 38f), pen * Random.Range(0.25f, 1f), Random.Range(250f, 700f));
                    if (!thin) Vent(round, s, (float)Blast.VentedTnt(tnt, res.Radius, s.Distance));
                }
                else
                {
                    if (Settings.ArmorWear) ArmorState.Add(s.Armor, s.Point, -s.Normal, (p, d) => new Wound(p, d, 0, phys * 1.2 + 0.01, res.Radius, res.Loss));
                    if (!OnTube(s.Armor, s.Point)) MeshDamage.Dent(s.Armor, s.Point, s.Normal, (float)res.Radius, (float)res.Depth);
                }
                if (Settings.Debug) Plugin.Log($"{round.Info.Name} blast {tnt:0.00} kg at {s.Distance:0.00} m on {s.Armor.Name} {mm:0} mm: {res.Effect} r={res.Radius:0.00} over={res.Overmatch:0.00}");
            }
            ShowHoles();
        }

        struct Hole { public Seen At; public float Radius, Depth, Through; public bool Thin; }
        static readonly List<Hole> _holes = new List<Hole>();

        /// <summary>Half the width of a plate: a shell that blows away a lamp or a sight does not leave a hole the size of a hatch in the armour behind it.</summary>
        static float HalfSize(IArmor a)
        {
            if (!(a is Component c) || !c.TryGetComponent<Collider>(out var shape)) return 9;
            var size = shape is MeshCollider m && m.sharedMesh ? Vector3.Scale(m.sharedMesh.bounds.size, c.transform.lossyScale) : shape is BoxCollider box ? Vector3.Scale(box.size, c.transform.lossyScale) : shape.bounds.size;
            float x = Mathf.Abs(size.x), y = Mathf.Abs(size.y), z = Mathf.Abs(size.z);
            return Mathf.Max(Mathf.Min(x, y), Mathf.Min(Mathf.Max(x, y), z)) * 0.5f;
        }

        /// <summary>
        /// One shell on a corner breaks every plate that meets there. Seen from outside that is one hole, not three across each other: the largest
        /// is drawn whole and the others only as far as they lie outside it. A skirt and the armour behind it keep a hole each.
        /// </summary>
        static void ShowHoles()
        {
            _holes.Sort((x, y) => y.Radius.CompareTo(x.Radius));
            for (int i = 0; i < _holes.Count; i++)
            {
                var h = _holes[i];
                for (int k = 0; k < i && h.Radius > 0; k++)
                    if (_holes[k].Radius > 0 && _holes[k].Thin == h.Thin && ReferenceEquals(_holes[k].At.Armor.Unit, h.At.Armor.Unit)) h.Radius = Mathf.Min(h.Radius, (Vector3.Distance(h.At.Point, _holes[k].At.Point) - _holes[k].Radius) / 0.9f);
                if (h.Radius < 0.08f) h.Radius = 0; _holes[i] = h;
                if (h.Radius > 0) MeshDamage.Breach(h.At.Armor, h.At.Point, h.At.Normal, h.Radius, h.Depth, h.Through, !h.Thin);
            }
            _holes.Clear();
        }

        static readonly int _raysOnly = LayerMask.NameToLayer("Raycast Only");
        /// <summary>
        /// Whether a blast goes through this as if it was not there. Next to armour and parts, the layer for rays holds helper boxes around whole
        /// vehicles; other mods add them for lock-on.
        /// </summary>
        internal static bool IsAir(Collider c) => c.isTrigger || c.gameObject.layer == _raysOnly && !c.TryGetComponent<IArmor>(out _) && !c.TryGetComponent<GHPC.Equipment.DestructibleComponent>(out _);

        /// <summary>Outer sheet metal with air behind it: skirts, fenders, boxes. A hole there does not open the vehicle.</summary>
        internal static bool IsSheet(IArmor a, float thickness)
        {
            // On some vehicles the sponson is a storage box, on others (BMP-2) it is the side of the hull.
            if (thickness > 0.01f && (a.Name ?? "").IndexOf("sponson", System.StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (!(a is Component c)) return false;
            int id = c.GetInstanceID();
            if (_sheets.TryGetValue(id, out bool sheet)) return sheet;
            string n = (a.Name ?? "").ToLowerInvariant();
            foreach (var x in _sheetNames) if (n.Contains(x)) { sheet = true; break; }
            return _sheets[id] = sheet;
        }
        static readonly Dictionary<int, bool> _sheets = new Dictionary<int, bool>();
        static readonly string[] _sheetNames = { "skirt", "fender", "guard", "flap", "sponson", "box", "stowage", "track", "wheel", "bin", "exhaust", "shield", "light", "sprocket", "barrel" };

        public static bool OnTube(IArmor a, Vector3 at) => a.Unit is Unit u && u && UnitParts.Of(u).GunAt(a, at) != null;

        /// <summary>Lets part of the blast into the compartment behind the hole.</summary>
        static void Vent(LiveRound round, Seen s, float tnt)
        {
            if (!(s.Armor.Unit is Unit u) || !u) return;
            var inside = s.Point - s.Normal * 0.35f;
            Compartment best = null; float d = 0.5f * 0.5f;
            foreach (var c in UnitParts.Of(u).Compartments)
            {
                if (!c || c.Volumes == null) continue;
                foreach (var v in c.Volumes) if (v && v.enabled) { float x = v.bounds.SqrDistance(inside); if (x < d || (x == 0 && best == null)) { d = x; best = c; } }
            }
            if (best == null) return;
            best.NotifyPenetrated(round.Info, s.Point, -s.Normal, false);
            best.InsertOverpressure(tnt, inside);
            GearDamage.Scorch(u);
            Plugin.Log($"  {tnt:0.00} kg vented into {best.Name}");
        }

        static void ThrowFragments(LiveRound round, Vector3 from, float tnt, Unit struck)
        {
            float range = (float)Fragments.RangeM(tnt);
            if (range <= 0 || SceneUnitsManager.Instance == null) return;
            from += Vector3.up * 0.25f;
            var units = SceneUnitsManager.Instance.AllUnitsInScene;
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u == null || !u.Center || !u.gameObject.activeInHierarchy) continue;
                Vector3 to = u.Center.position - from;
                bool vehicle = u is Vehicle;
                float dist = Mathf.Max(0.5f, to.magnitude - (vehicle ? 2f : 0f));
                if (dist > range) continue;
                double want = Fragments.OnTarget(tnt, dist, vehicle ? 10 : 1) * Settings.FragmentAmount;
                // The shell that lands on the vehicle itself throws most of its fragments outward; the breach has its own.
                if (u == struck) want *= 0.4;
                int n = Mathf.Min(MaxFragmentsPerVehicle, (int)want + (Random.value < want % 1 ? 1 : 0));
                var half = vehicle ? new Vector3(1.5f, 1.0f, 3.0f) : new Vector3(0.5f, 0.7f, 0.5f);
                for (int k = 0; k < n; k++)
                {
                    var at = u.Center.position + u.transform.rotation * new Vector3(Random.Range(-half.x, half.x), Random.Range(-half.y, half.y), Random.Range(-half.z, half.z));
                    Throw(round, from, (at - from).normalized, (float)Fragments.PenMm(tnt, dist, Random.value), Random.Range(600f, 1100f));
                }
                if (n > 0) Plugin.Log($"{round.Info.Name}: {n} heavy fragments at {u.FriendlyName}, {dist:0.0} m");
            }
        }

        static Vector3 Cone(Vector3 dir, float degrees) => Vector3.RotateTowards(dir, Random.onUnitSphere, Random.value * degrees * Mathf.Deg2Rad, 0f).normalized;

        /// <summary>
        /// The game throws up to two hundred splinters of its own in the frame of an explosion. The heavy fragments follow in the frames after
        /// it, a few at a time, or that one frame would take twice as long.
        /// </summary>
        static void Throw(LiveRound parent, Vector3 from, Vector3 dir, float penMm, float speed)
        {
            if (penMm < 1f || _toThrow.Count >= MaxWaiting) return;
            _toThrow.Enqueue(new Fragment { Parent = parent, ParentId = parent.ID, From = from, Dir = dir, Pen = penMm, Speed = speed });
        }

        /// <summary>Called every frame.</summary>
        public static void Tick()
        {
            if (_toThrow.Count == 0) return;
            if (AarController.InAar || LiveRoundMarshaller.Instance == null) { _toThrow.Clear(); return; }
            for (int n = Mathf.Clamp(_toThrow.Count / 10, 8, 24); n > 0 && _toThrow.Count > 0; n--)
            {
                var f = _toThrow.Dequeue();
                // Shells go back into a pool; by then the object may be another shot.
                if (f.Parent && f.Parent.ID == f.ParentId) Launch(f.Parent, f.From, f.Dir, f.Pen, f.Speed);
            }
        }

        /// <summary>One fragment, flown and resolved by the game itself so that kills are credited to the shooter.</summary>
        static void Launch(LiveRound parent, Vector3 from, Vector3 dir, float penMm, float speed)
        {
            var r = LiveRoundMarshaller.Instance.GetRoundOfVisualType(LiveRoundMarshaller.LiveRoundVisualType.Spall);
            r.Info = LiveRound.SpallAmmoType;
            r.Info.VisualType = LiveRoundMarshaller.LiveRoundVisualType.Spall;
            r.NpcRound = parent.NpcRound; r.IsSpall = true; r.Shooter = parent.Shooter;
            r.transform.position = from; r.transform.forward = dir;
            r.CurrentSpeed = speed; r.MaxSpeed = speed;
            r.RhaPenetrationOverride = penMm;
            r.Init(parent);
            // Init clears the override again, after it has written it to the shot report.
            r.RhaPenetrationOverride = penMm;
            _heavy.Add(r.ID);
        }
    }
}
