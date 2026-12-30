using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using GHPC;
using GHPC.Effects;
using GHPC.Utility;
using GHPC.Vehicle;
using GHPC.Weapons;
using HarmonyLib;
using UnityEngine;
using Random = UnityEngine.Random;

namespace GhpcDestruction.GameTest
{
    /// <summary>
    /// A busy fight on the clock: twelve vehicles close together under artillery, missiles, darts and rapid fire, always in the same order.
    /// Every frame is timed, with the share of the mod and of the game's own rounds. Compare with a run without the mod.
    /// </summary>
    static class Battle
    {
        sealed class Frame { public string Phase; public float At; public double Ms, Rounds; public double[] Mod = new double[4]; public int Gc, Shots; }

        static readonly List<Frame> _frames = new List<Frame>(20000);
        static readonly Stopwatch _clock = Stopwatch.StartNew();
        static double _last, _rounds; static long _t; static int _gc, _shots; static string _phase; static double[] _mod;

        /// <summary>Called once per frame, always at the same point of the frame.</summary>
        public static void Tick()
        {
            double now = _clock.Elapsed.TotalMilliseconds;
            if (_phase != null)
            {
                var f = new Frame { Phase = _phase, At = Time.time, Ms = now - _last, Rounds = _rounds, Gc = GC.CollectionCount(0) - _gc, Shots = _shots };
                if (_mod != null) Array.Copy(_mod, f.Mod, 4);
                _frames.Add(f);
            }
            if (_mod != null) Array.Clear(_mod, 0, _mod.Length);
            _last = now; _rounds = 0; _shots = 0; _gc = GC.CollectionCount(0);
        }

        static void Before() => _t = Stopwatch.GetTimestamp();
        static void After() => _rounds += (Stopwatch.GetTimestamp() - _t) * 1000.0 / Stopwatch.Frequency;

        public static IEnumerator Run(Vector3 origin, Transform player, bool onlyStart = false)
        {
            var h = new HarmonyLib.Harmony("GhpcDestruction.GameTest.battle");
            h.Patch(AccessTools.Method(typeof(LiveRoundBatchHandler), "Update"), new HarmonyMethod(typeof(Battle), nameof(Before)), new HarmonyMethod(typeof(Battle), nameof(After)));
            if (Scenarios.Mod) _mod = (double[])AccessTools.Field(Scenarios._state.Assembly.GetType("GhpcDestruction.Runtime.Timing"), "Milliseconds").GetValue(null);
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; Application.runInBackground = true;
            Random.InitState(12345);

            var cars = new List<Vehicle>();
            string[] names = { "T72M1", "BMP2", "M1IP", "T55A", "M113", "T80B", "BMP2", "T72M1", "M60A3TTS", "M113", "T55A", "BMP1" };
            for (int i = 0; i < names.Length; i++) cars.Add(Scenarios.Spawn(names[i], at: origin + player.forward * (70 + i / 4 * 15) + player.right * ((i % 4 - 1.5f) * 15)));
            foreach (var c in cars) c.GetComponent<NwhChassis>()?.Unfreeze(1.5f, rotationOnly: false);
            yield return new WaitForSeconds(4f);
            if (Scenarios.Mod) foreach (var c in cars.GroupBy(x => x.FriendlyName).Select(g => g.First()))
            {
                var parts = AccessTools.Method(Scenarios._state.Assembly.GetType("GhpcDestruction.Runtime.UnitParts"), "Of").Invoke(null, new object[] { c });
                var known = ((IEnumerable)AccessTools.Property(parts.GetType(), "Compartments").GetValue(parts)).Cast<Compartment>().Select(x => x.Name).OrderBy(x => x).ToList();
                var all = UnityEngine.Object.FindObjectsOfType<Compartment>().Where(x => CodeUtils.FindComponentInParentFollowAware<Unit>(x.transform) == c).Select(x => x.Name).OrderBy(x => x).ToList();
                Scenarios.Expect(!all.Except(known).Any() && known.Count >= all.Count && known.Count > 0, $"compartments of {c.FriendlyName} are complete ({string.Join(", ", known)} | {string.Join(", ", all)})");
            }
            GC.Collect();

            // The first explosion of a mission loads effects of the game itself; that is not what this measures.
            yield return Phase("warm-up", null, 1f);
            Shell(origin + player.forward * 250); Scenarios.Fire("9M112 Kobra", origin + player.forward * 200 + Vector3.up * 40, origin + player.forward * 260);
            yield return new WaitForSeconds(3f);
            if (onlyStart) yield break;
            yield return Phase("calm", null, 2f);
            yield return Phase("fight", Fight(cars), 0);
            yield return Phase("after", null, 2f);

            // A battery that lands in one frame, on vehicles that were never hit.
            var fresh = new List<Vehicle>();
            for (int i = 0; i < 6; i++) fresh.Add(Scenarios.Spawn(names[i], at: origin + player.forward * (150 + i / 3 * 12) + player.right * ((i % 3 - 1f) * 12)));
            foreach (var c in fresh) c.GetComponent<NwhChassis>()?.Unfreeze(1.5f, rotationOnly: false);
            yield return new WaitForSeconds(3f);
            yield return Phase("salvo", Salvo(fresh), 0);
            _phase = null;
            Write();
        }

        /// <summary>
        /// Stability, not speed: heavy shells among trees, no vehicles near. The game takes felled trees out of a list that its own rendering
        /// thread walks through, and sometimes crashes on it. Run this with and without the mod and count.
        /// </summary>
        public static IEnumerator Shells(Vector3 origin, Transform player)
        {
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; Application.runInBackground = true;
            var rnd = new System.Random(3); int frames = Time.frameCount; float t0 = Time.time; int n = 0;
            for (; n < 60; n++)
            {
                Shell(origin + player.forward * (250 + (n == 0 ? 0 : (float)rnd.NextDouble() * 160 - 60)) + player.right * (n == 0 ? 0 : (float)rnd.NextDouble() * 240 - 120));
                yield return new WaitForSeconds(0.25f);
            }
            yield return new WaitForSeconds(2f);
            Scenarios.Out.AppendLine($"{n} shells, {(Time.frameCount - frames) / (Time.time - t0):0} frames per second");
        }

        static IEnumerator Phase(string name, IEnumerator what, float seconds)
        {
            _phase = name;
            if (what != null) yield return what; else yield return new WaitForSeconds(seconds);
            _phase = null; yield return null;
        }

        static void Shell(Vector3 aim) { Scenarios.Fire("155mm HE shell", aim + Vector3.up * 70 + Vector3.forward * 8, aim, 330); _shots++; }

        static IEnumerator Fight(List<Vehicle> cars)
        {
            var rnd = new System.Random(7);
            float t0 = Time.time, shell = 0.2f, missile = 0.6f, dart = 0.4f, burst = 0.1f; int gun = 0;
            Vector3 On(Vehicle v, float y) => v.transform.TransformPoint(new Vector3(0, y, (float)rnd.NextDouble() * 3 - 1.5f));
            Vector3 From(Vector3 at) { double a = rnd.NextDouble() * Math.PI * 2; return at + new Vector3((float)Math.Cos(a) * 60, 6f, (float)Math.Sin(a) * 60); }
            while (Time.time - t0 < 12)
            {
                float t = Time.time - t0;
                if (t >= shell) { shell += 0.7f; var v = cars[rnd.Next(cars.Count)]; Shell(v.transform.position + new Vector3((float)rnd.NextDouble() * 8 - 4, 0.8f, (float)rnd.NextDouble() * 8 - 4)); }
                if (t >= missile) { missile += 1.1f; var at = On(cars[rnd.Next(cars.Count)], 1.2f); Scenarios.Fire(rnd.Next(2) == 0 ? "9M112 Kobra" : "M456A2 HEAT-FS-T", From(at), at); _shots++; }
                if (t >= dart) { dart += 0.5f; var at = On(cars[rnd.Next(cars.Count)], 1.2f); Scenarios.Fire("3BM15 APFSDS-T", From(at), at); _shots++; }
                // Ten rounds of heavy machine gun, then a pause: these also dig holes.
                if (t >= burst) { burst += ++gun % 10 == 0 ? 0.8f : 0.1f; var at = On(cars[gun / 10 % cars.Count], 1.3f); Scenarios.Fire("B-32 API", From(at), at); _shots++; }
                yield return null;
            }
        }

        static IEnumerator Salvo(List<Vehicle> cars)
        {
            foreach (var c in cars) Shell(c.transform.position + new Vector3(1.2f, 1.2f, -1.5f));
            yield return new WaitForSeconds(3f);
            foreach (var c in cars) Shell(c.transform.position + new Vector3(-3f, 0.3f, 1f));
            yield return new WaitForSeconds(3f);
        }

        static void Write()
        {
            var o = Scenarios.Out;
            o.AppendLine($"screen={Screen.width}x{Screen.height} batch={Application.isBatchMode} gpu={SystemInfo.graphicsDeviceName} incrementalGC={UnityEngine.Scripting.GarbageCollector.isIncremental}");
            o.AppendLine("phase      frames   avg    p50    p95    p99    max  | >16.7 >33 >50 | mod: total  worst frame | mesh worst  blast worst  round worst | rounds total worst | gc");
            foreach (var g in _frames.GroupBy(f => f.Phase))
            {
                var ms = g.Select(f => f.Ms).OrderBy(x => x).ToArray(); double P(double q) => ms[Math.Min(ms.Length - 1, (int)(q * ms.Length))];
                o.AppendLine(string.Format("{0,-9} {1,7} {2,6:0.00} {3,6:0.00} {4,6:0.00} {5,6:0.00} {6,6:0.0} | {7,4} {8,4} {9,3} | {10,9:0.0} {11,9:0.00} | {12,9:0.00} {13,9:0.00} {14,9:0.00} | {15,9:0.0} {16,8:0.00} | {17}",
                    g.Key, ms.Length, ms.Average(), P(0.5), P(0.95), P(0.99), ms.Last(), ms.Count(x => x > 16.7), ms.Count(x => x > 33.3), ms.Count(x => x > 50),
                    g.Sum(f => f.Mod.Sum()), g.Max(f => f.Mod.Sum()), g.Max(f => f.Mod[0]), g.Max(f => f.Mod[1]), g.Max(f => f.Mod[2]), g.Sum(f => f.Rounds), g.Max(f => f.Rounds), g.Sum(f => f.Gc)));
            }
            o.AppendLine("slowest frames of fight and salvo:");
            foreach (var f in _frames.Where(f => f.Phase == "fight" || f.Phase == "salvo").OrderByDescending(f => f.Ms).Take(15))
                o.AppendLine($"  {f.Phase} t={f.At:0.00} {f.Ms:0.0} ms: mesh {f.Mod[0]:0.0}, blast {f.Mod[1]:0.0}, round {f.Mod[2]:0.0}, rounds in total {f.Rounds:0.0}, gc {f.Gc}, shots {f.Shots}");
            var csv = new StringBuilder("phase,time,ms,mesh,blast,round,crash,rounds,gc\n");
            foreach (var f in _frames) csv.AppendLine(FormattableString.Invariant($"{f.Phase},{f.At:0.000},{f.Ms:0.000},{f.Mod[0]:0.000},{f.Mod[1]:0.000},{f.Mod[2]:0.000},{f.Mod[3]:0.000},{f.Rounds:0.000},{f.Gc}"));
            File.WriteAllText(Path.Combine(GameTestMod.OutDir, "frames.csv"), csv.ToString());
        }
    }
}
