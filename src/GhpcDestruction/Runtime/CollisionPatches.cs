using System;
using System.Collections.Generic;
using GHPC;
using GHPC.PhysicsHelpers;
using GhpcDestruction.Logic;
using HarmonyLib;
using UnityEngine;
using Component = GHPC.Equipment.DestructibleComponent;

namespace GhpcDestruction.Runtime
{
    /// <summary>
    /// Vehicles that run into each other. The game only shocks the drivetrain by sudden braking; this looks at where the two meet, how fast
    /// and how heavy they are. Both vehicles get their own call, so each works out only its own damage.
    /// </summary>
    [HarmonyPatch]
    static class CollisionPatches
    {
        static readonly Dictionary<long, float> _last = new Dictionary<long, float>();
        static readonly float[] _bands = { 0.5f, 0.85f, 1.2f, 1.6f };
        static readonly Collider[] _near = new Collider[256];
        static readonly Dictionary<Component, float> _parts = new Dictionary<Component, float>();
        const float MinOtherMass = 500f, Cooldown = 0.4f;

        public static void Clear() => _last.Clear();

        [HarmonyPatch(typeof(NwhChassis), "OnCollisionEnter")]
        static class Enter
        {
            static void Postfix(NwhChassis __instance, Collision collision)
            {
                if (!Settings.Ramming || AarController.InAar) return;
                long t = Timing.Start();
                try { Crash(__instance, collision); }
                catch (Exception e) { Plugin.Report("collision", e); }
                finally { Timing.Stop(Work.Crash, t); }
            }
        }

        static void Crash(NwhChassis chassis, Collision c)
        {
            var other = c.rigidbody;
            if (other == null || other.mass < MinOtherMass || c.contactCount == 0 || !chassis.TryGetComponent<Rigidbody>(out var own) || !chassis.TryGetComponent<Unit>(out var unit)) return;
            Vector3 point = Vector3.zero, normal = Vector3.zero; int n = c.contactCount;
            for (int i = 0; i < n; i++) { var k = c.GetContact(i); point += k.point; normal += k.normal; }
            point /= n;
            normal = normal.sqrMagnitude > 1e-6f ? normal.normalized : (own.worldCenterOfMass - point).normalized;
            if (Vector3.Dot(normal, own.worldCenterOfMass - point) < 0) normal = -normal;
            float closing = Mathf.Abs(Vector3.Dot(c.relativeVelocity, normal));
            var ram = Ram.Of(closing, own.mass, other.mass);
            if (ram.Specific <= 0) return;
            long key = ((long)chassis.GetInstanceID() << 32) ^ (uint)other.GetInstanceID();
            if (_last.TryGetValue(key, out float t) && Time.time - t < Cooldown) return;
            _last[key] = Time.time;

            float power = Settings.RamPower;
            _parts.Clear();
            IArmor outer = null; float outerDistance = float.MaxValue; RaycastHit outerHit = default;
            int mask = ConstantsAndInfoManager.Instance.LiveRoundLayerMask;
            foreach (float band in _bands)
            {
                int found = RaycastColliderUtils.OverlapSphereNonAlloc(point, band, _near, mask);
                for (int i = 0; i < found; i++)
                    if (_near[i].TryGetComponent<Component>(out var part) && part.Unit == unit && !_parts.ContainsKey(part)) _parts[part] = band == _bands[0] ? 0f : band;
            }
            foreach (var kv in _parts)
            {
                var role = UnitParts.RoleOf(kv.Key.Name);
                if (role == PartRole.Crew || kv.Key.Hidden || kv.Key.IsDestroyed) continue;
                float share = (float)(role == PartRole.External ? ram.External(kv.Value, power) : ram.Internal(kv.Value, power));
                if (share > 0.01f) { kv.Key.ApplyBlastShockDamage(share); if (kv.Key.IsDestroyed) GearDamage.Rammed(unit, kv.Key, point, normal, closing); Plugin.Log($"  {unit.FriendlyName}: {kv.Key.Name} -{share * 100:0}%"); }
            }
            float crew = (float)ram.Crew(power);
            if (crew > 0.01f) foreach (var m in UnitParts.Of(unit).Crew) if (m && !m.IsDestroyed) m.ApplyBlastShockDamage(crew * UnityEngine.Random.Range(0.5f, 1f));

            // The plate that took the blow: look from outside towards the vehicle.
            var ray = new Ray(point - normal * 0.6f, normal);
            for (int i = 0; i < 6; i++)
            {
                if (!RaycastColliderUtils.Raycast(ray, out var hit, 1.4f, mask)) break;
                if (hit.collider.TryGetComponent<IArmor>(out var a) && ReferenceEquals(a.Unit, unit) && ArmorState.IsPlate(a)) { outer = a; outerHit = hit; outerDistance = hit.distance; break; }
                ray.origin = hit.point + normal * 0.01f;
            }
            if (outer != null && outerDistance < 1.4f)
            {
                float mm = ArmorState.NormalMm(outer, outerHit.point, outerHit.normal);
                float depth = (float)ram.DentDepthM(mm) * Mathf.Sqrt(power), radius = (float)ram.DentRadiusM;
                double loss = ram.PlateLoss(mm);
                if (loss > 0.02 && Settings.ArmorWear)
                {
                    float phys = ArmorState.PhysicalLos(outer, outerHit.point, outerHit.normal, -outerHit.normal);
                    ArmorState.Add(outer, outerHit.point, -outerHit.normal, (p, d) => new Wound(p, d, 0, phys * 1.2 + 0.01, radius, loss));
                }
                if (depth > 0.004f && !BlastDamage.OnTube(outer, outerHit.point)) MeshDamage.Dent(outer, outerHit.point, outerHit.normal, radius, depth);
            }
            if (Settings.Debug) Plugin.Log($"{unit.FriendlyName} ({own.mass:0} kg) hit by {other.name} ({other.mass:0} kg) at {closing:0.0} m/s: {ram.Specific:0} J/kg, dv {ram.DeltaV:0.0}, plate {(outer == null ? "-" : outer.Name)}");
        }
    }
}
