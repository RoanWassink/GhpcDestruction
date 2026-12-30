using System;
using GHPC;
using HarmonyLib;
using UnityEngine;

namespace GhpcDestruction.Runtime
{
    /// <summary>
    /// Makes the game's own thickness functions aware of earlier hits. Everything that asks for armour (darts, jets, spall, squash heads)
    /// then meets the damaged plate, without changing the penetration code itself.
    /// </summary>
    [HarmonyPatch]
    static class ArmorPatches
    {
        /// <summary>UniformArmor.GetLosThickness calls GetNormalThickness; the wound must count once.</summary>
        static int _insideLos;

        [HarmonyPatch(typeof(UniformArmor), nameof(UniformArmor.GetLosThickness))]
        static class UniformLos
        {
            static void Prefix() => _insideLos++;
            static void Postfix(UniformArmor __instance, Vector3 contactPoint, Vector3 surfaceNormal, Vector3 penetrationVector, ref float __result) => Apply(__instance, contactPoint, surfaceNormal, penetrationVector, ref __result);
            static void Finalizer() => _insideLos--;
        }

        [HarmonyPatch(typeof(VariableArmor), nameof(VariableArmor.GetLosThickness))]
        static class VariableLos
        {
            static void Prefix() => _insideLos++;
            static void Postfix(VariableArmor __instance, Vector3 contactPoint, Vector3 surfaceNormal, Vector3 penetrationVector, ref float __result) => Apply(__instance, contactPoint, surfaceNormal, penetrationVector, ref __result);
            static void Finalizer() => _insideLos--;
        }

        [HarmonyPatch(typeof(UniformArmor), nameof(UniformArmor.GetNormalThickness))]
        static class UniformNormal
        {
            static void Postfix(UniformArmor __instance, Vector3 contactPoint, Vector3 surfaceNormal, ref float __result) { if (_insideLos == 0) Apply(__instance, contactPoint, surfaceNormal, -surfaceNormal, ref __result); }
        }

        [HarmonyPatch(typeof(VariableArmor), nameof(VariableArmor.GetNormalThickness))]
        static class VariableNormal
        {
            static void Postfix(VariableArmor __instance, Vector3 contactPoint, Vector3 surfaceNormal, ref float __result) { if (_insideLos == 0) Apply(__instance, contactPoint, surfaceNormal, -surfaceNormal, ref __result); }
        }

        static void Apply(IArmor a, Vector3 point, Vector3 normal, Vector3 path, ref float result)
        {
            if (ArmorState.Bypass || result <= 0f || !Settings.ArmorWear || !ArmorState.Has(a)) return;
            try { result *= ArmorState.Remaining(a, point, path, ArmorState.PhysicalLos(a, point, normal, path)); }
            catch (Exception e) { Plugin.Report("armor wear", e); }
        }
    }
}
