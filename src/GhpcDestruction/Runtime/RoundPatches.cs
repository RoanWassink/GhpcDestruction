using System;
using GHPC;
using GHPC.Effects;
using GHPC.Weapons;
using GHPC.Weaponry;
using GhpcDestruction.Logic;
using HarmonyLib;
using UnityEngine;

namespace GhpcDestruction.Runtime
{
    /// <summary>Follows every round of the game: what it does to the plate it meets, and what its explosive does to everything around it.</summary>
    [HarmonyPatch]
    static class RoundPatches
    {
        static readonly AccessTools.FieldRef<LiveRound, bool> Ricochet = AccessTools.FieldRefAccess<LiveRound, bool>("_ricochet");
        static readonly AccessTools.FieldRef<LiveRound, bool> Heat = AccessTools.FieldRefAccess<LiveRound, bool>("_isHeat");
        static readonly AccessTools.FieldRef<LiveRound, bool> He = AccessTools.FieldRefAccess<LiveRound, bool>("_isHe");
        static readonly AccessTools.FieldRef<LiveRound, bool> Jet = AccessTools.FieldRefAccess<LiveRound, bool>("_jetActive");

        /// <summary>Smaller penetrators (machine guns, spall) leave no lasting damage.</summary>
        const float MinRadius = 0.005f;

        internal struct Hit { public bool Fragment; public IArmor Armor; public float Pen, Speed, LosMm, LosM; public bool Track; }

        internal static float CalibreMm(AmmoType a) => a.Caliber > 0 ? a.Caliber : a.Radius * 2000f;

        /// <summary>Half the width of what makes the hole: the jet of a shaped charge is thin, a shell is as wide as the gun.</summary>
        internal static float Width(LiveRound r) { bool heat = Heat(r); return heat && Jet(r) ? 0.006f : heat || He(r) ? CalibreMm(r.Info) / 2000f : r.Info.Radius; }

        [HarmonyPatch(typeof(LiveRound), "penCheck")]
        static class PenCheck
        {
            static bool Prefix(LiveRound __instance, Collider cObject, Vector3 surfaceNormal, Vector3 roundPath, Vector3 impactPoint, ref bool __result, out Hit __state)
            {
                __state = default; long t = Timing.Start();
                if (!Settings.ArmorWear || AarController.InAar) return true;
                try
                {
                    bool big = !__instance.IsSpall && __instance.Info.Radius >= MinRadius;
                    bool fragment = !big && BlastDamage.IsHeavyFragment(__instance);
                    if (!big && !fragment && !ArmorState.Any) return true;
                    if (!cObject.CompareTag("Penetrable") || !cObject.TryGetComponent<IArmor>(out var armor)) return true;
                    bool heat = Heat(__instance), jet = Jet(__instance);

                    // An intact warhead is as wide as its calibre; its jet is thin.
                    ArmorState.ProjectileRadius = __instance.IsSpall ? 0.003f : heat && !jet ? CalibreMm(__instance.Info) / 2000f : heat ? 0.004f : __instance.Info.Radius;
                    if (ArmorState.Has(armor))
                    {
                        float phys = ArmorState.PhysicalLos(armor, impactPoint, surfaceNormal, roundPath);
                        if (ArmorState.Remaining(armor, impactPoint, roundPath, phys) < 0.03f)
                        {
                            // Straight through an existing hole: nothing to ricochet from, fuse on or shatter against.
                            __instance.transform.position += __instance.transform.forward * 0.01f;
                            __result = true;
                            return false;
                        }
                    }
                    if (fragment && ArmorState.IsPlate(armor)) { __state = new Hit { Armor = armor, Track = true, Fragment = true, Pen = __instance.CurrentPenRating }; return true; }
                    if (!big || !ArmorState.IsPlate(armor)) return true;
                    // The game may set off the warhead inside this very call, so the blast has to know the plate already.
                    BlastDamage.LastContact = new BlastDamage.Contact { Round = __instance, RoundId = __instance.ID, Armor = armor, Point = impactPoint, Normal = surfaceNormal, Frame = Time.frameCount };
                    if (armor.Unit != null && __instance.ShotInfo != null && ReferenceEquals(__instance.ShotInfo.Shooter, armor.Unit)) return true;
                    if (heat && !jet) ArmorState.ProjectileRadius = 0.004f;
                    var threat = heat ? ResistanceType.CE : ResistanceType.KE;
                    __state = new Hit
                    {
                        Armor = armor, Track = true, Pen = heat && !jet ? __instance.Info.RhaPenetration : __instance.CurrentPenRating, Speed = __instance.CurrentSpeed,
                        LosMm = armor.GetLosThickness(threat, impactPoint, surfaceNormal, roundPath, true),
                        LosM = ArmorState.PhysicalLos(armor, impactPoint, surfaceNormal, roundPath)
                    };
                }
                catch (Exception e) { Plugin.Report("hit", e); }
                finally { Timing.Stop(Work.Round, t); }
                return true;
            }

            static void Postfix(LiveRound __instance, Vector3 surfaceNormal, Vector3 roundPath, Vector3 impactPoint, bool __result, Hit __state)
            {
                if (!__state.Track || !(__state.Armor is Component c) || !c) return;
                long t = Timing.Start();
                try
                {
                    if (__state.Fragment)
                    {
                        float size = 0.007f + 0.0005f * __state.Pen;
                        if (__state.Armor.Unit is Unit near && near) TrackDamage.Note(near, impactPoint, 0);
                        if (__state.Pen > 4) WheelDamage.Struck(__state.Armor, impactPoint, roundPath.normalized, size, false);
                        if (__result || size > 0.015f) MeshDamage.Shot(__state.Armor, impactPoint, surfaceNormal, roundPath, size, __result, 0.5f, 0.012f, false, true);
                        return;
                    }
                    var info = __instance.Info; bool heat = Heat(__instance);
                    if (__state.Armor.Unit is Unit hit && hit) TrackDamage.Note(hit, impactPoint, 0);
                    GearDamage.Struck(__state.Armor, impactPoint, roundPath.normalized, Width(__instance), __result);
                    if (!He(__instance) || info.ShortName == AmmoType.AmmoShortName.Ap) WheelDamage.Struck(__state.Armor, impactPoint, roundPath.normalized, heat ? 0.012f : Width(__instance), heat);
                    RoundPath.To(__instance, impactPoint, __state.Armor.Unit as Unit);
                    // An impact-fused shell bursts on the surface; its blast makes the hole, not its body.
                    if (He(__instance) && (info.ImpactFuseTime <= 0f || !__result)) return;
                    if (heat && !Jet(__instance)) return;
                    if (Ricochet(__instance) || __state.Armor.IsEra) { if (Ricochet(__instance)) MeshDamage.Gouge(__state.Armor, impactPoint, surfaceNormal, roundPath, info.Radius); return; }
                    float cal = CalibreMm(info);

                    var type = TypeOf(__instance, heat);
                    var kind = ArmorState.KindOf(__state.Armor);
                    float pen = __result ? Mathf.Max(__state.Pen, __state.LosMm) : Mathf.Min(__state.Pen, __state.LosMm * 0.99f);
                    ArmorState.Add(__state.Armor, impactPoint, roundPath, (p, d) => Ballistics.Hit(p, d, type, kind, info.Radius, cal, __state.Speed, pen, __state.LosMm, __state.LosM));
                    double r = Ballistics.HoleRadius(type, info.Radius, cal, __state.Speed);
                    MeshDamage.Shot(__state.Armor, impactPoint, surfaceNormal, roundPath, (float)r, __result, pen / Mathf.Max(1f, __state.LosMm), __state.LosM, type == Penetrator.Jet);
                    if (Settings.Debug) Plugin.Log($"{info.Name} on {__state.Armor.Name}: pen {__state.Pen:0} of {__state.LosMm:0} mm, {(__result ? "through" : "stopped")}, hole {r * 1000:0} mm");
                }
                catch (Exception e) { Plugin.Report("wound", e); }
                finally { ArmorState.ProjectileRadius = 0.003f; Timing.Stop(Work.Round, t); }
            }
        }

        static Penetrator TypeOf(LiveRound r, bool heat) => heat ? Penetrator.Jet : r.Info.Category == AmmoType.AmmoCategory.Penetrator && r.Info.ShortName == AmmoType.AmmoShortName.Sabot && !StubbyCore(r.Info) ? Penetrator.LongRod : Penetrator.FullBore;

        /// <summary>APDS without fins: a short hard core. It makes a hole its own width, where a long rod wears down and leaves a wider one.</summary>
        static bool StubbyCore(AmmoType a) => a.Name != null && a.Name.IndexOf("APDS", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Darts and bullets get a real hole instead of the sticker of the game, which looks the same on every hit. Scorch marks stay.</summary>
        [HarmonyPatch(typeof(ImpactDecalsManager), nameof(ImpactDecalsManager.CreateImpactDecalOfType))]
        static class ImpactDecal
        {
            static void Postfix(AmmoType ammoType, Vector3 worldPosition, Vector3 projectileForward, GameObject __result)
            {
                if (!__result || ammoType == null) return;
                var kind = ammoType.ImpactDecalDescriptor.DecalCategory;
                bool hole = kind == ImpactDecalsManager.DecalCategory.APFSDS || kind == ImpactDecalsManager.DecalCategory.Bullet;
                // The scorch mark is laid over everything in a deep box. On something as thin as a gun it ends up hanging in the air below it.
                try { if (hole) MeshDamage.Mark(__result, worldPosition); else if (GearDamage.OnTube(worldPosition)) MeshDamage.Hide(__result); else if (__result.transform.parent) Flatten(__result.transform, projectileForward); } catch (Exception e) { Plugin.Report("impact mark", e); }
            }

            /// <summary>
            /// The box of a large shell is over two metres deep. Below a hole it would paint black streaks on the grass under the vehicle, which show once
            /// the wheels in front of them are gone. Half a metre to each side is enough for a turret edge.
            /// </summary>
            static void Flatten(Transform mark, Vector3 along)
            {
                const float deep = 1f; float x = Mathf.Abs(Vector3.Dot(mark.right, along)), y = Mathf.Abs(Vector3.Dot(mark.up, along)), z = Mathf.Abs(Vector3.Dot(mark.forward, along));
                int axis = x > y && x > z ? 0 : y > z ? 1 : 2; float now = Mathf.Abs(mark.lossyScale[axis]); if (now <= deep) return;
                var size = mark.localScale; size[axis] *= deep / now; mark.localScale = size;
            }
        }

        [HarmonyPatch(typeof(LiveRound), "DoExplosiveBlast")]
        static class ExplosiveBlast
        {
            static void Prefix(LiveRound __instance, out bool __state) => __state = !__instance.DidExplosiveBlast;
            static void Postfix(LiveRound __instance, bool __state)
            {
                if (!__state || AarController.InAar) return;
                long t = Timing.Start();
                try { BlastDamage.Explode(__instance, Heat(__instance)); }
                catch (Exception e) { Plugin.Report("blast", e); }
                finally { Timing.Stop(Work.Blast, t); }
            }
        }
    }
}
