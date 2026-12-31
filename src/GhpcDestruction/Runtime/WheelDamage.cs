using System.Collections.Generic;
using GHPC;
using GHPC.PhysicsHelpers;
using GHPC.Vehicle;
using GhpcDestruction.Logic;
using HarmonyLib;
using NWH.WheelController3D;
using UnityEngine;

namespace GhpcDestruction.Runtime
{
    /// <summary>One wheel that stands on the ground or on a track.</summary>
    sealed class WheelPart
    {
        public WheelController Controller; public Transform Node; public NwhChassis Chassis; public int Axle, Axles; public bool Tyre, Left;
        /// <summary>Models that have this wheel on them.</summary>
        public readonly List<Renderer> Skins = new List<Renderer>();
        /// <summary>The wheels of the suspension that stand on this one. Usually that is just its own.</summary>
        public readonly List<WheelController> Carries = new List<WheelController>();
        /// <summary>As drawn, in metres. The game drives a tank on wheels that are far too big.</summary>
        public float Radius, Width;
        public WheelHarm Harm; public int Scars;
        /// <summary>Carries the rubber of a flat tyre.</summary>
        public Transform Rubber;
        public Vector3 Out => Controller.transform.right * (Left ? -1 : 1);
    }

    /// <summary>
    /// Wheels that go flat, are torn, or come off. The game knows broken tracks and nothing else: its wheels are always whole. What a wheel
    /// does to the driving goes through the suspension of the game, so a vehicle sinks down on the side where it lost one.
    /// </summary>
    static class WheelDamage
    {
        struct Check { public Unit Unit; public WheelPart Wheel; public Vector3 From; public float Tnt; public bool Jet; }
        static readonly Queue<Check> _checks = new Queue<Check>();
        static readonly List<WheelPart> _flat = new List<WheelPart>();
        const float SpringLeft = 0.02f; const int MostScars = 3;

        /// <summary>For the test bed.</summary>
        public static int Off, Torn, Flat;

        public static void Clear() { _checks.Clear(); _flat.Clear(); }

        /// <summary>Notes which wheels an explosion may damage. Looking what stands in between comes later, one wheel at a time.</summary>
        public static void Reach(Unit u, Vector3 from, float tnt, bool jet)
        {
            if (!Settings.Wheels || !Settings.Visuals) return;
            TrackDamage.Note(u, from, tnt);
            foreach (var w in UnitParts.Of(u).Wheels)
            {
                if (w.Harm == WheelHarm.Off || !w.Node || !w.Controller || _checks.Count >= 200) continue;
                if (Hit(w, from, tnt, jet, 0, 0, 0).Harm != WheelHarm.None) _checks.Enqueue(new Check { Unit = u, Wheel = w, From = from, Tnt = tnt, Jet = jet });
            }
        }

        static WheelHit Hit(WheelPart w, Vector3 from, float tnt, bool jet, float covered, float luck, float splinter)
        {
            V3 at = ArmorState.V(from), hub = ArmorState.V(w.Node.position), axle = ArmorState.V(w.Out); double d = Wheels.Distance(at, hub, axle, w.Radius, w.Width);
            return Wheels.Blast(w.Radius, w.Width, w.Tyre, tnt, d, V3.Dot((at - hub).Unit, axle), covered, jet, luck, splinter, Settings.BreachPower);
        }

        public static void Tick()
        {
            // The rubber follows the axle, but does not turn with it.
            for (int i = _flat.Count - 1; i >= 0; i--)
            {
                var w = _flat[i]; if (!w.Node || !w.Rubber || w.Harm == WheelHarm.Off) { _flat.RemoveAt(i); continue; }
                w.Rubber.SetPositionAndRotation(w.Node.position, Upright(w));
            }
            if (_checks.Count == 0) return;
            if (AarController.InAar) { _checks.Clear(); return; }
            long begin = System.Diagnostics.Stopwatch.GetTimestamp();
            while (_checks.Count > 0 && (System.Diagnostics.Stopwatch.GetTimestamp() - begin) * 1000.0 / System.Diagnostics.Stopwatch.Frequency < 0.3)
            {
                var c = _checks.Dequeue(); if (!c.Unit || !c.Wheel.Node || !c.Wheel.Controller || c.Wheel.Harm == WheelHarm.Off) continue;
                float covered = Covered(c.From, c.Wheel, c.Unit.transform.position); var hit = Hit(c.Wheel, c.From, c.Tnt, c.Jet, covered, Random.value, Random.value);
                if (hit.Harm != WheelHarm.None) Apply(c.Unit, c.Wheel, hit, c.From, covered);
            }
        }

        static Quaternion Upright(WheelPart w) => Quaternion.AngleAxis(w.Controller.wheel.steerAngle, w.Controller.transform.up) * w.Controller.transform.rotation;

        static readonly int _plates = LayerMask.GetMask("Penetrable") | RaycastColliderUtils.RAYCAST_LAYER_MASK;

        /// <summary>How far the vehicle stands between an explosion and the near side of a wheel. Skirts and tracks take only a part.</summary>
        static float Covered(Vector3 from, WheelPart w, Vector3 middle)
        {
            var hub = w.Node.position; var axle = w.Out;
            // From the other side of the vehicle: the wheels over there and the belly take nearly all of it, also where the ray slips under.
            if (Vector3.Dot(hub - from, axle) > 1.2f * Vector3.Dot(hub - middle, axle)) return 0.9f;
            float side = Mathf.Sign(Vector3.Dot(from - hub, axle)); var to = hub + axle * (side * w.Width * 0.5f);
            var way = (to - from).normalized; float far = (to - from).magnitude - 0.05f, sheet = 0;
            for (int step = 0; step < 8 && far > 0.05f; step++)
            {
                if (!RaycastColliderUtils.Raycast(new Ray(from, way), out var hit, far, _plates)) break;
                if (!BlastDamage.IsAir(hit.collider) && hit.collider.TryGetComponent<IArmor>(out var a))
                {
                    if (!BlastDamage.IsSheet(a, 0)) return 1;
                    if (!IsRunning(a.Name)) sheet += 0.25f;
                }
                from = hit.point + way * 0.02f; far -= hit.distance + 0.02f;
            }
            return Mathf.Min(0.5f, sheet);
        }

        static bool IsRunning(string name) { string n = (name ?? "").ToLowerInvariant(); return n.Contains("wheel") || n.Contains("tire") || n.Contains("tyre") || n.Contains("track") || n.Contains("sprocket"); }
        static bool IsWheel(string name) { string n = (name ?? "").ToLowerInvariant(); return (n.Contains("wheel") || n.Contains("tire") || n.Contains("tyre")) && !n.Contains("sprocket") && !n.Contains("idler") && !n.Contains("hand") && !n.Contains("spare") && !n.Contains("mount"); }

        /// <summary>A round or heavy fragment met this plate; <paramref name="radius"/> is half its width in metres.</summary>
        public static void Struck(IArmor armor, Vector3 point, Vector3 dir, float radius, bool jet)
        {
            if (!Settings.Wheels || !Settings.Visuals || !IsWheel(armor.Name) || !(armor.Unit is Unit u) || !u) return;
            WheelPart best = null; float near = 0.2f;
            foreach (var w in UnitParts.Of(u).Wheels)
            {
                if (w.Harm == WheelHarm.Off || !w.Node || !w.Controller) continue;
                float d = (float)Wheels.Distance(ArmorState.V(point), ArmorState.V(w.Node.position), ArmorState.V(w.Out), w.Radius * 0.9, w.Width); if (d < near) { near = d; best = w; }
            }
            if (best == null) return;
            var hit = Wheels.Round(best.Tyre, radius, jet, Random.value); if (hit.Harm != WheelHarm.None) Apply(u, best, hit, point - dir * 0.6f, 0);
        }

        /// <summary>Whether this spot is on a tyre or on the rubber around a road wheel, and not on the metal inside it.</summary>
        public static bool IsRubber(IArmor armor, Vector3 point)
        {
            if (!IsWheel(armor.Name) || !(armor.Unit is Unit u) || !u) return false;
            foreach (var w in UnitParts.Of(u).Wheels)
            {
                if (!w.Node) continue; var p = point - w.Node.position; var axle = w.Out; float x = Vector3.Dot(p, axle), r = (p - axle * x).magnitude;
                if (Mathf.Abs(x) < w.Width && r < w.Radius * 1.15f) return r > Wheels.RimM(w.Radius, w.Tyre) * (w.Tyre ? 1.15 : 0.97);
            }
            return false;
        }

        static void Apply(Unit u, WheelPart w, WheelHit hit, Vector3 from, float covered)
        {
            var was = w.Harm; if (hit.Harm < was || hit.Harm == was && (was != WheelHarm.Scarred || ++w.Scars >= MostScars)) return;
            w.Harm = hit.Harm; w.Controller.enabled = true;
            if (w.Tyre && !w.Rubber && hit.Harm != WheelHarm.Off)
            {
                w.Rubber = new GameObject("GhpcDestruction tyre").transform; w.Rubber.SetParent(u.transform, false); w.Rubber.SetPositionAndRotation(w.Node.position, Upright(w)); _flat.Add(w);
            }
            MeshDamage.Wheel(u, w, from, was, hit); Stand(w);
            if (hit.Harm == WheelHarm.Off) { Off++; Lost(u, w); } else if (hit.Harm == WheelHarm.Torn) Torn++; else if (hit.Harm == WheelHarm.Flat) Flat++;
            if (hit.Harm > WheelHarm.Scarred) w.Chassis.Unfreeze(2f, rotationOnly: false);
            if (Settings.Debug) Plugin.Log($"{u.FriendlyName}: wheel {(w.Left ? "left" : "right")} {w.Axle + 1} of {w.Axles} {hit.Harm}, strength {hit.Strength:0.00}, {Wheels.Distance(ArmorState.V(from), ArmorState.V(w.Node.position), ArmorState.V(w.Out), w.Radius, w.Width):0.0} m, covered {covered:0.0}, r {w.Radius:0.00} w {w.Width:0.00}");
        }

        /// <summary>The suspension: a flat tyre stands lower, a bare hub hardly touches the ground, and a swing arm without a wheel carries nothing.</summary>
        static void Stand(WheelPart w)
        {
            foreach (var c in w.Carries)
            {
                if (!c) continue;
                if (w.Tyre) { if (w.Harm > WheelHarm.Scarred) c.Radius = (float)Wheels.StandsM(w.Radius, w.Harm); }
                else if (w.Harm == WheelHarm.Off) { c.spring.maxForce *= SpringLeft; c.damper.unitBumpForce *= SpringLeft; c.damper.unitReboundForce *= SpringLeft; }
            }
        }

        static readonly System.Reflection.FieldInfo _broken = AccessTools.Field(typeof(NwhChassis), "_broken"), _parked = AccessTools.Field(typeof(NwhChassis), "_parkingBrake");

        static void Lost(Unit u, WheelPart w)
        {
            var parts = UnitParts.Of(u); parts.DropWheel(w);
            if (!w.Tyre)
            {
                TrackDamage.Thrown(u, w.Chassis, w.Left); return;
            }
            // The bare end of the axle digs in.
            w.Controller.BrakeTorque = 1e6f; int lost = 0, front = 0;
            foreach (var x in parts.Wheels) if (x.Harm == WheelHarm.Off) { lost++; if (x.Axle == 0) front++; }
            if (Wheels.CanDrive(w.Axles, lost, front) || (bool)_broken.GetValue(w.Chassis)) return;
            w.Chassis.KillDriving(lockedUp: true); _broken.SetValue(w.Chassis, true); _parked.SetValue(w.Chassis, true);
            Plugin.Log($"{u.FriendlyName}: cannot drive any more, {lost} wheels off");
        }
    }
}
