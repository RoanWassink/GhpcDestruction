using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;

namespace GhpcDestruction.Runtime
{
    /// <summary>
    /// Works around a fault of the game that heavy shells bring out. Grass and trees are drawn by InstancedMeshRenderer, with a thread of its
    /// own. That thread walks through the list of plants to remove and frees their memory, while a falling tree adds to the same list from the
    /// game's thread. The walk then breaks off before the freed entries are crossed out, the next frame frees them again, and the game crashes
    /// some moments later in an unrelated place. Here every change waits until that thread is idle.
    /// </summary>
    static class VegetationFix
    {
        static readonly Type Plants = AccessTools.TypeByName("GHPC.Rendering.Instancing.InstancedMeshRenderer");
        static readonly FieldInfo Current = AccessTools.Field(Plants, "singletonCurrent"), Done = AccessTools.Field(Plants, "procThreadHandleDeferredEnd");
        static readonly Queue<(MethodBase Method, object Info)> _later = new Queue<(MethodBase, object)>();
        static object _of; static EventWaitHandle _done; static bool _flushing;

        /// <summary>For the test bed: changes that would have come in while the thread was busy.</summary>
        public static int Postponed;

        public static void Apply(HarmonyLib.Harmony h)
        {
            var change = Plants.GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Where(m => m.Name == "RegisterInstance" || m.Name == "RegisterInstances" || m.Name == "DeregisterInstance").ToList();
            var start = AccessTools.Method(Plants, "PrepareAndScheduleCollection");
            if (change.Count != 4 || start == null || Current == null || Done == null) throw new MissingMemberException("the plant renderer has changed");
            // The flush first: without it, postponed changes would never arrive.
            h.Patch(start, prefix: new HarmonyMethod(typeof(VegetationFix), nameof(Flush)));
            foreach (var m in change) h.Patch(m, prefix: new HarmonyMethod(typeof(VegetationFix), nameof(Hold)));
        }

        /// <summary>Only the game's thread starts the other one, so once idle it stays idle for the rest of the call.</summary>
        static bool Idle(int wait)
        {
            var now = Current.GetValue(null);
            if (now == null) return true;
            if (!ReferenceEquals(now, _of)) { _of = now; _done = (EventWaitHandle)Done.GetValue(now); }
            return _done == null || _done.WaitOne(wait);
        }

        static bool Hold(MethodBase __originalMethod, object __0)
        {
            try
            {
                if (_flushing || _later.Count == 0 && Idle(0)) return true;
                _later.Enqueue((__originalMethod, __0)); Postponed++;
                return false;
            }
            catch (Exception e) { Plugin.Report("plants", e); return true; }
        }

        /// <summary>Runs just before the game starts its thread again; the game waits for the thread at this point anyway.</summary>
        static void Flush()
        {
            if (_later.Count == 0) return;
            _flushing = true;
            try
            {
                if (!Idle(50)) return;
                while (_later.Count > 0) { var (m, info) = _later.Dequeue(); m.Invoke(null, new[] { info }); }
            }
            catch (Exception e) { Plugin.Report("plants", e); }
            finally { _flushing = false; }
        }
    }
}
