using System;
using System.Linq;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace GhpcDestruction.Runtime
{
    /// <summary>
    /// Runs the work on the models after all scripts of a frame, right before Unity bends models on bones into shape. Unity does not draw a
    /// model that changed size since it was last bent. The game draws its thermal sight from a script, so a model that changed earlier in the
    /// frame was missing there until the next one: you looked straight into the turret.
    /// </summary>
    static class LateStep
    {
        static Action _work; static int _last; static bool _impossible;

        /// <summary>Every frame, from the normal update: makes sure the step is there. Another mod can put back the loop without it.</summary>
        public static void Keep(Action work)
        {
            _work = work;
            if (_impossible) { work(); return; }
            if (Time.frameCount <= _last + 3) return;
            _last = Time.frameCount;
            try { _impossible = !Insert(); } catch (Exception e) { _impossible = true; Plugin.Report("late step", e); }
        }

        static void Run() { _last = Time.frameCount; _work?.Invoke(); }

        static bool Insert()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop(); var parts = loop.subSystemList; int i = parts == null ? -1 : Array.FindIndex(parts, p => p.type == typeof(PostLateUpdate));
            if (i < 0) return false;
            var steps = (parts[i].subSystemList ?? new PlayerLoopSystem[0]).Where(s => s.type != typeof(LateStep));
            parts[i].subSystemList = new[] { new PlayerLoopSystem { type = typeof(LateStep), updateDelegate = Run } }.Concat(steps).ToArray();
            PlayerLoop.SetPlayerLoop(loop);
            return true;
        }
    }
}
