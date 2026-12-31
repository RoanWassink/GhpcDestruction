using System;
using GhpcDestruction.Runtime;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(GhpcDestruction.Plugin), "GHPC Destruction", "0.5.2", "Nero")]
[assembly: MelonGame("Radian Simulations LLC", "GHPC")]
// Plugin patches group by group, so one broken group does not take the rest down.
[assembly: HarmonyDontPatchAll]

namespace GhpcDestruction
{
    public sealed class Plugin : MelonMod
    {
        static Plugin _me;
        static int _errors;

        public override void OnInitializeMelon()
        {
            _me = this;
            Settings.Load();
            // Each group stands alone: when a game update breaks one, the others keep working.
            Patch("armor wear", typeof(ArmorPatches));
            Patch("rounds", typeof(RoundPatches));
            Patch("collisions", typeof(CollisionPatches));
            Patch("loose gear", typeof(GearDamage));
            Patch("broken tracks", typeof(TrackDamage));
            Patch("the path of rounds", typeof(RoundPath));
            Patch("the free camera controls", typeof(FreeCamera));
            try { VegetationFix.Apply(HarmonyInstance); }
            catch (Exception e) { LoggerInstance.Error("Could not enable the plant renderer fix, probably because of a game update. The rest of the mod still works. " + e.Message); }
            Warm();
        }

        /// <summary>Compiles everything now. Otherwise the first explosion of a session pays for it, in the middle of a fight.</summary>
        static void Warm()
        {
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
            foreach (var t in typeof(Plugin).Assembly.GetTypes())
            {
                if (t.ContainsGenericParameters) continue;
                foreach (var m in t.GetMethods(all))
                    if (!m.IsAbstract && !m.ContainsGenericParameters) try { m.MethodHandle.GetFunctionPointer(); } catch (Exception) { /* it compiles on first use instead */ }
            }
        }

        void Patch(string what, Type t)
        {
            try { HarmonyInstance.CreateClassProcessor(t).Patch(); foreach (var n in t.GetNestedTypes(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)) HarmonyInstance.CreateClassProcessor(n).Patch(); }
            catch (Exception e) { LoggerInstance.Error("Could not enable " + what + ", probably because of a game update. The rest of the mod still works. " + e.Message); }
        }

        static readonly Action _models = () => { long t = Timing.Start(); try { MeshDamage.Tick(); } catch (Exception e) { Report("mesh damage", e); } finally { Timing.Stop(Work.Mesh, t); } };

        public override void OnUpdate() { LateStep.Keep(_models); long t = Timing.Start(); try { if (Time.timeScale > 0) { BlastDamage.Tick(); GearDamage.Tick(); WheelDamage.Tick(); TrackDamage.Tick(); UnitParts.Prepare(); Puffs.Prepare(); } } catch (Exception e) { Report("fragments", e); } finally { Timing.Stop(Work.Blast, t); } }

        public override void OnSceneWasLoaded(int buildIndex, string sceneName) { ArmorState.Clear(); BlastDamage.Clear(); MeshDamage.Clear(); UnitParts.Clear(); CollisionPatches.Clear(); GearDamage.Clear(); WheelDamage.Clear(); TrackDamage.Clear(); RoundPath.Clear(); try { MeshDamage.Prepare(); } catch (Exception e) { Report("materials", e); } }

        internal static void Log(string s) { if (Settings.Debug) _me.LoggerInstance.Msg(s); }

        /// <summary>A fault in the mod must never break a shot or collision of the game; report the first few and go on.</summary>
        internal static void Report(string where, Exception e) { if (_errors++ < 10) _me.LoggerInstance.Error(where + ": " + e); }
    }
}
