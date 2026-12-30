using System;
using System.Collections.Generic;
using GHPC;
using GHPC.Effects;
using GHPC.Vehicle;
using GHPC.Weapons;
using GHPC.World;
using GhpcDestruction.Logic;
using HarmonyLib;
using UnityEngine;

namespace GhpcDestruction.Runtime
{
    /// <summary>
    /// Follows rounds through the air, piece by piece, and finds the loose gear on their way. The game knows nothing about bags and nets: a round
    /// only meets something when it meets armour, so one that goes through a bag and flies on would leave no trace.
    /// </summary>
    [HarmonyPatch]
    static class RoundPath
    {
        /// <summary>Holes of rifle calibre are too small to see.</summary>
        const float Smallest = 0.0055f;
        /// <summary>Gear is never further than this from the middle of its vehicle, and a bit past the armour it may still hang on it.</summary>
        const float Wide = 7, Past = 0.04f;

        // Rounds move one after the other, so there is only one to keep.
        static LiveRound _round; static Vector3 _from; static float _radius;
        static Vector3[] _centres = new Vector3[0]; static Vehicle[] _vehicles = new Vehicle[0]; static int _count, _frame = -1;
        static readonly List<GearPart> _crossed = new List<GearPart>();
        /// <summary>For the test bed: pieces of a path that went through the box around some gear.</summary>
        public static int Crossings;

        public static void Clear() { _round = null; _count = 0; _frame = -1; Array.Clear(_vehicles, 0, _vehicles.Length); }

        [HarmonyPatch(typeof(LiveRound), "DoUpdateImpl")]
        static class Fly
        {
            static void Prefix(LiveRound __instance)
            {
                _round = null;
                if (__instance.IsSpall || !Settings.Gear || !Settings.Visuals) return;
                long t = Timing.Start();
                try
                {
                    var info = __instance.Info; if (info == null || AarController.InAar) return;
                    _radius = RoundPatches.Width(__instance); if (_radius < Smallest) return;
                    _round = __instance; _from = __instance.transform.position;
                }
                catch (Exception e) { Plugin.Report("path", e); }
                finally { Timing.Stop(Work.Round, t); }
            }
            static void Postfix(LiveRound __instance)
            {
                if (_round == null) return;
                try { To(__instance, __instance.transform.position, null); } catch (Exception e) { Plugin.Report("path", e); } finally { _round = null; }
            }
        }

        /// <summary>The round has come this far. <paramref name="met"/> is the vehicle whose armour it met there, if any.</summary>
        public static void To(LiveRound round, Vector3 end, Unit met)
        {
            if (!ReferenceEquals(round, _round)) return;
            long t = Timing.Start();
            try
            {
                // The next piece may be flown by a jet, which is much thinner than the warhead was.
                float radius = Mathf.Min(_radius, 0.05f), push = 25f * _radius * _radius / 0.000225f; _radius = RoundPatches.Width(round);
                var way = end - _from; float far = way.magnitude; if (far < 0.02f) return;
                var from = _from; var dir = way / far; if (met) { end += dir * Past; far += Past; }
                _from = end;
                // Longer than it can fly in a frame: the game has put it somewhere else.
                if (far > round.MaxSpeed * Time.deltaTime * 1.5f + 2) return;
                Look();
                for (int i = 0; i < _count; i++)
                {
                    float x = _centres[i].x - from.x, y = _centres[i].y - from.y, z = _centres[i].z - from.z, along = x * dir.x + y * dir.y + z * dir.z;
                    along = along < 0 ? 0 : along > far ? far : along;
                    float dx = x - dir.x * along, dy = y - dir.y * along, dz = z - dir.z * along; if (dx * dx + dy * dy + dz * dz > Wide * Wide) continue;
                    if (_vehicles[i] && !ReferenceEquals(round.Shooter, _vehicles[i])) Through(_vehicles[i], from, dir, far, radius, push, ReferenceEquals(met, _vehicles[i]));
                }
            }
            catch (Exception e) { Plugin.Report("path", e); }
            finally { Timing.Stop(Work.Round, t); }
        }

        /// <summary>Where the vehicles are, once per frame.</summary>
        static void Look()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount; _count = 0; if (SceneUnitsManager.Instance == null) return;
            var units = SceneUnitsManager.Instance.AllUnitsInScene; if (_centres.Length < units.Count) { _centres = new Vector3[units.Count + 16]; _vehicles = new Vehicle[units.Count + 16]; }
            for (int i = 0; i < units.Count; i++) if (units[i] is Vehicle u && u && u.Center && u.gameObject.activeInHierarchy) { _vehicles[_count] = u; _centres[_count++] = u.Center.position; }
        }

        static void Through(Vehicle u, Vector3 from, Vector3 dir, float far, float radius, float push, bool met)
        {
            var parts = UnitParts.Of(u); var gear = parts.Gear; var boxes = parts.GearBoxes; double first = double.MaxValue, last = 0; V3 a = ArmorState.V(from), d = ArmorState.V(dir);
            _crossed.Clear();
            for (int k = 0; k < boxes.Length; k++)
            {
                // The box around tools that belong to a hull is the whole hull. That only counts when the round really hit it.
                if (gear[k].Parts != uint.MaxValue && !met) continue;
                if (!Gear.Crosses(a, d, far, ArmorState.V(boxes[k].min), ArmorState.V(boxes[k].max), out double enter, out double leave)) continue;
                _crossed.Add(gear[k]); first = Math.Min(first, enter); last = Math.Max(last, leave);
            }
            if (_crossed.Count == 0) return;
            float start = Mathf.Max(0, (float)first - 0.05f), stop = Mathf.Min(far, (float)last + 0.05f);
            if (stop - start < 0.01f) return;
            Crossings++;
            MeshDamage.Pass(u, from + dir * stop, dir, stop - start, radius, push, new List<GearPart>(_crossed));
        }
    }
}
