using System.Collections.Generic;
using System.Linq;
using GHPC;
using GHPC.Effects;
using GHPC.Utility;
using GHPC.Vehicle;
using GHPC.Weapons;
using GHPC.World;
using GhpcDestruction.Logic;
using UnityEngine;
using Component = GHPC.Equipment.DestructibleComponent;

namespace GhpcDestruction.Runtime
{
    enum PartRole { External, Internal, Crew }

    /// <summary>A model with loose gear: all of it, or only some of its materials.</summary>
    sealed class GearPart { public Renderer Renderer; public GearKind Kind; public uint Parts = uint.MaxValue; }

    /// <summary>A gun with a tube that can bend or break.</summary>
    sealed class Gun
    {
        public WeaponSystem Weapon; public Component Zone; public Collider Collider; public Transform Muzzle; public float Length, CalibreMm;
        /// <summary>Damage to a tube that the game has no health for (autocannons), 0..1.</summary>
        public float Hurt; public bool Bent, Broken;
        public Tube Tube => new Tube(ArmorState.V(Muzzle.position - Muzzle.forward * Length), ArmorState.V(Muzzle.forward), Length, CalibreMm);
        public bool Dead => Zone ? Zone.IsDestroyed : Hurt >= 1;
    }

    /// <summary>Per vehicle: its breakable parts by role, its compartments and the renderers that can be bent. Each looked up once, when needed.</summary>
    sealed class UnitParts
    {
        static readonly Dictionary<int, UnitParts> _all = new Dictionary<int, UnitParts>();
        readonly Unit _unit; TrackPart[] _tracks; List<Component> _crew; Renderer[] _bodies; List<Compartment> _compartments; List<GearPart> _gear; List<Gun> _guns; List<WheelPart> _wheels;
        UnitParts(Unit u) { _unit = u; }

        public static void Clear() { _all.Clear(); _next = 0; }

        public static UnitParts Of(Unit u)
        {
            int id = u.GetInstanceID();
            return _all.TryGetValue(id, out var p) ? p : _all[id] = new UnitParts(u);
        }

        static int _next; float _seen = -1; int _step;
        const float Settle = 1; const int Steps = 8;

        /// <summary>
        /// Looks everything up beforehand, one list of one vehicle per frame. Otherwise the first explosion pays for all vehicles around it
        /// at once. A vehicle gets its random equipment just after it appears, so it is left alone for a moment.
        /// </summary>
        public static void Prepare()
        {
            if (SceneUnitsManager.Instance == null) return;
            var units = SceneUnitsManager.Instance.AllUnitsInScene; int n = units.Count;
            for (int i = 0; i < n; i++)
            {
                if (_next >= n) _next = 0;
                if (!(units[_next] is Vehicle u) || !u || !u.gameObject.activeInHierarchy) { _next++; continue; }
                var p = Of(u); if (p._seen < 0) p._seen = Time.time;
                if (p._step >= Steps || Time.time - p._seen < Settle) { _next++; continue; }
                switch (p._step++) { case 0: _ = p.Bodies; break; case 1: _ = p.Gear; break; case 2: _ = p.Guns; break; case 3: _ = p.Compartments; break; case 4: _ = p.Interiors; break; case 5: _ = p.Crew; break; case 6: _ = p.Wheels; break; case 7: _ = p.Tracks; break; }
                return;
            }
        }

        // Where the gear is, worked out once per frame however many shells land.
        Bounds[] _boxes; int _boxFrame = -1;
        /// <summary>Boxes around the entries of <see cref="Gear"/>; empty for what is not there any more.</summary>
        public Bounds[] GearBoxes
        {
            get
            {
                if (_boxFrame == Time.frameCount) return _boxes;
                _boxFrame = Time.frameCount; var gear = Gear; if (_boxes == null || _boxes.Length != gear.Count) _boxes = new Bounds[gear.Count];
                for (int i = 0; i < _boxes.Length; i++) _boxes[i] = Shown(gear[i].Renderer) ? MeshDamage.BoundsOf(_unit, gear[i].Renderer) : new Bounds(new Vector3(0, -1e6f, 0), Vector3.zero);
                return _boxes;
            }
        }

        public List<Component> Crew
        {
            get
            {
                if (_crew != null) return _crew;
                _crew = new List<Component>();
                var router = _unit.InfoBroker?.BlastDamageRouter;
                if (router != null && router.BlastableItems != null)
                    foreach (var b in router.BlastableItems) if (b.Component && RoleOf(b.Component.Name) == PartRole.Crew) _crew.Add(b.Component);
                return _crew;
            }
        }

        /// <summary>
        /// Whether this model is drawn now. A vehicle of another mod is often built on one of the game, whose own models stay there, hidden this way.
        /// Damage to those would show as wheels and plates that fly off out of nowhere.
        /// </summary>
        public static bool Shown(Renderer r) => r && r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy;

        public Renderer[] Bodies => _bodies ?? (_bodies = _unit.GetComponentsInChildren<Renderer>(false).Where(IsBody).ToArray());

        /// <summary>The game hangs some objects next to the vehicle and lets them follow it.</summary>
        IEnumerable<T> All<T>() where T : UnityEngine.Component
        {
            foreach (var x in _unit.GetComponentsInChildren<T>(false)) yield return x;
            foreach (var t in _unit.GetComponentsInChildren<LateFollowTarget>(true)) foreach (var f in t.LateFollowers) if (f && !f.transform.IsChildOf(_unit.transform)) foreach (var x in f.GetComponentsInChildren<T>(false)) yield return x;
        }

        public List<GearPart> Gear
        {
            get
            {
                if (_gear != null) return _gear;
                _gear = new List<GearPart>();
                foreach (var r in All<Renderer>())
                {
                    Mesh m = MeshOf(r); if (!m || !r.enabled || m.blendShapeCount > 0) continue;
                    var kind = KindOf(r);
                    if (kind != GearKind.None) { _gear.Add(new GearPart { Renderer = r, Kind = kind }); continue; }
                    if (!IsBody(r)) continue;
                    uint parts = 0; var mats = r.sharedMaterials;
                    for (int i = 1; i < mats.Length && i < m.subMeshCount && i < 31; i++) if (mats[i] && Logic.Gear.OfMaterial(mats[i].name) != GearKind.None) parts |= 1u << i;
                    if (parts != 0) _gear.Add(new GearPart { Renderer = r, Kind = GearKind.Tool, Parts = parts });
                }
                return _gear;
            }
        }

        static Mesh MeshOf(Renderer r) => r is SkinnedMeshRenderer s ? s.sharedMesh : r is MeshRenderer ? r.GetComponent<MeshFilter>()?.sharedMesh : null;
        static GearKind KindOf(Renderer r) => r.sharedMaterial ? Logic.Gear.KindOf(r.name, r.sharedMaterial.name, r.sharedMaterial.shader.name) : GearKind.None;

        /// <summary>Models with the inside of the vehicle on them, also those the game only shows through an opening.</summary>
        public List<Renderer> Interiors
        {
            get
            {
                if (_interiors != null) return _interiors;
                _interiors = new List<Renderer>();
                foreach (var r in All<Renderer>()) foreach (var m in r.sharedMaterials) if (m && IsInterior(m)) { _interiors.Add(r); break; }
                return _interiors;
            }
        }
        List<Renderer> _interiors;
        public static bool IsInterior(Material m) => m.name.IndexOf("interior", System.StringComparison.OrdinalIgnoreCase) >= 0;

        public List<Gun> Guns
        {
            get
            {
                if (_guns != null) return _guns;
                _guns = new List<Gun>(); var tubes = new List<Collider>();
                foreach (var c in All<Collider>()) if (c.TryGetComponent<IArmor>(out var a) && IsTube(a.Name)) tubes.Add(c);
                foreach (var w in All<WeaponSystem>())
                {
                    if (!w.MuzzleIdentity || w.name.Contains("Launcher")) continue;
                    float cal = 0; foreach (var x in w.name.Split(' ')) if (x.EndsWith("mm") && float.TryParse(x.Substring(0, x.Length - 2), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out cal)) break;
                    if (cal < 14 || w.name.Contains("Machine") && cal < 14.5f) continue;
                    var g = new Gun { Weapon = w, Zone = w.BarrelHitZone, Muzzle = w.MuzzleIdentity, CalibreMm = cal, Length = cal * 0.055f };
                    g.Collider = g.Zone ? g.Zone.GetComponent<Collider>() : null;
                    // On some vehicles the armour of the tube is not the object that has the health. The one closest to the line of the gun is it.
                    if (!(g.Collider && g.Collider.TryGetComponent<IArmor>(out _))) { float near = 0.6f; var line = g.Tube; foreach (var c in tubes) { float d = (float)line.Off(ArmorState.V(c.bounds.center)); if (d < near) { near = d; g.Collider = c; } } }
                    if (g.Collider is MeshCollider mc && mc.sharedMesh)
                    {
                        // How far the armour model of the tube reaches back from the muzzle.
                        var b = mc.sharedMesh.bounds; float back = 0, front = 0;
                        for (int i = 0; i < 8; i++) { float s = Vector3.Dot(mc.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))) - g.Muzzle.position, g.Muzzle.forward); back = Mathf.Min(back, s); front = Mathf.Max(front, s); }
                        g.Length = Mathf.Clamp(-back, cal * 0.02f, cal * 0.075f);
                    }
                    _guns.Add(g);
                    if (Settings.Debug) Plugin.Log($"{_unit.FriendlyName}: {w.name}, tube {g.Length:0.0} m, health {(g.Zone ? g.Zone.HealthPercent.ToString("0") : "own")}");
                }
                return _guns;
            }
        }
        static bool IsTube(string n) => n != null && (n.IndexOf("barrel", System.StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("gun tube", System.StringComparison.OrdinalIgnoreCase) >= 0) && n.IndexOf("fuel", System.StringComparison.OrdinalIgnoreCase) < 0;

        /// <summary>The wheels that carry the vehicle; not the sprockets and rollers that only guide the track.</summary>
        public List<WheelPart> Wheels
        {
            get
            {
                if (_wheels != null) return _wheels;
                _wheels = new List<WheelPart>(); var chassis = _unit.GetComponent<NwhChassis>(); var drive = chassis ? chassis.VehicleController : null; if (!drive || drive.axles == null) return _wheels;
                var nodes = _unit.GetComponentsInChildren<TrackedWheelNodeConfig>(true); var skins = _unit.GetComponentsInChildren<SkinnedMeshRenderer>(false); var bones = new Transform[skins.Length][]; bool heavy = _unit.TryGetComponent<Rigidbody>(out var body) && body.mass > 24000;
                for (int i = 0; i < skins.Length; i++) bones[i] = skins[i].enabled && skins[i].sharedMesh && skins[i].sharedMaterial && !skins[i].sharedMaterial.shader.name.Contains("Track") ? skins[i].bones : new Transform[0];
                for (int a = 0; a < drive.axles.Count; a++)
                    foreach (var side in new[] { drive.axles[a].leftWheel, drive.axles[a].rightWheel })
                    {
                        var c = side?.wheelController; if (!c || !c.Visual) continue;
                        var w = new WheelPart { Controller = c, Chassis = chassis, Node = c.Visual.transform, Axle = a, Axles = drive.axles.Count, Tyre = !drive.tracks.trackedVehicle, Left = c.VehicleSide == NWH.WheelController3D.WheelController.Side.Left, Radius = c.TireRadius - (drive.tracks.trackedVehicle ? c.trackedOffset : 0), Width = c.TireWidth };
                        // The width the physics use says nothing about a road wheel. Those of a tank are twice as wide as those of light vehicles.
                        if (!w.Tyre) w.Width = w.Radius * (heavy ? 1.2f : 0.65f);
                        foreach (var n in nodes) { int k = System.Array.IndexOf(n.Controllers, c); if (k >= 0 && k < n.VisualNodes.Length && n.VisualNodes[k]) w.Node = n.VisualNodes[k].transform; }
                        for (int i = 0; i < skins.Length; i++) if (System.Array.IndexOf(bones[i], w.Node) >= 0) w.Skins.Add(skins[i]);
                        if (w.Skins.Count > 0) { w.Carries.Add(c); _wheels.Add(w); }
                    }
                if (_wheels.Count > 0 && !_wheels.Exists(w => w.Skins.Exists(Shown))) _wheels = OwnWheels(_wheels);
                return _wheels;
            }
        }

        /// <summary>
        /// The wheels of a vehicle from another mod that hides those of the vehicle below it. Each is a model by itself that turns around its middle,
        /// at the height of the real wheels, and there can be more or fewer of them.
        /// </summary>
        List<WheelPart> OwnWheels(List<WheelPart> below)
        {
            var own = new List<WheelPart>(); var hull = _unit.transform; Vector3 At(Transform t) => hull.InverseTransformPoint(t.position);
            foreach (var r in _unit.GetComponentsInChildren<MeshRenderer>(false))
            {
                var m = MeshOf(r); if (!m || !Shown(r)) continue;
                var t = r.transform; var b = m.bounds; var size = Vector3.Scale(b.size, t.lossyScale); var axle = t.InverseTransformDirection(hull.right); int x = Mathf.Abs(axle.x) > 0.9f ? 0 : Mathf.Abs(axle.y) > 0.9f ? 1 : Mathf.Abs(axle.z) > 0.9f ? 2 : -1; if (x < 0) continue;
                float wide = Mathf.Abs(size[x]), high = Mathf.Abs(size[(x + 1) % 3]), length = Mathf.Abs(size[(x + 2) % 3]); if (high < 0.4f || high > 1.4f || Mathf.Abs(high - length) > high * 0.08f || wide > high) continue;
                var off = Vector3.Scale(b.center, t.lossyScale); off[x] = 0; if (off.magnitude > high * 0.05f) continue;
                var at = At(t); WheelPart near = null; float best = 0.9f;
                foreach (var w in below) { var p = At(w.Node); float d = Mathf.Abs(p.z - at.z); if (w.Left == at.x < 0 && Mathf.Abs(p.x - at.x) < 0.5f && Mathf.Abs(p.y - w.Radius - at.y + high * 0.5f) < 0.12f && d < best) { best = d; near = w; } }
                if (near == null) continue;
                var part = new WheelPart { Controller = near.Controller, Chassis = near.Chassis, Node = t, Axle = near.Axle, Axles = near.Axles, Tyre = near.Tyre, Left = near.Left, Radius = high * 0.5f, Width = wide };
                part.Skins.Add(r); own.Add(part);
            }
            // Every wheel of the suspension belongs to the nearest one that you see.
            foreach (var w in below)
            {
                WheelPart near = null; float best = 0.9f; var p = At(w.Node);
                foreach (var o in own) { float d = Mathf.Abs(At(o.Node).z - p.z); if (o.Left == w.Left && d < best) { best = d; near = o; } }
                near?.Carries.Add(w.Controller);
            }
            own.Sort((a, b) => a.Left != b.Left ? a.Left ? -1 : 1 : At(b.Node).z.CompareTo(At(a.Node).z));
            var pairs = new List<WheelPart>(); int left = own.FindIndex(w => !w.Left); if (left < 0) left = own.Count;
            for (int i = 0; i < Mathf.Max(left, own.Count - left); i++) { if (i < left) { own[i].Axle = i; own[i].Axles = left; pairs.Add(own[i]); } if (left + i < own.Count) { own[left + i].Axle = i; own[left + i].Axles = own.Count - left; pairs.Add(own[left + i]); } }
            if (Settings.Debug) Plugin.Log($"{_unit.FriendlyName}: {pairs.Count} wheels of its own on a suspension of {below.Count}");
            return pairs;
        }

        /// <summary>The left and the right track.</summary>
        public TrackPart[] Tracks
        {
            get
            {
                if (_tracks != null) return _tracks;
                _tracks = new[] { new TrackPart { Left = true }, new TrackPart() };
                foreach (var s in _unit.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    if (!s.sharedMesh || !s.sharedMaterial || s.sharedMesh.blendShapeCount > 0 || !s.sharedMaterial.shader.name.Contains("Track") && s.name.IndexOf("track", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                    _tracks[_unit.transform.InverseTransformPoint(s.bounds.center).x < 0 ? 0 : 1].Models.Add(s);
                }
                return _tracks;
            }
        }

        /// <summary>A wheel that is gone stops nothing any more.</summary>
        public void DropWheel(WheelPart w)
        {
            var hub = w.Node.position; float near = w.Radius * 0.6f;
            foreach (var c in All<Collider>())
            {
                if (!c.TryGetComponent<IArmor>(out var a) || a.Name == null) continue;
                string n = a.Name.ToLowerInvariant(); if (!n.Contains("wheel") && !n.Contains("tire") && !n.Contains("tyre") || n.Contains("sprocket") || n.Contains("idler")) continue;
                // A shape that is switched off has no place in the world of its own.
                var at = c is MeshCollider m && m.sharedMesh ? c.transform.TransformPoint(m.sharedMesh.bounds.center) : c.transform.position;
                if ((at - hub).sqrMagnitude < near * near) Drop(c);
            }
        }

        /// <summary>The game switches the shapes of a vehicle off and on as a group, so switching one off does not last. On this layer nothing looks for it.</summary>
        public static void Drop(Collider c) { c.gameObject.layer = 2; c.excludeLayers = ~0; c.enabled = false; }

        /// <summary>The gun this armour plate is the tube of, if any.</summary>
        public Gun GunOf(IArmor a)
        {
            if (!IsTube(a.Name) || !(a is UnityEngine.Component c)) return null;
            foreach (var g in Guns) if (g.Collider && g.Collider.gameObject == c.gameObject) return g;
            return null;
        }

        /// <summary>The gun this spot belongs to: the tube itself, or what sits around it, such as a fume extractor or a sleeve.</summary>
        public Gun GunAt(IArmor a, Vector3 point)
        {
            var own = GunOf(a); if (own != null) return own;
            var p = ArmorState.V(point);
            foreach (var g in Guns) { if (!g.Muzzle) continue; var t = g.Tube; double s = t.At(p); if (s > t.Length * 0.3 && s < t.Length + 0.8 && t.Off(p) < t.ReachM) return g; }
            return null;
        }

        /// <summary>
        /// Compartments sit under the vehicle, under objects that follow it, or in the list of its fire manager. Looking there is much
        /// faster than searching the whole scene.
        /// </summary>
        public List<Compartment> Compartments
        {
            get
            {
                if (_compartments != null) return _compartments;
                _compartments = new List<Compartment>();
                foreach (var f in _unit.GetComponentsInChildren<FlammablesManager>(true)) Add(f.Compartments);
                Add(_unit.GetComponentsInChildren<Compartment>(true));
                foreach (var t in _unit.GetComponentsInChildren<LateFollowTarget>(true)) foreach (var f in t.LateFollowers) if (f) Add(f.GetComponentsInChildren<Compartment>(true));
                return _compartments;
            }
        }

        void Add(Compartment[] list) { if (list != null) foreach (var c in list) if (c && !_compartments.Contains(c)) _compartments.Add(c); }

        static readonly string[] _external = { "track", "barrel", "sight", "light", "lamp", "optic", "periscope", "antenna", "launcher", "radiator", "muzzle", "missile", "machine gun", " mg", "pkt", "nsv" };

        public static PartRole RoleOf(string name)
        {
            string n = name.ToLowerInvariant();
            if (n.Contains("'s ") && (n.EndsWith("head") || n.EndsWith("torso") || n.EndsWith("neck") || n.EndsWith("spine") || n.EndsWith("arm") || n.EndsWith("leg") || n.EndsWith("hand") || n.EndsWith("foot")
                || n.EndsWith("gut") || n.EndsWith("heart") || n.EndsWith("lung") || n.EndsWith("eye") || n.EndsWith("brain") || n.EndsWith("brain stem"))) return PartRole.Crew;
            foreach (var e in _external) if (n.Contains(e)) return PartRole.External;
            return PartRole.Internal;
        }

        public static bool IsNet(Renderer r) => r.sharedMaterial && r.sharedMaterial.shader.name.Contains("Net");

        static readonly string[] _noBody = { "soldier", "track", "chain", "crew", "cable" };

        static bool IsBody(Renderer r)
        {
            Mesh m = r is SkinnedMeshRenderer s ? s.sharedMesh : r is MeshRenderer ? r.GetComponent<MeshFilter>()?.sharedMesh : null;
            if (!m || m.vertexCount < 150 || m.blendShapeCount > 0 || !r.sharedMaterial) return false;
            string sh = r.sharedMaterial.shader.name, n = r.name.ToLowerInvariant();
            if (sh.Contains("Track") || sh.Contains("Glass") || sh.Contains("Particle") || sh.Contains("Decal")) return false;
            foreach (var x in _noBody) if (n.Contains(x)) return false;
            // Bags and cans go their own way; a dent in the plate behind them does not bend them.
            var kind = KindOf(r); return kind == GearKind.None || kind == GearKind.Net;
        }
    }
}
