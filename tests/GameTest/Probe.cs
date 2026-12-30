using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GHPC;
using GHPC.State;
using GHPC.Vehicle;
using GHPC.Weaponry;
using MelonLoader;
using UnityEngine;
using UnityEngine.SceneManagement;

[assembly: MelonInfo(typeof(GhpcDestruction.GameTest.GameTestMod), "GHPC Destruction GameTest", "0.1.0", "Nero")]
[assembly: MelonGame("Radian Simulations LLC", "GHPC")]

namespace GhpcDestruction.GameTest
{
    /// <summary>Drives the game without a window: loads a mission, runs a scenario, writes results and quits.</summary>
    public sealed class GameTestMod : MelonMod
    {
        internal static string OutDir => Environment.GetEnvironmentVariable("GHPC_TEST_OUT") ?? ".";
        static string Mission => Environment.GetEnvironmentVariable("GHPC_TEST_MISSION") ?? "TankRange01_Scene,TR01_M1_Range";
        static string Scenario => Environment.GetEnvironmentVariable("GHPC_TEST_SCENARIO") ?? "probe";
        bool _started, _ready;

        static bool Winter => Environment.GetEnvironmentVariable("GHPC_TEST_WINTER") == "1";
        /// <summary>The test range has no season of its own, so this does what the game does for a winter mission.</summary>
        static void Snow()
        {
            var w = GHPC.World.Weather.Instance;
            if (w) { w.IsWinter = true; w.ForceWinter(); }
            GHPC.World.Weather.ForceSnowShaderActive();
        }

        public override void OnInitializeMelon()
        {
            LoggerInstance.Msg("scenario=" + Scenario + " mission=" + Mission + " winter=" + Winter + " headlessFixes=" + HeadlessFixes.Apply(HarmonyInstance));
        }

        public override void OnUpdate() { Battle.Tick(); Silence.Apply(); }

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            LoggerInstance.Msg("scene " + buildIndex + " " + sceneName);
            if (_started && sceneName == Mission.Split(',')[1])
                StateController.RunOrDefer(GameState.GameReady, new GameStateEventHandler(_ => { _ready = true; return Empty(); }), GameStatePriority.Lowest);
            if (_started || !sceneName.StartsWith("MainMenu", StringComparison.Ordinal)) return;
            _started = true;
            MelonCoroutines.Start(Run());
        }

        IEnumerator Run()
        {
            yield return new WaitForSeconds(1f);
            var sc = UnityEngine.Object.FindObjectOfType<SceneController>();
            if (sc == null) { Finish("no SceneController", 2); yield break; }
            // Same statics the mission menu sets, minus the save-file update, so a test run never touches player progress.
            SceneController.TargetSpawningFaction = Faction.Blue;
            GHPC.Mission.DynamicMissionComposer.CampaignMode = false;
            GHPC.Mission.DynamicMissionComposer.DynamicMission = true;
            GHPC.Mission.DynamicMissionComposer.NeedsFlexMissionSetup = true;
            GHPC.Mission.DynamicMissionComposer.CurrentMissionNameKey = Mission.Split(',')[1];
            sc.LoadSceneByMission(ResolveMission(Mission));
            float t0 = Time.realtimeSinceStartup;
            while (!_ready && Time.realtimeSinceStartup - t0 < 50f) yield return null;
            if (!_ready) { Finish("mission never became ready", 3); yield break; }
            if (Winter) Snow();
            yield return new WaitForSeconds(3f);
            LoggerInstance.Msg("mission ready after " + (Time.realtimeSinceStartup - t0).ToString("0.0") + " s, weather " + (bool)GHPC.World.Weather.Instance + ", snow " + Shader.GetGlobalFloat("_Global_SnowLevel"));
            if (Winter && Shader.GetGlobalFloat("_Global_SnowLevel") < 0.5f) { Finish("no snow in a winter test", 5); yield break; }
            string err = null;
            var player = GHPC.Player.PlayerInput.Instance.CurrentPlayerUnit.transform; var origin = player.position;
            if (Scenario == "probe")
            {
                List<Vehicle> test = null;
                try { test = ArmorProbe.Spawn(origin); } catch (Exception e) { err = e.ToString(); }
                yield return new WaitForSeconds(3f);
                try { Probe.Dump(Path.Combine(OutDir, "probe.txt")); ArmorProbe.Dump(Path.Combine(OutDir, "armor.txt")); File.WriteAllText(Path.Combine(OutDir, "readback.txt"), ArmorProbe.Readback(test)); } catch (Exception e) { err = e.ToString(); }
            }
            else
            {
                // Run the steps by hand so that an exception ends the test with a message instead of hanging it.
                var stack = new Stack<IEnumerator>(); stack.Push(Scenarios.Run(Scenario, origin, player));
                while (stack.Count > 0 && err == null)
                {
                    object next = null; bool more = false;
                    try { more = stack.Peek().MoveNext(); if (more) next = stack.Peek().Current; } catch (Exception e) { err = e.ToString(); }
                    if (err != null) { Scenarios.Report(); break; }
                    if (!more) stack.Pop(); else if (next is IEnumerator inner) stack.Push(inner); else yield return next;
                }
                err = err ?? Scenarios.Outcome;
            }
            Finish(err ?? "ok", err == null ? 0 : 4);
        }

        /// <summary>"TerrainScene,MissionScene" by name; build indices shift between game versions.</summary>
        static string ResolveMission(string spec)
        {
            var p = spec.Split(',');
            for (int i = 0; i < SceneManager.sceneCountInBuildSettings; i++)
                if (Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(i)) == p[0]) return i + "," + p[1];
            return spec;
        }

        static IEnumerator Empty() { yield break; }

        void Finish(string msg, int code)
        {
            LoggerInstance.Msg("RESULT " + code + " " + msg);
            File.WriteAllText(Path.Combine(OutDir, "result.txt"), code + "\n" + msg + "\n");
            Application.Quit(code);
        }
    }

    static class Probe
    {
        public static void Dump(string path)
        {
            var sb = new StringBuilder();
            foreach (var a in GHPC.Mission.UnitSpawner.Instance.PrefabLookup.AllUnits) sb.AppendLine("SPAWNABLE " + a.Name + " " + a.Class);
            var units = UnityEngine.Object.FindObjectsOfType<Vehicle>();
            sb.AppendLine("graphics=" + SystemInfo.graphicsDeviceType + " " + SystemInfo.graphicsDeviceName + " units=" + units.Length);
            foreach (var g in units.GroupBy(u => u.FriendlyName))
            {
                var u = g.First();
                sb.AppendLine().AppendLine("=== UNIT " + g.Key + " x" + g.Count() + " unique=" + u.UniqueName + " pos=" + u.transform.position + " rbmass=" + (u.GetComponent<Rigidbody>()?.mass ?? -1));
                foreach (var r in u.GetComponentsInChildren<Renderer>(true))
                {
                    Mesh m = null; string kind = r.GetType().Name;
                    if (r is SkinnedMeshRenderer smr) m = smr.sharedMesh;
                    else { var mf = r.GetComponent<MeshFilter>(); if (mf) m = mf.sharedMesh; }
                    if (m == null || m.vertexCount < 200) continue;
                    var attrs = string.Join(",", m.GetVertexAttributes().Select(a => a.attribute + ":" + a.format + a.dimension + "@" + a.stream));
                    sb.AppendLine("R " + kind + " en=" + r.enabled + "/" + r.gameObject.activeInHierarchy + " layer=" + r.gameObject.layer + " read=" + m.isReadable + " v=" + m.vertexCount + " sub=" + m.subMeshCount + " idx=" + m.indexFormat + " size=" + m.bounds.size + " batched=" + r.isPartOfStaticBatch + " aar=" + (r.GetComponentInParent<AarVisual>() != null) + " | " + PathOf(r.transform, u.transform) + " | " + m.name + " | " + string.Join(";", r.sharedMaterials.Where(x => x).Select(x => x.name + "<" + x.shader.name + ">")) + " | " + attrs);
                }
                foreach (var a in u.GetComponentsInChildren<Component>(true).OfType<IArmor>().Take(80))
                {
                    var c = ((Component)a).GetComponent<Collider>();
                    var mc = c as MeshCollider;
                    sb.AppendLine("A " + a.GetType().Name + " '" + a.Name + "' sabot=" + a.SabotRha.ToString("0") + " heat=" + a.HeatRha.ToString("0") + " type=" + (a.ArmorType ? a.ArmorType.name : "-") + " era=" + a.IsEra + " slat=" + a.IsSlatArmor + " layer=" + ((Component)a).gameObject.layer + " tag=" + ((Component)a).tag + " col=" + (c ? c.GetType().Name : "none") + (mc && mc.sharedMesh ? " read=" + mc.sharedMesh.isReadable + " v=" + mc.sharedMesh.vertexCount : "") + " | " + PathOf(((Component)a).transform, u.transform));
                }
                foreach (var d in u.GetComponentsInChildren<GHPC.Equipment.DestructibleComponent>(true))
                    sb.AppendLine("D '" + d.Name + "' hp=" + d.Health + " thr=" + d.DamageThreshold + " press=" + d.PressureTolerance + " | " + PathOf(d.transform, u.transform));
                foreach (var d in u.GetComponentsInChildren<GHPC.Effects.DetachableParent>(true))
                    sb.AppendLine("T '" + d.name + "' mass=" + d.MassKg + " op=" + d.OverpressureTrigger + " | " + PathOf(d.transform, u.transform));
                foreach (var c in u.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger && c.gameObject.layer != 0 || c.attachedRigidbody && !c.isTrigger).GroupBy(c => c.gameObject.layer))
                    sb.AppendLine("C layer=" + c.Key + " " + LayerMask.LayerToName(c.Key) + " n=" + c.Count() + " e.g. " + string.Join(", ", c.Take(4).Select(x => x.name + ":" + x.GetType().Name)));
                var broker = u.InfoBroker?.BlastDamageRouter;
                if (broker != null) foreach (var b in broker.BlastableItems.Where(b => b.Component && b.Tuning)) sb.AppendLine("B '" + b.Component.Name + "' op=" + b.Tuning.DamageByOverpressure + "/" + b.Tuning.OverpressureDamageThreshold + "/" + b.Tuning.OverpressureTolerance + " frag=" + b.Tuning.DamageByFrag + "/" + b.Tuning.FragDamageThreshold + " shock=" + b.Tuning.DamageByShock + "/" + b.Tuning.TntToShockDistanceForFullDamage + "/" + b.Tuning.TntToShockDistanceForNoDamage + "/" + b.Tuning.FlatBoostToShockDistances);
            }
            sb.AppendLine().AppendLine("=== AMMO");
            foreach (var a in Resources.FindObjectsOfTypeAll<AmmoCodexScriptable>().Select(x => x.AmmoType).OrderBy(x => x.Name))
                sb.AppendLine(string.Join("\t", new object[] { a.Name, a.Category, a.ShortName, "pen=" + a.RhaPenetration, "tnt=" + a.TntEquivalentKg, "cal=" + a.Caliber, "r=" + a.Radius, "m=" + a.Mass, "v=" + a.MuzzleVelocity, "guid=" + a.Guidance, "fuse=" + a.RhaToFuse + "/" + a.ImpactFuseTime, "scab=" + a.DoScabEffect, "alw=" + a.AlwaysProduceBlast, "dsc=" + a.DetonateSpallCount, "tandem=" + a.Tandem }));
            File.WriteAllText(path, sb.ToString());
        }

        internal static string PathOf(Transform t, Transform root)
        {
            var s = t.name; int n = 0;
            while (t.parent && t.parent != root && n++ < 12) { t = t.parent; s = t.name + "/" + s; }
            return s;
        }
    }
}
