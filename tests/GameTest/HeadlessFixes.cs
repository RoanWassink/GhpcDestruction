using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace GhpcDestruction.GameTest
{
    /// <summary>
    /// Test bed only. Unity never resumes WaitForEndOfFrame in -batchmode, and the game's state machine waits on it.
    /// Every place that creates one gets "null" (next frame) instead.
    /// </summary>
    static class HeadlessFixes
    {
        static readonly ConstructorInfo Ctor = AccessTools.Constructor(typeof(WaitForEndOfFrame));

        static readonly string[] Types =
        {
            "GHPC.State.StateController", "GHPC.Mission.MissionSceneMeta", "GHPC.Mission.MissionInitializer", "GHPC.UI.SimpleMapIcon",
            "GHPC.Equipment.Optics.UsableOptic", "GHPC.AI.Squads.SquadData", "GHPC.Effects.Voices.CrewVoiceHandler", "GlobalNonJitter",
            "GHPC.Event.FactionLostUnitsTrigger", "GHPC.Event.FactionUnitsStoppedTrigger", "GHPC.Event.GroupLostUnitsTrigger",
            "GHPC.Event.PlatoonLostUnitsTrigger", "GHPC.Event.SquadLostUnitsTrigger", "GHPC.Event.UnitsImmobilizedTrigger",
        };

        public static int Apply(HarmonyLib.Harmony h)
        {
            var asm = typeof(GHPC.Unit).Assembly;
            var fix = new HarmonyMethod(typeof(HeadlessFixes), nameof(Transpile));
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            int n = 0;
            foreach (var name in Types)
            {
                var t = asm.GetType(name);
                if (t == null) continue;
                var methods = t.GetConstructors(all).Where(c => !c.IsStatic).Cast<MethodBase>()
                    .Concat(t.GetMethods(all).Where(m => m.Name == "Awake"))
                    .Concat(t.GetNestedTypes(all).Select(x => (MethodBase)x.GetMethod("MoveNext", all)));
                foreach (var m in methods)
                {
                    if (m == null || m.IsAbstract || m.ContainsGenericParameters) continue;
                    if (!PatchProcessor.GetOriginalInstructions(m).Any(IsWait)) continue;
                    h.Patch(m, transpiler: fix); n++;
                }
            }
            AccessTools.Field(typeof(GHPC.Utility.CodeUtils), "WAIT_END_FRAME").SetValue(null, null);
            return n;
        }

        static bool IsWait(CodeInstruction c) => c.opcode == OpCodes.Newobj && Equals(c.operand, Ctor);

        static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> code)
        {
            foreach (var c in code)
            {
                if (IsWait(c)) { c.opcode = OpCodes.Ldnull; c.operand = null; }
                yield return c;
            }
        }
    }
}
