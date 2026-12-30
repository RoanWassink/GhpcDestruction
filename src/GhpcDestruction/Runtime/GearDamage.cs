using System;
using System.Collections.Generic;
using GHPC;
using GHPC.Effects;
using GHPC.Vehicle;
using GHPC.Weapons;
using GHPC.World;
using GhpcDestruction.Logic;
using HarmonyLib;
using UnityEngine;

namespace GhpcDestruction.Runtime
{
    /// <summary>
    /// The outside of a vehicle that is no armour: nets, bags, cans, tools and antennas, which the game only draws, and the gun tube, which it
    /// gives health but never shows as damaged.
    /// </summary>
    [HarmonyPatch]
    static class GearDamage
    {
        struct Watch { public Unit Unit; public Gun Gun; public Vector3 Point, Dir; public float Radius; public int Frames; }
        static readonly List<Watch> _watch = new List<Watch>();
        static readonly Dictionary<int, Material> _burnt = new Dictionary<int, Material>();
        static readonly HashSet<int> _scorched = new HashSet<int>();

        public static void Clear() { _bangs.Clear(); _watch.Clear(); _scorched.Clear(); foreach (var m in _burnt.Values) if (m) UnityEngine.Object.Destroy(m); _burnt.Clear(); _burntIds.Clear(); }

        // ---- explosions

        struct Bang { public Vector3 From; public float Tnt; public bool Jet; }
        static readonly Queue<Bang> _bangs = new Queue<Bang>();

        /// <summary>The gear can wait for the next frame; the frame of an explosion is busy enough as it is.</summary>
        public static void Explode(Vector3 from, float tnt, bool jet) { if (_bangs.Count < 60) _bangs.Enqueue(new Bang { From = from, Tnt = tnt, Jet = jet }); }

        static void Reach(Vector3 from, float tnt, bool jet)
        {
            if (SceneUnitsManager.Instance == null) return;
            float reach = (float)Gear.ReachM(tnt), wide = reach + 7;
            var units = SceneUnitsManager.Instance.AllUnitsInScene;
            for (int i = 0; i < units.Count; i++)
            {
                if (!(units[i] is Vehicle u) || !u || !u.Center || !u.gameObject.activeInHierarchy || (u.Center.position - from).sqrMagnitude > wide * wide) continue;
                WheelDamage.Reach(u, from, tnt, jet);
                var parts = UnitParts.Of(u);
                if (Settings.Gear && Settings.Visuals)
                {
                    List<GearPart> near = null; var gear = parts.Gear; var boxes = parts.GearBoxes;
                    for (int k = 0; k < boxes.Length; k++) if (boxes[k].SqrDistance(from) < reach * reach) (near = near ?? new List<GearPart>()).Add(gear[k]);
                    if (near != null) MeshDamage.Gear(u, from, tnt, jet, near);
                }
                if (Settings.Breach)
                    foreach (var g in parts.Guns)
                    {
                        if (!g.Muzzle || g.Broken) continue;
                        var tube = g.Tube; float d = (float)tube.Distance(ArmorState.V(from), out double at), share = (float)tube.BlastShare(tnt, d) * Settings.BreachPower;
                        if (share <= 0.02f) continue;
                        var push = ArmorState.U(tube.Point(at)) - from;
                        Hurt(u, g, share, (float)at, push.sqrMagnitude > 1e-4f ? push.normalized : Vector3.down, share);
                    }
            }
        }

        /// <summary>Takes health from a tube. It shows once the gun can no longer fire: a crooked gun that still shoots straight would be odd.</summary>
        static void Hurt(Unit u, Gun g, float share, float at, Vector3 push, float force)
        {
            bool dead = g.Dead;
            if (!dead)
            {
                if (g.Zone) g.Zone.ApplyBlastShockDamage(share); else { g.Hurt += share; if (g.Hurt >= 1) Disable(g); }
                Plugin.Log($"{u.FriendlyName}: gun tube -{share * 100:0}% at {at:0.0} of {g.Length:0.0} m{(g.Dead ? ", out of action" : "")}");
            }
            if (g.Dead) Show(u, g, at, push, force);
        }

        static void Show(Unit u, Gun g, float at, Vector3 push, float force)
        {
            bool snap = force > 1.5f;
            if (g.Broken || g.Bent && !snap) return;
            at = Mathf.Clamp(at, g.Length * 0.3f, g.Length - Mathf.Min(0.5f, g.Length * 0.2f));
            float angle = Mathf.Clamp(2.5f + 5f * force, 2.5f, 11f) * UnityEngine.Random.Range(0.75f, 1.25f) * Mathf.Deg2Rad;
            MeshDamage.Tube(u, g, at, push, angle, snap);
            g.Bent = true; g.Broken = snap;
            // The missing half no longer stops anything.
            if (snap && g.Collider) UnitParts.Drop(g.Collider);
        }

        static readonly System.Reflection.MethodInfo _tubeLost = AccessTools.Method(typeof(WeaponSystem), "SingleBarrelDestroyed");
        /// <summary>The way the game itself puts a gun out of action, for autocannons whose tube has no health.</summary>
        static void Disable(Gun g) { if (g.Weapon) _tubeLost.Invoke(g.Weapon, new object[] { null }); }

        // ---- rounds and collisions

        /// <summary>A round has met a plate. When that was a gun tube, the gun may be out of action because of it.</summary>
        public static void Struck(IArmor armor, Vector3 point, Vector3 dir, float radius, bool through)
        {
            if (!(armor.Unit is Unit u) || !u) return;
            var parts = UnitParts.Of(u);
            var gun = parts.GunOf(armor);
            if (gun != null && !gun.Broken)
            {
                if (!gun.Zone && through) { gun.Hurt += Mathf.Clamp(radius * 2200f / gun.CalibreMm, 0.2f, 1.2f); if (gun.Hurt >= 1) Disable(gun); }
                _watch.Add(new Watch { Unit = u, Gun = gun, Point = point, Dir = dir, Radius = radius, Frames = 4 });
            }
        }

        /// <summary>Whether a round just met a gun tube here.</summary>
        public static bool OnTube(Vector3 at) { foreach (var w in _watch) if (w.Frames >= 3 && (w.Point - at).sqrMagnitude < 0.25f) return true; return false; }

        public static void Rammed(Unit u, GHPC.Equipment.DestructibleComponent part, Vector3 point, Vector3 push, float speed)
        {
            foreach (var g in UnitParts.Of(u).Guns) if (g.Zone == part && g.Muzzle) { g.Tube.Distance(ArmorState.V(point), out double at); Show(u, g, (float)at, push, Mathf.Clamp(speed / 10f, 0.3f, 1.4f)); }
        }

        /// <summary>The game works out the damage to the tube itself; once it is lost the tube shows it.</summary>
        public static void Tick()
        {
            long begin = System.Diagnostics.Stopwatch.GetTimestamp();
            while (_bangs.Count > 0 && (System.Diagnostics.Stopwatch.GetTimestamp() - begin) * 1000.0 / System.Diagnostics.Stopwatch.Frequency < 0.4) { var b = _bangs.Dequeue(); Reach(b.From, b.Tnt, b.Jet); }
            for (int i = _watch.Count - 1; i >= 0; i--)
            {
                var w = _watch[i];
                if (!w.Unit || !w.Gun.Muzzle || w.Frames <= 0) { _watch.RemoveAt(i); continue; }
                if (!w.Gun.Dead) { w.Frames--; _watch[i] = w; continue; }
                _watch.RemoveAt(i); w.Gun.Tube.Distance(ArmorState.V(w.Point), out double at);
                // A dart makes a hole and a slight bend; a shell nearly as wide as the gun takes the front half along.
                float wide = w.Radius * 2000f / w.Gun.CalibreMm; Show(w.Unit, w.Gun, (float)at, w.Dir, wide > 0.55f ? 1.6f : wide * 0.8f);
            }
        }

        // ---- the inside

        /// <summary>An explosion inside burns the paint. The game shows its interiors as new, whatever happened in there.</summary>
        public static void Scorch(Unit u)
        {
            if (!Settings.Visuals || !_scorched.Add(u.GetInstanceID())) return;
            foreach (var r in UnitParts.Of(u).Interiors)
            {
                if (!r) continue;
                var all = r.sharedMaterials; bool any = false;
                for (int i = 0; i < all.Length; i++) if (all[i] && UnitParts.IsInterior(all[i])) { all[i] = Burnt(all[i]); any = true; }
                if (any) r.sharedMaterials = all;
            }
            // While a vehicle burns, the game sets its own burnt layer every frame, on every material and starting from nothing. That would
            // paint the inside white again.
            var block = new MaterialPropertyBlock();
            foreach (var f in u.GetComponentsInChildren<FlammablesManager>(true))
                if (_gameScorch.GetValue(f) is List<GHPC.Utility.RendererMaterial> list) list.RemoveAll(x =>
                {
                    if (!x.Renderer) return true;
                    var all = x.Renderer.sharedMaterials; if (x.MaterialIndex >= all.Length || !_burntIds.Contains(all[x.MaterialIndex] ? all[x.MaterialIndex].GetInstanceID() : 0)) return false;
                    x.Get(block); block.SetFloat("_ScorchAmount", Burn); x.Set(block); return true;
                });
        }
        const float Burn = 0.92f;
        static readonly HashSet<int> _burntIds = new HashSet<int>();
        static readonly System.Reflection.FieldInfo _gameScorch = AccessTools.Field(typeof(FlammablesManager), "_scorchRendererMaterials");

        static Material Burnt(Material m)
        {
            if (_burnt.TryGetValue(m.GetInstanceID(), out var b) && b) return b;
            b = new Material(m) { name = m.name + " (burnt)" };
            // The game has a burnt layer in this material, which it shows on the outside of vehicles that are on fire.
            if (b.HasFloat("_ScorchAmount")) { b.SetFloat("_ScorchAmount", Burn); b.SetFloat("_ScorchSmoothnessInfluence", 1); }
            else foreach (var p in new[] { "_Color", "_BaseColor" }) if (b.HasColor(p)) { var c = b.GetColor(p); b.SetColor(p, new Color(c.r * 0.17f, c.g * 0.155f, c.b * 0.14f, c.a)); }
            _burntIds.Add(b.GetInstanceID()); return _burnt[m.GetInstanceID()] = b;
        }

        /// <summary>The game blows panels off when ammunition burns. What you see through the opening has been in that fire.</summary>
        [HarmonyPatch(typeof(DetachableParent), nameof(DetachableParent.Detach))]
        static class PanelOff
        {
            struct Panel { public Unit Unit; public Transform On; public Bounds Size; }
            static void Prefix(DetachableParent __instance, out Panel __state)
            {
                __state = default;
                try
                {
                    var t = __instance.Transform; if (__instance.Detached || !(__instance.FlameHeightTrigger > 0) || !t) return;
                    __state.Unit = GHPC.Utility.CodeUtils.FindComponentInParentFollowAware<Unit>(__instance.transform); __state.On = t.parent; __state.Size = new Bounds(t.position, Vector3.one * 0.5f);
                    foreach (var c in t.GetComponentsInChildren<Collider>()) __state.Size.Encapsulate(c.bounds);
                    foreach (var r in t.GetComponentsInChildren<Renderer>()) __state.Size.Encapsulate(r.bounds);
                }
                catch (Exception e) { Plugin.Report("panel", e); }
            }
            static void Postfix(DetachableParent __instance, Panel __state)
            {
                if (!__state.Unit || !__instance.Detached) return;
                try { Scorch(__state.Unit); if (__state.On && __state.Size.size.magnitude < 3) MeshDamage.Open(__state.Unit, __state.On, __state.Size.center, __state.Size.extents.magnitude + 0.25f); }
                catch (Exception e) { Plugin.Report("panel", e); }
            }
        }
    }
}
