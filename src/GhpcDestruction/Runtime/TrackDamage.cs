using System;
using System.Collections.Generic;
using GHPC;
using GHPC.Vehicle;
using GhpcDestruction.Logic;
using HarmonyLib;
using UnityEngine;

namespace GhpcDestruction.Runtime
{
    /// <summary>The track on one side.</summary>
    sealed class TrackPart { public bool Left, Broken; public readonly List<SkinnedMeshRenderer> Models = new List<SkinnedMeshRenderer>(); }

    /// <summary>
    /// A track that breaks. The game stops the vehicle and reports it, but goes on drawing a whole track. Here it loses some links where it was
    /// hit. When it breaks stays up to the game.
    /// </summary>
    [HarmonyPatch]
    static class TrackDamage
    {
        struct Break { public Unit Unit; public bool Left; public int Frames; }
        struct Blow { public Vector3 At; public float Tnt, Time; }
        static readonly List<Break> _breaks = new List<Break>();
        static readonly Dictionary<int, Blow> _last = new Dictionary<int, Blow>();
        /// <summary>The mod hears of an explosion some frames after the game has taken the health of the track.</summary>
        const int Wait = 5;

        /// <summary>For the test bed.</summary>
        public static int Broken;

        public static void Clear() { _breaks.Clear(); _last.Clear(); }

        /// <summary>Remembers where a vehicle was hit last. A bigger explosion a moment ago counts for more than its splinters.</summary>
        public static void Note(Unit u, Vector3 at, float tnt)
        {
            if (!Settings.Wheels || !Settings.Visuals) return;
            int id = u.GetInstanceID(); if (tnt <= 0 && _last.TryGetValue(id, out var b) && b.Tnt > 0 && Time.time - b.Time < 0.3f) return;
            _last[id] = new Blow { At = Quaternion.Inverse(u.transform.rotation) * (at - u.transform.position), Tnt = tnt, Time = Time.time };
        }

        static void Snap(ChassisDamageManager m, bool left)
        {
            try { if (!AarController.InAar && m.GetComponentInParent<Unit>() is Unit u && u) Snap(u, left); }
            catch (Exception e) { Plugin.Report("track", e); }
        }

        static void Snap(Unit u, bool left) { if (Settings.Wheels && Settings.Visuals) _breaks.Add(new Break { Unit = u, Left = left, Frames = Wait }); }

        /// <summary>A wheel came off, and the track with it. A Marder and a T-34 have tracks without health in this game; there the mod does it itself.</summary>
        public static void Thrown(Unit u, NwhChassis chassis, bool left)
        {
            var damage = u.GetComponentInChildren<ChassisDamageManager>(); var zone = !damage ? null : left ? damage.LeftTrackHitZone : damage.RightTrackHitZone;
            if (zone) { if (!zone.IsDestroyed) zone.ApplyBlastShockDamage(10); return; }
            chassis.BreakTrack(!left); if (!UnitParts.Of(u).Tracks[left ? 0 : 1].Broken) Snap(u, left);
        }

        public static void Tick()
        {
            for (int i = _breaks.Count - 1; i >= 0; i--)
            {
                var b = _breaks[i]; if (--b.Frames > 0) { _breaks[i] = b; continue; }
                _breaks.RemoveAt(i); if (!b.Unit) continue;
                var track = UnitParts.Of(b.Unit).Tracks[b.Left ? 0 : 1]; if (track.Broken || track.Models.Count == 0) continue;
                track.Broken = true; Broken++; var pose = b.Unit.transform;
                // Without a hit to go by, such as after a collision or in a vehicle that starts out damaged, it can be anywhere.
                bool known = _last.TryGetValue(b.Unit.GetInstanceID(), out var blow) && Time.time - blow.Time < 1; if (!known) blow = new Blow { At = new Vector3(0, 0, UnityEngine.Random.Range(-1.5f, 1.5f)) };
                // The hull takes most of a blast on the other side.
                if (blow.At.x < 0 != b.Left) blow.Tnt *= 0.1f;
                float length = (float)Wheels.TrackGapM(blow.Tnt, UnityEngine.Random.value), speed = (float)Wheels.TrackSpeed(blow.Tnt, UnityEngine.Random.value);
                MeshDamage.Track(b.Unit, track, pose.position + pose.rotation * blow.At, length, speed);
                if (Settings.Debug) Plugin.Log($"{b.Unit.FriendlyName}: {(b.Left ? "left" : "right")} track broken, {length:0.00} m gone, {(known ? $"hit at {blow.At.x:0.0} {blow.At.y:0.0} {blow.At.z:0.0}" : "no hit known")}");
            }
        }

        [HarmonyPatch(typeof(ChassisDamageManager), "leftTrackDestroyed")]
        static class LeftBroken { static void Postfix(ChassisDamageManager __instance) => Snap(__instance, true); }

        [HarmonyPatch(typeof(ChassisDamageManager), "rightTrackDestroyed")]
        static class RightBroken { static void Postfix(ChassisDamageManager __instance) => Snap(__instance, false); }
    }
}
