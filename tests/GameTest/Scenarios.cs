using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GHPC;
using GHPC.Mission;
using GHPC.Mission.Data;
using GHPC.Vehicle;
using GHPC.Weaponry;
using GHPC.Weapons;
using HarmonyLib;
using UnityEngine;
using Part = GHPC.Equipment.DestructibleComponent;

namespace GhpcDestruction.GameTest
{
    /// <summary>
    /// Fires the game's own ammunition at freshly spawned vehicles and rams them into each other. Writes one block per test to report.txt,
    /// with every part that lost health, plus screenshots. Runs with and without the mod, so the two reports can be laid side by side.
    /// </summary>
    static class Scenarios
    {
        internal static readonly StringBuilder Out = new StringBuilder();
        static readonly List<string> Failed = new List<string>();
        static Vector3 _origin; static int _slot;
        internal static bool Mod => _state != null;
        internal static Type _state, _mesh, _settings;
        public static readonly List<string> Shots = new List<string>();

        public static IEnumerator Run(string which, Vector3 origin, Transform player)
        {
            _origin = origin;
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "GhpcDestruction");
            _state = asm?.GetType("GhpcDestruction.Runtime.ArmorState"); _mesh = asm?.GetType("GhpcDestruction.Runtime.MeshDamage"); _settings = asm?.GetType("GhpcDestruction.Settings");
            bool quiet = which == "battle" || which == "shells" || which == "first";
            if (_settings != null) ((MelonLoader.MelonPreferences_Entry<bool>)AccessTools.Field(_settings, "_debug").GetValue(null)).Value = !quiet; // the log itself costs time
            if (!quiet) new HarmonyLib.Harmony("GhpcDestruction.GameTest.trace").Patch(AccessTools.Method(typeof(LiveRound), "penCheck"), postfix: new HarmonyMethod(typeof(Scenarios), nameof(Trace)));
            // Nobody shoots or drives but the test itself.
            new HarmonyLib.Harmony("GhpcDestruction.GameTest.ai").Patch(AccessTools.Method(typeof(GHPC.AI.UnitAI), "UpdateAI"), prefix: new HarmonyMethod(typeof(Scenarios), nameof(Skip)));
            Out.AppendLine("mod=" + Mod + " spall pen=" + LiveRound.SpallAmmoType.RhaPenetration + " v=" + LiveRound.SpallAmmoType.MuzzleVelocity);
            var tests = new Dictionary<string, Func<IEnumerator>> { { "freecam", FreeCam }, { "wheels5", WheelRounds }, { "corner", Corner }, { "redraw", Redraw }, { "own", Own }, { "tracks", () => Tracks(false) }, { "tracks2", () => Tracks(true) }, { "wheels", () => WheelShells(("T72M1", 1f), ("M1IP", 1f), ("M113", 1f), ("T55A", 1f)) }, { "wheels3", () => WheelShells(("BTR60PB", 1.3f), ("BTR60PB", 4f), ("BTR60PB", 9f), ("UAZ469", 4f)) }, { "wheels4", () => WheelShells(("URAL375D", 1.3f), ("URAL375D", 4f), ("BRDM2", 4f), ("BMP2", 2.5f)) }, { "wheelform", WheelForm }, { "wheels0", () => WheelProbe(0) }, { "wheels1", () => WheelProbe(1) }, { "wheels2", () => WheelProbe(2) }, { "dart", Dart }, { "artillery", Artillery }, { "missile", Missile }, { "ram", Ram }, { "holes", Holes }, { "stopped", Stopped }, { "gear", Gear }, { "bustle", Bustle }, { "pass", Pass }, { "loose", () => Loose(false) }, { "near", () => Near(_near[0], "right") }, { "near2", () => Near(_near[1], "right") }, { "near3", () => Near(_near[2], "right") }, { "near72", () => Near(new[] { "T72M1" }) }, { "loose2", () => Loose(true) }, { "barrel", () => Barrel(false) }, { "barrel2", () => Barrel(true) }, { "look", Look }, { "effects", Effects }, { "clouds", Clouds }, { "through", () => Through(false) }, { "through2", () => Through(true) }, { "battle", () => Battle.Run(origin, player) }, { "first", () => Battle.Run(origin, player, true) }, { "shells", () => Battle.Shells(origin, player) } };
            foreach (var t in tests) if (which == "all" || which.Split(',').Contains(t.Key)) yield return t.Value();
            Report();
        }

        public static void Report()
        {
            if (Mod) Out.AppendLine($"mesh jobs done={AccessTools.Field(_mesh, "Done").GetValue(null)} missed={AccessTools.Field(_mesh, "Missed").GetValue(null)} ms={(double)AccessTools.Field(_mesh, "Milliseconds").GetValue(null):0.0} longest={(double)AccessTools.Field(_mesh, "Longest").GetValue(null):0.0}" + (AccessTools.Field(_mesh, "Uploads") is System.Reflection.FieldInfo up ? $" uploads={up.GetValue(null)} worker ms={(double)AccessTools.Field(_mesh, "WorkerMilliseconds").GetValue(null):0.0}" : ""));
            if (Mod && AccessTools.TypeByName("GhpcDestruction.Runtime.VegetationFix") is Type plants) Out.AppendLine("plant changes held back=" + AccessTools.Field(plants, "Postponed").GetValue(null));
            Out.AppendLine(Failed.Count == 0 ? "ALL OK" : "FAILED: " + string.Join("; ", Failed));
            File.WriteAllText(Path.Combine(GameTestMod.OutDir, "report.txt"), Out.ToString());
        }

        public static string Outcome => Failed.Count == 0 ? null : string.Join("; ", Failed);

        /// <summary>A claim about the mod; without the mod it is only noted.</summary>
        internal static void Expect(bool ok, string what) { Out.AppendLine((Mod ? ok ? "  PASS " : "  FAIL " : ok ? "  (vanilla: yes) " : "  (vanilla: no) ") + what); if (Mod && !ok) Failed.Add(what); }

        static bool Skip() => false;

        // First plate the round of the test met, for a picture from close by.
        static bool _watch; static Vector3 _hitAt, _hitOut; static Transform _hitPart;

        static void Trace(LiveRound __instance, Collider cObject, Vector3 surfaceNormal, Vector3 impactPoint, bool __result)
        {
            if (__instance.IsSpall || !cObject.TryGetComponent<IArmor>(out var a)) return;
            if (_watch) { _watch = false; _hitPart = cObject.transform; _hitAt = _hitPart.InverseTransformPoint(impactPoint); _hitOut = _hitPart.InverseTransformDirection(surfaceNormal); }
            Shots.Add($"{__instance.Info.Name} {(__result ? "THROUGH" : "stopped by")} {a.Name} (pen now {__instance.CurrentPenRating:0})");
        }

        // ---- tests

        static IEnumerator Dart()
        {
            // One dart is stopped by the front of an M1; the next in the same place finds a crater.
            // Slowed down as if fired from far away, so the first one does not make it.
            var m1 = Spawn("M1IP"); yield return Settle(m1);
            var from = m1.transform.TransformPoint(new Vector3(0.45f, 1.0f, 80)); var at = m1.transform.TransformPoint(new Vector3(0.45f, 1.0f, 2.5f));
            int stoppedAt = -1, throughAt = -1;
            for (int i = 0; i < 6; i++)
            {
                Shots.Clear(); var before = Health(m1);
                Fire("3BM15 APFSDS-T", from, at, 0, 0.84f); yield return new WaitForSeconds(0.6f);
                bool inside = Lost(m1, before).Count > 0;
                Out.AppendLine($"dart {i + 1} on M1IP hull front: " + string.Join(" > ", Shots) + " | " + string.Join(", ", Lost(m1, before).Take(6)));
                if (!inside && stoppedAt < 0) stoppedAt = i; if (inside && throughAt < 0) throughAt = i;
            }
            Expect(stoppedAt == 0 && throughAt > 0, $"a later dart in the same spot gets through (first through: {throughAt + 1})");
            yield return Photo(m1, "dart-m1ip", new Vector3(2.2f, 1.9f, 7.5f), new Vector3(0.45f, 1.0f, 3.4f));
            yield return Photo(m1, "dart-m1ip-close", new Vector3(0.9f, 1.3f, 5.3f), new Vector3(0.45f, 1.0f, 3.6f));

            var apc = Spawn("M113"); yield return Settle(apc);
            for (int i = 0; i < 3; i++) { Fire("3BM15 APFSDS-T", apc.transform.TransformPoint(new Vector3(70, 1.72f, -1.2f + i * 0.9f)), apc.transform.TransformPoint(new Vector3(0, 1.72f, -1.2f + i * 0.9f))); yield return new WaitForSeconds(0.4f); }
            yield return Photo(apc, "dart-m113-in", new Vector3(3.6f, 1.9f, 0.6f), new Vector3(1.2f, 1.4f, -0.4f));
            yield return Photo(apc, "dart-m113-out", new Vector3(-3.6f, 1.9f, 0.6f), new Vector3(-1.2f, 1.4f, -0.4f));
        }

        static IEnumerator Artillery()
        {
            var ranges = new[] { ("T55A", 0f), ("T55A", 3f), ("T55A", 8f), ("BMP2", 4f), ("BMP2", 10f), ("M113", 10f), ("M1IP", 0f) };
            foreach (var (name, off) in ranges)
            {
                var u = Spawn(name); yield return Settle(u);
                var before = Health(u); Shots.Clear();
                var aim = off == 0 ? u.transform.TransformPoint(new Vector3(0.35f, 1.5f, -2.0f)) : u.transform.position + u.transform.right * (1.6f + off);
                Fire("155mm HE shell", aim + Vector3.up * 70 + u.transform.forward * 8, aim, 330);
                yield return new WaitForSeconds(1.6f);
                var lost = Lost(u, before);
                Out.AppendLine($"155 mm at {(off == 0 ? "deck" : off + " m")} of {name}: parts hurt={lost.Count} destroyed={lost.Count(l => l.EndsWith(" 0%"))} crew hurt={lost.Count(l => l.Contains("'s "))} | " + string.Join(", ", lost.Where(l => !l.Contains("'s ")).Take(14)));
                if (off == 0 && name == "T55A") Expect(Wounds(u) > 0 && lost.Any(l => l.StartsWith("engine")), "a direct hit breaks open the engine deck of a T-55A");
                if (name == "BMP2" && off == 4f) Expect(lost.Any(l => !l.Contains("'s ")), "a near miss at 4 m damages a BMP-2");
                yield return Photo(u, $"arty-{name}-{off}", off == 0 ? new Vector3(3.5f, 4.2f, -6f) : new Vector3(6.5f, 2.4f, 3f), off == 0 ? new Vector3(0.3f, 1.2f, -1.8f) : new Vector3(0.8f, 1f, 0));
            }
        }


        /// <summary>How the wheels of every vehicle are drawn: on which bones, in which models, and how big the game says they are.</summary>
        static IEnumerator WheelProbe(int part)
        {
            var names = UnitSpawner.Instance.PrefabLookup.AllUnits.Select(x => x.Name).Distinct().ToList(); Out.AppendLine("units: " + string.Join(", ", names)); var seen = new HashSet<string>();
            var dm = AccessTools.TypeByName("GhpcDestruction.Runtime.DamagedMesh");
            foreach (var name in names.Where((x, i) => i % 3 == part))
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(name, "STATIC|Squad|^TC$|CAMERA|AH1|MI2|Mi8|Mi24|OH58|BO-105")) continue;
                Vehicle u = null; try { u = Spawn(name); } catch (Exception e) { Out.AppendLine("cannot spawn " + name + ": " + e.Message); }
                if (!u) continue;
                var ch = u.GetComponent<NwhChassis>(); if (!ch) { Out.AppendLine("no chassis: " + name); continue; }
                yield return Settle(u);
                var vc = ch.VehicleController; var cfg = u.GetComponentsInChildren<TrackedWheelNodeConfig>(true); var node = new Dictionary<Transform, string>();
                Out.AppendLine().AppendLine($"=== {name} tracked={vc.tracks.trackedVehicle} axles={vc.axles.Count} wheels={vc.wheels.Count} configs={cfg.Length} arms={cfg.Any(c => c.UseSwingArms)} mass={u.GetComponent<Rigidbody>().mass:0} kin={u.GetComponent<Rigidbody>().isKinematic}");
                int n = 0;
                foreach (var w in vc.wheels)
                {
                    var wc = w.wheelController; GameObject vis = wc.Visual; foreach (var c in cfg) { int k = Array.IndexOf(c.Controllers, wc); if (k >= 0 && k < c.VisualNodes.Length) vis = c.VisualNodes[k]; }
                    var p = u.transform.InverseTransformPoint(vis ? vis.transform.position : wc.transform.position);
                    Out.AppendLine($"C{n} {wc.name} side={wc.VehicleSide} at {p.ToString("0.00")} r={wc.TireRadius:0.000} w={wc.TireWidth:0.00} spring={wc.spring.maxForce:0} len={wc.spring.length:0.00}/{wc.spring.maxLength:0.00} visual={(wc.Visual ? wc.Visual.name : "-")} node={(vis ? vis.name + " children=" + vis.transform.childCount : "-")} rim={(wc.wheel.rimCollider ? "y" : "-")} nonrot={(wc.wheel.nonRotating ? wc.wheel.nonRotating.name : "-")}");
                    if (vis && !node.ContainsKey(vis.transform)) node[vis.transform] = "C" + n; n++;
                }
                foreach (var (list, l) in new[] { (vc.tracks.leftSprocketWheels, "SL"), (vc.tracks.rightSprocketWheels, "SR") }) if (list != null) for (int i = 0; i < list.Length; i++) if (list[i].transform) node[list[i].transform] = l + i;
                foreach (var c in cfg) if (c.SwingArms != null) for (int i = 0; i < c.SwingArms.Length; i++) if (c.SwingArms[i]) node[c.SwingArms[i].transform] = "A" + i;
                foreach (var c in cfg) if (c.TrackNodes != null) for (int i = 0; i < c.TrackNodes.Length; i++) if (c.TrackNodes[i]) node[c.TrackNodes[i].transform] = "T" + i;
                string Of(Transform t) { for (; t && t != u.transform; t = t.parent) if (node.TryGetValue(t, out var s)) return s; return null; }
                foreach (var r in u.GetComponentsInChildren<Renderer>(false))
                {
                    if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                    var s = r as SkinnedMeshRenderer; Mesh m = s ? s.sharedMesh : r is MeshRenderer ? r.GetComponent<MeshFilter>()?.sharedMesh : null; if (!m) continue;
                    var bones = s ? s.bones : new[] { r.transform }; if (!bones.Any(b => b && Of(b) != null) && r.name.ToLowerInvariant().IndexOf("wheel") < 0) continue;
                    string id = m.name + m.vertexCount; bool twice = !seen.Add(id);
                    Out.AppendLine($"M {r.name} | {m.name} v={m.vertexCount} sub={m.subMeshCount} {(s ? "skin " + bones.Length : "rigid")} {r.sharedMaterial?.name}<{r.sharedMaterial?.shader.name}> lod={(r.GetComponentInParent<LODGroup>() ? "y" : "-")}{(twice ? " (seen before)" : "")}");
                    if (twice) continue;
                    var d = Activator.CreateInstance(dm, new object[] { r }); for (int i = 0; i < 200 && (bool)AccessTools.Property(dm, "Loading").GetValue(d); i++) yield return null;
                    if (!(bool)AccessTools.Property(dm, "Usable").GetValue(d)) { Out.AppendLine("   unreadable"); continue; }
                    AccessTools.Method(dm, "Snapshot").Invoke(d, null); var world = (Vector3[])AccessTools.Method(dm, "World").Invoke(d, null); var ws = (BoneWeight[])AccessTools.Field(dm, "_w").GetValue(d);
                    var lo = new Vector3[bones.Length]; var hi = new Vector3[bones.Length]; var cnt = new int[bones.Length]; var mixed = new int[bones.Length]; for (int i = 0; i < lo.Length; i++) { lo[i] = Vector3.one * 1e9f; hi[i] = -lo[i]; }
                    for (int i = 0; i < m.vertexCount; i++) { int b = ws == null ? 0 : ws[i].boneIndex0; var p = u.transform.InverseTransformPoint(world[i]); lo[b] = Vector3.Min(lo[b], p); hi[b] = Vector3.Max(hi[b], p); cnt[b]++; if (ws != null && ws[i].weight0 < 0.99f) mixed[b]++; }
                    for (int b = 0; b < bones.Length; b++) if (cnt[b] > 0) Out.AppendLine($"   {(bones[b] ? Of(bones[b]) ?? "-" : "null"),-4} {(bones[b] ? bones[b].name : "null")} < {(bones[b] && bones[b].parent ? bones[b].parent.name : "")} v={cnt[b]} mixed={mixed[b]} at {((lo[b] + hi[b]) / 2).ToString("0.00")} size {(hi[b] - lo[b]).ToString("0.00")}");
                }
                foreach (var c in u.GetComponentsInChildren<Collider>(true)) if (c.TryGetComponent<IArmor>(out var a) && System.Text.RegularExpressions.Regex.IsMatch((a.Name ?? "") + c.name, "(?i)wheel|tire|tyre|track|roller|sprocket|idler"))
                    { var b = c is MeshCollider mc && mc.sharedMesh ? mc.sharedMesh.bounds : c is BoxCollider bc ? new Bounds(bc.center, bc.size) : new Bounds(); Out.AppendLine($"H {c.name} {c.GetType().Name} '{a.Name}' {a.GetType().Name} part={(c.TryGetComponent<Part>(out var pt) ? pt.Name + " " + pt.HealthPercent : "-")} parent={c.transform.parent?.name} node={Of(c.transform)} at {u.transform.InverseTransformPoint(c.transform.TransformPoint(b.center)).ToString("0.00")} size {Vector3.Scale(b.size, c.transform.lossyScale).ToString("0.00")}"); }
                File.WriteAllText(Path.Combine(GameTestMod.OutDir, "report.txt"), Out.ToString());

            }
        }

        /// <summary>The shape of one wheel per vehicle: loose shells with their distance from the axle.</summary>
        static IEnumerator WheelForm()
        {
            var dm = AccessTools.TypeByName("GhpcDestruction.Runtime.DamagedMesh");
            foreach (var name in new[] { "BTR60PB", "BTR70", "BRDM2", "URAL375D", "UAZ469", "M923", "M151", "LuchsA1", "M1IP", "T72M1", "T55A", "T64A", "T80B", "LEO1A3", "LEO2", "M60A3TTS", "M60A1", "BMP2", "M113", "M2BRADLEY", "MARDERA1", "PT76B", "T3485" })
            {
                Vehicle u; try { u = Spawn(name); } catch (Exception e) { Out.AppendLine("cannot spawn " + name + ": " + e.Message); continue; }
                yield return new WaitForSeconds(0.7f);
                var ch = u.GetComponent<NwhChassis>(); var w = ch.VehicleController.wheels[2].wheelController; var vis = w.Visual; foreach (var c in u.GetComponentsInChildren<TrackedWheelNodeConfig>(true)) { int k = Array.IndexOf(c.Controllers, w); if (k >= 0) vis = c.VisualNodes[k]; }
                Out.AppendLine($"=== {name} {w.name} node scale {vis.transform.lossyScale.x:0.000} axis right={vis.transform.InverseTransformDirection(u.transform.right).ToString("0.00")}");
                foreach (var r in u.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    int bone = Array.IndexOf(r.bones, vis.transform); if (bone < 0 || !r.enabled) continue;
                    var d = Activator.CreateInstance(dm, new object[] { r }); for (int i = 0; i < 200 && (bool)AccessTools.Property(dm, "Loading").GetValue(d); i++) yield return null;
                    AccessTools.Method(dm, "Snapshot").Invoke(d, null); var world = (Vector3[])AccessTools.Method(dm, "World").Invoke(d, null); var ws = (BoneWeight[])AccessTools.Field(dm, "_w").GetValue(d); var tris = (List<int>[])AccessTools.Field(dm, "_tris").GetValue(d);
                    var up = new Dictionary<(int, int, int), (int, int, int)>(); (int, int, int) Key(Vector3 p) => (Mathf.RoundToInt(p.x * 1000), Mathf.RoundToInt(p.y * 1000), Mathf.RoundToInt(p.z * 1000));
                    (int, int, int) Top((int, int, int) k) { while (!up[k].Equals(k)) k = up[k]; return k; }
                    Vector3 axis = u.transform.right, at = vis.transform.position; int n = 0;
                    for (int i = 0; i < world.Length && i < ws.Length; i++) { }
                    var mine = new List<int>(); foreach (var t in tris) for (int i = 0; i < t.Count; i += 3) if (ws[t[i]].boneIndex0 == bone && ws[t[i + 1]].boneIndex0 == bone) { mine.Add(t[i]); mine.Add(t[i + 1]); mine.Add(t[i + 2]); }
                    if (mine.Count == 0) continue;
                    foreach (int i in mine) { var k = Key(world[i]); if (!up.ContainsKey(k)) up[k] = k; }
                    for (int i = 0; i < mine.Count; i += 3) { var a = Top(Key(world[mine[i]])); for (int k = 1; k < 3; k++) { var b = Top(Key(world[mine[i + k]])); if (!a.Equals(b)) up[b] = a; } }
                    var comps = new Dictionary<(int, int, int), List<int>>(); foreach (int i in mine) { var k = Top(Key(world[i])); if (!comps.TryGetValue(k, out var l)) comps[k] = l = new List<int>(); l.Add(i); }
                    (float R, float X) Polar(int i) { var p = world[i] - at; float x = Vector3.Dot(p, axis); return ((p - axis * x).magnitude, x); }
                    Out.AppendLine($" {r.name} triangles={mine.Count / 3} shells={comps.Count}");
                    foreach (var c in comps.Values.OrderByDescending(x => x.Count).Take(7)) { var q = c.Select(Polar).ToList(); Out.AppendLine($"   shell {c.Count / 3} tris r {q.Min(x => x.R):0.000}..{q.Max(x => x.R):0.000} x {q.Min(x => x.X):0.000}..{q.Max(x => x.X):0.000}"); }
                    // Rings: how many corners at which radius, and how wide.
                    foreach (var g in mine.Distinct().Select(Polar).GroupBy(x => Mathf.RoundToInt(x.R * 100)).OrderBy(g => g.Key)) if (g.Count() > 5) Out.Append($" {g.Key}cm:{g.Count()}[{g.Min(x => x.X) * 100:0},{g.Max(x => x.X) * 100:0}]");
                    Out.AppendLine(); n++;
                }
                yield return Photo(u, "wheel-" + name, new Vector3(-4.2f, 1.1f, u.transform.InverseTransformPoint(vis.transform.position).z + 1.2f), new Vector3(-1f, 0.6f, u.transform.InverseTransformPoint(vis.transform.position).z), null, 0);
            }
        }

        /// <summary>What hangs on the vehicles, how the barrels are built, and which parts the game can throw off by itself.</summary>
        static IEnumerator Gear()
        {
            foreach (var name in new[] { "M1IP", "T72M1", "T55A", "BMP2", "BMP1", "BTR60PB", "M113", "M60A3TTS", "M2BRADLEY", "LEO1A3", "MARDERA1", "URAL375D", "T64A", "T80B", "PT76B", "BRDM2" })
            {
                Vehicle u; try { u = Spawn(name); } catch (Exception e) { Out.AppendLine("cannot spawn " + name + ": " + e.Message); continue; }
                yield return Settle(u);
                Out.AppendLine().AppendLine("=== " + name);
                var roots = new List<Transform> { u.transform };
                foreach (var t in u.GetComponentsInChildren<GHPC.Utility.LateFollowTarget>(true)) foreach (var f in t.LateFollowers) if (f) roots.Add(f.transform);
                foreach (var root in roots)
                    foreach (var r in root.GetComponentsInChildren<Renderer>(false))
                    {
                        if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                        Mesh m = r is SkinnedMeshRenderer s ? s.sharedMesh : r is MeshRenderer ? r.GetComponent<MeshFilter>()?.sharedMesh : null; if (!m) continue;
                        string path = r.name; for (var p = r.transform.parent; p && p != root; p = p.parent) path = p.name + "/" + path;
                        var c = u.transform.InverseTransformPoint(r.bounds.center); var b = r.bounds.size;
                        Out.AppendLine($"R {(root == u.transform ? "" : "(follower " + root.name + ") ")}{path} | {m.name} | {(r is SkinnedMeshRenderer k ? "skin " + k.bones.Length : "rigid")}{(r.isPartOfStaticBatch ? " static" : "")} v={m.vertexCount} sub={m.subMeshCount} | at {c.x:0.00} {c.y:0.00} {c.z:0.00} size {b.x:0.00} {b.y:0.00} {b.z:0.00} | {string.Join(";", r.sharedMaterials.Select(x => x ? x.name + "<" + x.shader.name + ">" : "-"))} | col={r.GetComponentsInChildren<Collider>().Length} lod={(r.GetComponentInParent<LODGroup>() ? 1 : 0)} scale={r.transform.lossyScale.x:0.00}");
                    }
                foreach (var root in roots)
                {
                    foreach (var d in root.GetComponentsInChildren<GHPC.Effects.DetachableParent>(true)) Out.AppendLine($"D {d.name} item={(d.Transform ? d.Transform.name : "-")} bar={d.OverpressureTrigger} flame={d.FlameHeightTrigger} kg={d.MassKg}");
                    foreach (var c in root.GetComponentsInChildren<Collider>(true))
                        if (c.TryGetComponent<IArmor>(out var a) && ((a.Name ?? "") + c.name).IndexOf("barrel", StringComparison.OrdinalIgnoreCase) >= 0 || c.TryGetComponent<Part>(out var part) && (part.Name ?? "").IndexOf("barrel", StringComparison.OrdinalIgnoreCase) >= 0)
                            Out.AppendLine($"B {c.name} {c.GetType().Name} armour='{(c.TryGetComponent<IArmor>(out var ar) ? ar.Name + "' " + ar.GetType().Name : "-'")} part='{(c.TryGetComponent<Part>(out var pt) ? pt.Name : "-")}' layer={c.gameObject.layer} tag={c.tag} active={c.gameObject.activeInHierarchy} at {u.transform.InverseTransformPoint(c.bounds.center):0.00} size {c.bounds.size:0.00} parent={c.transform.parent?.name}");
                }
                foreach (var w in u.GetComponentsInChildren<WeaponSystem>(true)) Out.AppendLine($"W {w.name} zone={(w.BarrelHitZone ? w.BarrelHitZone.Name + " " + w.BarrelHitZone.HealthPercent : "-")} multi={(w.MultiBarrels?.Length ?? 0)} muzzle={(w.MuzzleIdentity ? u.transform.InverseTransformPoint(w.MuzzleIdentity.position).ToString("0.00") : "-")}");
                File.WriteAllText(Path.Combine(GameTestMod.OutDir, "report.txt"), Out.ToString());
            }
        }

        /// <summary>Gear on the outside: shells beside the vehicle, before and after from the same place.</summary>
        static IEnumerator Loose(bool rest)
        {
            foreach (var (name, side, ahead) in rest ? new[] { ("M60A3TTS", 4f, -1f), ("T72M1", 4f, 2f), ("BMP2", 4f, 1f), ("M113", 10f, 0f) } : new[] { ("M1IP", 3f, -2f), ("LEO1A3", 1.6f, 2.5f), ("BTR60PB", 4f, 0f), ("MARDERA1", 2.5f, 1f) })
            {
                var u = Spawn(name); yield return Settle(u);
                Vector3 from = new Vector3(6.2f, 3.6f, ahead * 1.2f - 1.5f), at = new Vector3(0.3f, 1.5f, ahead * 0.3f);
                yield return Photo(u, "loose-" + name + "-1", from, at);
                int made = Pieces(); var aim = u.transform.position + u.transform.right * (1.7f + side) + u.transform.forward * ahead;
                Fire("155mm HE shell", aim + Vector3.up * 70, aim, 330); yield return new WaitForSeconds(0.45f);
                yield return Photo(u, "loose-" + name + "-2", from, at, null, 0);
                yield return Photo(u, "loose-" + name + "-3", from, at);
                yield return Photo(u, "loose-" + name + "-4", new Vector3(8.5f, 5.5f, ahead - 5f), new Vector3(0, 0.8f, 0));
                Out.AppendLine($"155 mm at {side} m of {name}: {Pieces() - made} pieces came off, " + Resting());
                // The others carry little on this side, and what they carry differs per run.
                if (side <= 4 && name != "T72M1" && name != "MARDERA1" && name != "BMP2") Expect(Pieces() > made, "a near miss blows gear off a " + name);
            }
        }

        static readonly string[][] _near = { new[] { "T55A", "BMP2", "BMP1", "BTR60PB", "M113" }, new[] { "M60A3TTS", "M1IP", "M2BRADLEY", "LEO1A3", "MARDERA1" }, new[] { "URAL375D", "T64A", "T80B", "PT76B", "BRDM2" } };
        /// <summary>A shell right beside every vehicle, on both sides and behind it: what hangs there has to come off.</summary>
        static IEnumerator Near(string[] names, string only = null)
        {
            foreach (var name in names)
                foreach (var (where, x, z) in new[] { ("right", 3.4f, 0.5f), ("left", -3.4f, 0.5f), ("rear", 0f, -5.2f) })
                {
                    if (only != null && where != only) continue;
                    Vehicle u; try { u = Spawn(name); } catch (Exception e) { Out.AppendLine("cannot spawn " + name + ": " + e.Message); break; }
                    yield return Settle(u); yield return new WaitForSeconds(1);
                    var from = where == "rear" ? new Vector3(3.2f, 3.4f, -7.5f) : new Vector3(Mathf.Sign(x) * 6.2f, 3.6f, -3.5f); var at = where == "rear" ? new Vector3(0, 1.2f, -2.5f) : new Vector3(0, 1.2f, -0.3f);
                    yield return Photo(u, $"near-{name}-{where}-1", from, at);
                    int made = Pieces(); var aim = u.transform.position + u.transform.right * x + u.transform.forward * z; var before = new HashSet<string>(Loosened());
                    Fire("155mm HE shell", aim + Vector3.up * 70, aim, 330); yield return new WaitForSeconds(0.45f);
                    yield return Photo(u, $"near-{name}-{where}-2", from, at, null, 0); yield return Photo(u, $"near-{name}-{where}-3", from, at, null, 2.5f);
                    Out.AppendLine($"155 mm {where} of {name}: {Pieces() - made} pieces came off: " + string.Join(", ", Loosened().Where(x => !before.Contains(x))));
                    // Its fuel tank inside once flew out as if it were a jerry can.
                    Expect(!Loosened().Any(x => x.ToLowerInvariant().Contains("interior")), "nothing from the inside comes off a " + name); if (Mod && only == null) Expect(Pieces() > made, $"a shell at the {where} blows gear off a {name}");
                }
        }

        /// <summary>Pictures on the pieces that came off, with a number for each piece.</summary>
        static IEnumerable<string> Loosened() => GameObject.FindObjectsOfType<MeshRenderer>().Where(x => x.name == "GhpcDestruction piece").Select(x => string.Join("+", x.sharedMaterials.Where(m => m && !m.name.StartsWith("GhpcDestruction")).Select(m => m.name)) + " " + x.GetInstanceID());

        /// <summary>Where the pieces are, relative to the ground.</summary>
        static string Resting()
        {
            var all = GameObject.FindObjectsOfType<MeshFilter>().Where(x => x.name == "GhpcDestruction piece").ToList(); int moving = 0, high = 0, under = 0;
            foreach (var p in all)
            {
                if (p.GetComponent<Rigidbody>()) moving++;
                float y = Physics.Raycast(p.transform.position + Vector3.up * 50, Vector3.down, out var h, 200, 1 << LayerMask.NameToLayer("Terrain")) ? p.transform.position.y - h.point.y : -99;
                if (y < -0.3f) under++; else if (y > 1) high++;
            }
            if (under > 0) Expect(false, $"{under} pieces lie under the ground");
            return $"{all.Count} around, {moving} still moving, {high} above the ground, {under} under it";
        }

        static int Pieces() => Mod ? (int)AccessTools.Field(AccessTools.TypeByName("GhpcDestruction.Runtime.Debris"), "Made").GetValue(null) : 0;

        /// <summary>Rounds that go through loose gear only and fly on: past the turret, with no armour before or behind.</summary>
        static IEnumerator Through(bool rest)
        {
            int plates = LayerMask.GetMask("Penetrable") | GHPC.PhysicsHelpers.RaycastColliderUtils.RAYCAST_LAYER_MASK;
            bool Clear(Vector3 at, Vector3 way)
            {
                // Other mods put invisible boxes around vehicles: look on behind anything that is not armour.
                foreach (float s in new[] { -1f, 1f })
                    for (float gone = 0; gone < 9 && GHPC.PhysicsHelpers.RaycastColliderUtils.Raycast(new Ray(at + way * s * gone, way * s), out var h, 9 - gone, plates); gone += h.distance + 0.01f)
                        if (h.collider.TryGetComponent<IArmor>(out _)) return false;
                return true;
            }
            // The ammunition of a vehicle is there once one of that kind is.
            int tried = 0, holes = 0; yield return Settle(Spawn("BMP2"));
            foreach (var (name, kinds, ammo, shots) in new[] { ("M1IP", new[] { "roll", "alice", "duf" }, "3BM15 APFSDS-T", 1), ("M60A3TTS", new[] { "roll", "alice", "duf", "mat" }, "3UBR6", 3), ("M1IP", new[] { "20l", "wp_can", "bucket" }, "3UBR6", 1), ("M1IP", new[] { "net" }, "3BM15 APFSDS-T", 3), ("M60A3TTS", new[] { "mre", "crate", "toob" }, "3UBR6", 2), ("M1IP", new[] { "roll", "alice", "duf" }, "M8 API", 5) }.Where((_, i) => i % 2 == 0 != rest))
            {
                var u = Spawn(name); yield return Settle(u);
                // The game deals out nets at random.
                for (int i = 0; i < 9 && kinds[0] == "net" && !u.GetComponentsInChildren<Renderer>().Any(x => x.enabled && x.sharedMaterial && x.sharedMaterial.shader.name.Contains("Net")); i++) { u = Spawn(name); yield return Settle(u); }
                var middle = u.GetComponentsInChildren<Transform>().First(x => x.name.ToUpperInvariant() == "TURRET" || x.name.ToUpperInvariant().Contains("TURRET")).position;
                var all = u.GetComponentsInChildren<Renderer>().Where(x => x.enabled && kinds.Any(k => k != "net" && x.name.ToLowerInvariant().Contains(k) || k == "net" && x.sharedMaterial && x.sharedMaterial.shader.name.Contains("Net"))).ToList();
                Renderer part = null; Vector3 at = default, way = default; Vector3[] on = null; Func<Vector3, Vector3, bool> meets = null;
                if (kinds[0] == "net" && Mod && all.Count > 0)
                {
                    // A net is a thin skin around something: only its own points will do. The mod knows them once a round came past.
                    all = all.OrderBy(x => x.name.Contains("gun") ? 0 : 1).ToList();
                    var gear = (IList)AccessTools.Property(AccessTools.TypeByName("GhpcDestruction.Runtime.UnitParts"), "Gear").GetValue(AccessTools.Method(AccessTools.TypeByName("GhpcDestruction.Runtime.UnitParts"), "Of").Invoke(null, new object[] { u }));
                    var targets = (IList)Activator.CreateInstance(gear.GetType()); foreach (var g in gear) if ((Renderer)AccessTools.Field(g.GetType(), "Renderer").GetValue(g) == all[0]) targets.Add(g);
                    // A new vehicle first turns its turret to the front. Then a flight high above it: nothing to hit, but the mod reads the net for it.
                    for (float still = 0, t1 = Time.time; still < 0.5f && Time.time - t1 < 12;) { var was = all[0].bounds.center; yield return null; still = (all[0].bounds.center - was).magnitude < 0.0005f ? still + Time.deltaTime : 0; }
                    AccessTools.Method(_mesh, "Pass").Invoke(null, new object[] { u, u.transform.position + Vector3.up * 30, Vector3.forward, 1f, 0.01f, 0f, targets }); yield return new WaitForSeconds(0.2f);
                    var known = (IDictionary)AccessTools.Field(_mesh, "_meshes").GetValue(null); var mine = known.Contains(all[0].GetInstanceID()) ? known[all[0].GetInstanceID()] : null;
                    on = mine == null ? null : (Vector3[])AccessTools.Field(mine.GetType(), "_world").GetValue(mine); all = all.Take(1).ToList();
                    if (mine != null)
                    {
                        // Well inside its outline, or the slightest movement of the gun makes the round miss.
                        var look = AccessTools.Method(mine.GetType(), "Surface"); bool One(Vector3 p, Vector3 d) => new[] { false, true }.Any(back => (float)look.Invoke(mine, new object[] { new Ray(p - d * 4, d), 8f, back, uint.MaxValue }) >= 0);
                        meets = (p, d) => { var s = Vector3.Cross(Vector3.up, d) * 0.05f; return One(p, d) && One(p + s, d) && One(p - s, d) && One(p + Vector3.up * 0.06f, d) && One(p - Vector3.up * 0.06f, d); };
                    }
                    if (on == null) { Expect(false, "a round past the net made the mod look at it"); continue; }
                }
                foreach (var r in all)
                {
                    for (int i = 0; i < (meets == null ? 160 : 1500) && !part; i++)
                    {
                        var b = r.bounds; var p = b.center + Vector3.Scale(b.extents, UnityEngine.Random.insideUnitSphere * 0.25f); if (on != null) p = on[UnityEngine.Random.Range(0, on.Length / 2)];
                        var d = Quaternion.Euler(UnityEngine.Random.Range(-3f, 12f), UnityEngine.Random.Range(0f, 360f), 0) * Vector3.forward;
                        if (meets != null) p += Vector3.up * UnityEngine.Random.Range(-0.1f, 0.1f);
                        if ((meets == null || meets(p, d)) && Clear(p, d) && Clear(p + Vector3.up * 0.1f, d) && Clear(p - Vector3.up * 0.1f, d) && Clear(p + Vector3.Cross(Vector3.up, d) * 0.05f, d) && Clear(p - Vector3.Cross(Vector3.up, d) * 0.05f, d)) { part = r; at = p; way = d; }
                    }
                    if (part) break;
                }
                if (!part) { Out.AppendLine($"{name}: no free line past {string.Join("/", kinds)} ({all.Count} parts)"); continue; }
                var side = Vector3.Cross(Vector3.up, way).normalized; if (Vector3.Dot(side, at - middle) < 0) side = -side;
                var frame = new GameObject("frame").transform; frame.position = at; frame.rotation = Quaternion.LookRotation(way);
                float right = Vector3.Dot(side, frame.right); var eye = new Vector3(1.9f * right, 0.7f, 0.5f); string tag = "through-" + name + "-" + part.name;
                yield return Photo(u, tag + "-0", eye, Vector3.zero, frame, 0);
                Shots.Clear(); tried++;
                for (int i = 0; i < shots; i++) { var q = at + Vector3.up * (i - (shots - 1) * 0.5f) * (shots > 2 ? 0.035f : 0.07f); Fire(ammo, q - way * 30, q); yield return new WaitForSeconds(0.1f); }
                float t0 = Time.time; int frames = Time.frameCount; var mesh = Mesh(part); while (Mod && !mesh.name.EndsWith("(damaged)") && Time.time - t0 < 1) { yield return null; mesh = Mesh(part); }
                Out.AppendLine($"{ammo} x{shots} through {part.name} of {name}: {mesh.name} after {(Time.time - t0) * 1000:0} ms and {Time.frameCount - frames} frames | armour met: {string.Join(" > ", Shots)}");
                foreach (float s in new[] { 0.04f, 0.25f, 0.8f }) { while (Time.time - t0 < s) yield return null; yield return Photo(u, $"{tag}-{1 + (s > 0.1f ? 1 : 0) + (s > 0.5f ? 1 : 0)}", eye * 1.25f, Vector3.zero, frame, 0, true); }
                yield return Photo(u, tag + "-4", new Vector3(0.8f * right, 0.25f, -0.9f), Vector3.zero, frame, 0.5f); yield return Photo(u, tag + "-5", new Vector3(0.8f * right, 0.25f, 0.9f), Vector3.zero, frame, 0);
                Expect(Shots.Count == 0, $"the round past {part.name} met no armour"); if (mesh.name.EndsWith("(damaged)")) holes++;
                Expect(mesh.name.EndsWith("(damaged)"), $"{ammo} leaves its mark on {part.name} without any armour behind it");
            }
            Out.AppendLine($"{holes} of {tried} marked"); if (Mod) Out.AppendLine("puffs shown: " + AccessTools.Field(AccessTools.TypeByName("GhpcDestruction.Runtime.Puffs"), "Shown").GetValue(null) + ", pieces of flight past gear: " + AccessTools.Field(AccessTools.TypeByName("GhpcDestruction.Runtime.RoundPath"), "Crossings").GetValue(null));
            Expect(tried >= 2, "enough gear with a free line to test on");
        }
        static Mesh Mesh(Renderer r) => r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>().sharedMesh;

        /// <summary>Small impact effects of the game next to a bag, to see which of them looks like dust.</summary>
        static IEnumerator Clouds()
        {
            var u = Spawn("M1IP"); yield return Settle(u);
            var data = (GHPC.Effects.ImpactEffectsDatabaseScriptable)AccessTools.Field(typeof(GHPC.Effects.ParticleEffectsManager), "_impactEffectsScriptable").GetValue(GHPC.Effects.ParticleEffectsManager.Instance);
            var r = u.GetComponentsInChildren<Renderer>().First(x => x.name.StartsWith("lp_") && x.enabled); var turret = u.GetComponentsInChildren<Transform>().First(x => x.name == "TURRET").position;
            var way = turret - r.bounds.center; way.y = 0; way = way.normalized; var frame = new GameObject("frame").transform; frame.position = r.bounds.center; frame.rotation = Quaternion.LookRotation(way);
            foreach (var name in new[] { "Bullet Wood Medium", "Bullet Wood Large", "Bullet Dirt Medium", "Bullet Concrete Medium", "Bullet Armor Medium" })
            {
                var e = data.AllImpactEffects.FirstOrDefault(x => x && x.name == name); if (!e) { Out.AppendLine("no " + name); continue; }
                var o = UnityEngine.Object.Instantiate(e.EffectPrefab, r.bounds.center - way * 0.3f, Quaternion.LookRotation(-way)); o.SetActive(true); float t0 = Time.time;
                foreach (var ps in o.GetComponentsInChildren<ParticleSystem>(true)) Out.AppendLine($"{name}: {ps.name} playing={ps.isPlaying} space={ps.main.simulationSpace} bursts={ps.emission.burstCount} rate={ps.emission.rateOverTime.constant} shape={ps.shape.enabled} {ps.shape.shapeType}");
                Out.AppendLine(name + ": " + string.Join(", ", o.GetComponentsInChildren<Component>(true).Select(c => c.GetType().Name).Distinct()));
                foreach (float at in new[] { 0.08f, 0.35f, 1f }) { while (Time.time - t0 < at) yield return null; yield return Photo(u, $"cloud-{name.Replace(' ', '_')}-{at * 100:000}", new Vector3(2.6f, 0.9f, -2.2f), Vector3.zero, frame, 0, true); }
                UnityEngine.Object.Destroy(o); yield return null;
            }
        }

        /// <summary>Lists the impact effects of the game and what their particles are drawn with.</summary>
        static IEnumerator Effects()
        {
            var data = (GHPC.Effects.ImpactEffectsDatabaseScriptable)AccessTools.Field(typeof(GHPC.Effects.ParticleEffectsManager), "_impactEffectsScriptable").GetValue(GHPC.Effects.ParticleEffectsManager.Instance);
            foreach (var name in new[] { "M1IP", "T72M1", "BMP2", "M113", "M60A3TTS", "BTR60PB" })
            {
                Vehicle u; try { u = Spawn(name); } catch (Exception) { Out.AppendLine("no " + name); continue; }
                yield return Settle(u);
                foreach (var m in u.GetComponentsInChildren<Renderer>().Where(r => new[] { "lp_", "20l", "crate", "net", "luggage", "tool" }.Any(k => r.name.ToLowerInvariant().Contains(k)) || r.sharedMaterials.Any(x => x && x.shader.name.Contains("Net"))).SelectMany(r => r.sharedMaterials).Where(x => x).Distinct())
                    Out.AppendLine($"gear {name}: {m.name} / {m.shader.name} | " + string.Join(" ", m.GetTexturePropertyNames().Where(t => m.GetTexture(t)).Select(t => t + "=" + m.GetTexture(t).name)) + " | " + string.Join(" ", new[] { "_Color", "_BaseColor", "_ColorTint", "_Tint", "_AlbedoColor" }.Where(m.HasProperty).Select(c => c + m.GetColor(c))));
            }
            foreach (var e in data.ImpactEffects) Out.AppendLine($"entry {e.EffectName} | {e.Category} {e.EffectSize} {e.FusedStatus} {e.SurfaceMaterial} {e.ImpactModifierFlags} | {e.ParticleEffectData?.name}");
            foreach (var e in data.AllImpactEffects.Where(x => x && x.EffectPrefab))
            {
                Out.AppendLine($"effect {e.name}: {e.EffectPrefab.name}");
                foreach (var ps in e.EffectPrefab.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var r = ps.GetComponent<ParticleSystemRenderer>(); var m = r ? r.sharedMaterial : null; var main = ps.main; var sheet = ps.textureSheetAnimation;
                    Out.AppendLine($"    {ps.name}: life {main.startLifetime.constantMin:0.00}-{main.startLifetime.constantMax:0.00} size {main.startSize.constantMin:0.00}-{main.startSize.constantMax:0.00} speed {main.startSpeed.constantMax:0.0} colour {main.startColor.color} {main.startColor.colorMin} g {main.gravityModifier.constantMax:0.0} | {(r ? r.renderMode.ToString() : "-")} {(m ? m.name + " / " + m.shader.name + " / " + (m.mainTexture ? m.mainTexture.name + " " + m.mainTexture.width : "no picture") + " q" + m.renderQueue + " [" + string.Join(" ", m.shaderKeywords) + "]" : "no material")} sheet {(sheet.enabled ? sheet.numTilesX + "x" + sheet.numTilesY : "-")}");
                }
            }
            yield break;
        }

        /// <summary>The gun tube: blasts close by, a shell on it, a dart through it, and what the game says about the gun afterwards.</summary>
        static IEnumerator Barrel(bool rest)
        {
            foreach (var (name, ammo, off, share) in new[] { ("T55A", "155mm HE shell", 0f, 0.6f), ("M1IP", "155mm HE shell", 0.75f, 0.7f), ("T72M1", "3BM15 APFSDS-T", 0f, 0.65f), ("M60A3TTS", "M456A2 HEAT-FS-T", 0f, 0.55f), ("T55A", "3BM15 APFSDS-T", 0f, 0.3f), ("BMP2", "155mm HE shell", 0.7f, 0.6f), ("LEO1A3", "155mm HE shell", 0.9f, 0.7f), ("M2BRADLEY", "155mm HE shell", 0.4f, 0.6f), ("T80B", "155mm HE shell", 2.5f, 0.7f) }.Skip(rest ? 4 : 0).Take(rest ? 9 : 4))
            {
                var u = Spawn(name); yield return Settle(u); Shots.Clear();
                var w = u.GetComponentsInChildren<WeaponSystem>(true).Where(x => x.MuzzleIdentity && !x.name.Contains("Machine") && !x.name.Contains("Launcher")).OrderByDescending(x => (x.MuzzleIdentity.position - u.transform.position).sqrMagnitude).First();
                float before = w.BarrelHitZone ? w.BarrelHitZone.HealthPercent : -1; int shots = 0;
                for (; shots < 4 && !w.Damaged; shots++)
                {
                    var muzzle = w.MuzzleIdentity; float length = name == "BMP2" || name == "M2BRADLEY" ? 1.6f : 4.6f;
                    var at = muzzle.position - muzzle.forward * (length * (1 - share)) + (ammo.StartsWith("155") ? Vector3.zero : Vector3.zero);
                    if (ammo.StartsWith("155"))
                    {
                        // A shell that goes off beside the tube: fired straight down onto it, or set off next to it.
                        if (off == 0) { at.y += 0.02f; Fire(ammo, at + Vector3.up * 70, at, 330); }
                        else Burst(ammo, at + Vector3.Cross(muzzle.forward, Vector3.up).normalized * (off + 0.08f));
                    }
                    else { var side = Vector3.Cross(Vector3.up, muzzle.forward).normalized; Fire(ammo, at + side * 60, at); }
                    yield return new WaitForSeconds(0.8f);
                    if (off > 2) break;
                }
                Out.AppendLine($"{ammo} at {off} m of the gun of a {name}: health {before:0} > {(w.BarrelHitZone ? w.BarrelHitZone.HealthPercent.ToString("0") : "-")}, after {shots} shots, status '{w.DamageStatus.Trim()}' | " + string.Join(" > ", Shots));
                Expect(w.Damaged == off < 2, off < 2 ? $"the gun of a {name} is out of action" : $"a burst at {off} m leaves the gun of a {name} alone");
                var frame = new GameObject("gun frame").transform; frame.position = w.MuzzleIdentity.position; frame.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(w.MuzzleIdentity.forward, Vector3.up));
                yield return Photo(u, "barrel-" + name, new Vector3(4.6f, 1.3f, -0.2f), new Vector3(0, -0.2f, -2.2f), frame);
                yield return Photo(u, "barrel-" + name + "-close", new Vector3(1.0f, 0.5f, 0.3f), new Vector3(0, 0, name == "BMP2" || name == "M2BRADLEY" ? -0.6f : -1.6f), frame);
            }
        }

        /// <summary>Sets a shell off in the air at this exact place.</summary>
        static void Burst(string ammo, Vector3 at)
        {
            var info = Ammo(ammo); var r = LiveRoundUtility.GetNewLiveRound(info);
            r.Info = info; r.transform.position = at + Vector3.up * 0.1f; r.transform.rotation = Quaternion.LookRotation(Vector3.down); r.MaxSpeed = r.CurrentSpeed = 330; r.UseGravity = false; r.IsSpall = false; r.NpcRound = true; r.Init();
            r.transform.position = at + Vector3.up * 0.1f; AccessTools.Method(typeof(LiveRound), "Detonate").Invoke(r, AccessTools.Method(typeof(LiveRound), "Detonate").GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray());
        }

        /// <summary>
        /// A model that changes has to stay on screen. A camera that draws by itself does so after Unity has bent the models; one that a script
        /// tells to draw, such as the thermal sight of the game, comes before that. Unity's own complaint is counted for all of them.
        /// </summary>
        static IEnumerator Redraw()
        {
            int complaints = 0; string name = null; void Hear(string text, string trace, LogType kind) { if (text.Contains("Rendering stopped")) { complaints++; name = text; } }
            Application.logMessageReceived += Hear; var sight = GHPC.Thermals.FLIRCamera.Instance;
            new HarmonyLib.Harmony("GhpcDestruction.GameTest.sight").Patch(AccessTools.Method(typeof(GHPC.Thermals.FLIRCamera), "LateUpdate"), prefix: new HarmonyMethod(typeof(Scenarios), nameof(Aim)));
            foreach (var (kind, way) in new[] { ("M1", "itself"), ("M1", "script"), ("M1", "thermal"), ("M1IP", "thermal") })
            {
                var u = Spawn(kind); yield return Settle(u); yield return Photo(u, $"redraw-{kind}-{way}-0", new Vector3(5.5f, 3.2f, 5.5f), new Vector3(0, 1.8f, 0), null, 0);
                var cam = new GameObject("redraw camera").AddComponent<Camera>(); cam.CopyFrom(_cam); cam.targetTexture = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32); cam.enabled = way == "itself";
                _aim = cam.transform; if (way == "thermal") sight.enabled = true; yield return null;
                complaints = 0; int frames = 0, bad = 0, shots = 0; var changed = AccessTools.Field(_mesh, "Uploads"); int before = Mod ? (int)changed.GetValue(null) : 0; var look = cam.transform.rotation;
                void Save(string file)
                {
                    var from = way == "thermal" ? (RenderTexture)AccessTools.Field(typeof(GHPC.Thermals.FLIRCamera), "_thermalCameraColor").GetValue(sight) : cam.targetTexture; var flat = RenderTexture.GetTemporary(1280, 720, 0, RenderTextureFormat.ARGB32); Graphics.Blit(from, flat);
                    var old = RenderTexture.active; RenderTexture.active = flat; var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply(); RenderTexture.active = old; RenderTexture.ReleaseTemporary(flat);
                    File.WriteAllBytes(Path.Combine(GameTestMod.OutDir, file), tex.EncodeToPNG()); UnityEngine.Object.Destroy(tex);
                }
                foreach (var (ammo, x, z) in new[] { ("3BM15 APFSDS-T", 1.1f, 0.9f), ("9M112 Kobra", -1.1f, 0.9f), ("155mm HE shell", 1.2f, -0.5f), ("155mm HE shell", -1.2f, -0.5f) })
                {
                    var at = u.transform.TransformPoint(new Vector3(x, 1.9f, z));
                    if (ammo.StartsWith("155")) Fire(ammo, at + Vector3.up * 70, at, 330); else Fire(ammo, at + u.transform.forward * 45 + u.transform.right * 6 * Mathf.Sign(x), at);
                    for (float until = Time.time + 1.2f; Time.time < until; frames++)
                    {
                        // Now and then it looks the other way, so models also change while nobody sees them.
                        if (way == "script") cam.transform.rotation = frames / 7 % 3 == 2 ? look * Quaternion.Euler(0, 180, 0) : look;
                        int had = complaints; if (way == "script") cam.Render(); else yield return new WaitForEndOfFrame();
                        if (complaints > had) { bad++; if (shots < 3) Save($"redraw-{kind}-{way}-bad{++shots}.png"); }
                        yield return null;
                    }
                }
                if (way == "thermal") { yield return new WaitForEndOfFrame(); Save($"redraw-{kind}-{way}-sight.png"); sight.enabled = false; }
                cam.enabled = false; yield return Photo(u, $"redraw-{kind}-{way}-1", new Vector3(5.5f, 3.2f, 5.5f), new Vector3(0, 1.8f, 0), null, 0);
                Out.AppendLine($"{kind}, drawn by {way}: {frames} frames, {(Mod ? (int)changed.GetValue(null) - before : 0)} changes, complaints in {bad} frames, {complaints} in all {name}"); name = null;
                Expect(complaints == 0, $"the {kind} stays on screen while it is being damaged, drawn by {way}");
            }
            Application.logMessageReceived -= Hear;
        }

        static Transform _aim;
        static void Aim(Camera ____thermalCamera) { if (_aim) ____thermalCamera.transform.SetPositionAndRotation(_aim.position, _aim.rotation); }

        /// <summary>Rounds that cross gear on their way to the armour, and guns in a head-on crash.</summary>
        static IEnumerator Pass()
        {
            yield return Settle(Spawn("BMP2"));
            var u = Spawn("M1IP"); yield return Settle(u); var panels = u.GetComponentsInChildren<GHPC.Effects.DetachableParent>(true);
            foreach (var (part, ammo, shots) in new[] { ("us_20L_water", "3UBR6", 1), ("lp_hardroll001", "3BM15 APFSDS-T", 1), ("lp_softroll001", "M8 API", 5), ("lp_alice_body001", "3UBR6", 2), ("lp_toob", "PG-15V HEAT", 1) })
            {
                var r = u.GetComponentsInChildren<Renderer>().FirstOrDefault(x => x.name == part && x.enabled); if (!r) { Out.AppendLine("no " + part); continue; }
                var turret = u.GetComponentsInChildren<Transform>().First(x => x.name == "TURRET").position; var mid = r.bounds.center;
                var way = turret - mid; way.y = 0; way = way.normalized; var frame = new GameObject("frame").transform; frame.position = mid; frame.rotation = Quaternion.LookRotation(way);
                yield return Photo(u, "pass-" + part + "-1", new Vector3(0.9f, 0.7f, -1.5f), Vector3.zero, frame, 0);
                int made = Pieces(); Shots.Clear(); var side = Vector3.Cross(Vector3.up, way);
                for (int i = 0; i < shots; i++) { var at = mid + side * (i - (shots - 1) * 0.5f) * 0.09f + Vector3.up * 0.03f * (i % 2); Fire(ammo, at - way * 40, at); yield return new WaitForSeconds(0.12f); }
                yield return new WaitForSeconds(0.3f); yield return Photo(u, "pass-" + part + "-2", new Vector3(0.9f, 0.7f, -1.5f), Vector3.zero, frame, 0);
                var mesh = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>().sharedMesh;
                Out.AppendLine($"{ammo} x{shots} through {part}: {mesh.name}, {Pieces() - made} pieces came off | " + string.Join(" > ", Shots));
                if (Mod) Expect(mesh.name.EndsWith("(damaged)"), $"{ammo} leaves its mark on {part}");
            }
            int off = panels.Count(d => d && d.Detached); yield return new WaitForSeconds(4);
            yield return Photo(u, "pass-inside", new Vector3(1.6f, 4.0f, -4.2f), new Vector3(0.3f, 2.1f, -2.0f), null, 0);
            Out.AppendLine($"after all this: {off} panels thrown off, inside burnt {InsideBurnt(u):0.00}");
            if (Mod && off > 0) Expect(InsideBurnt(u) > 0.9f, "the inside is black after an ammunition fire in a turret that already had holes");
            var a = Spawn("T55A"); var b = Spawn("T55A", near: a, offset: new Vector3(0.3f, 0.2f, 13f), yaw: 180); yield return Settle(a); yield return Settle(b);
            a.GetComponent<NwhChassis>().Unfreeze(6f, rotationOnly: false); b.GetComponent<NwhChassis>().Unfreeze(6f, rotationOnly: false); var body = b.GetComponent<Rigidbody>(); float t0 = Time.time;
            while (Time.time - t0 < 2.5f && a.GetComponent<Rigidbody>().velocity.magnitude < 0.5f) { body.velocity = b.transform.forward * 17 + Vector3.up * Mathf.Min(0, body.velocity.y); yield return new WaitForFixedUpdate(); }
            yield return new WaitForSeconds(1.5f);
            foreach (var x in new[] { a, b }) { var w = x.GetComponentsInChildren<WeaponSystem>(true).First(y => y.BarrelHitZone); Out.AppendLine($"head-on crash at 17 m/s: gun {w.BarrelHitZone.HealthPercent:0}% '{w.DamageStatus.Trim()}'"); }
            yield return Photo(a, "pass-crash", new Vector3(7f, 3f, 5f), new Vector3(0, 1.4f, 5f), null, 0);
        }

        /// <summary>How burnt the inside of a vehicle looks, 0..1: the least burnt of its materials, the way they are drawn.</summary>
        static float InsideBurnt(Vehicle u)
        {
            float least = 1; var block = new MaterialPropertyBlock();
            foreach (var r in u.GetComponentsInChildren<Renderer>())
            {
                var all = r.sharedMaterials;
                for (int i = 0; i < all.Length; i++)
                {
                    if (!all[i] || all[i].name.IndexOf("interior", StringComparison.OrdinalIgnoreCase) < 0 || !all[i].HasProperty("_ScorchAmount")) continue;
                    r.GetPropertyBlock(block, i); least = Mathf.Min(least, block.HasFloat("_ScorchAmount") ? block.GetFloat("_ScorchAmount") : all[i].GetFloat("_ScorchAmount"));
                }
            }
            return least;
        }

        /// <summary>What the pale patch in the turret of an M1IP is: the same roof hit twice, with every part of the interior painted red for the second picture.</summary>
        static IEnumerator Bustle()
        {
            foreach (var (tag, side) in new[] { ("hole", 1.15f), ("mid", 0.2f) })
            {
                var u = Spawn("M1IP"); yield return Settle(u);
                var turret = u.GetComponentsInChildren<Renderer>().First(r => r.name == "M1IP_turret"); var bone = u.GetComponentsInChildren<Transform>().First(x => x.name == "TURRET");
                var loose = u.GetComponentsInChildren<GHPC.Effects.DetachableParent>(true).ToList();
                if (tag == "hole") foreach (var m in u.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m && (m.name.Contains("interior") || m.name.StartsWith("IPM1"))).Distinct()) { var s = m.shader; Out.AppendLine("  " + m.name + " " + s.name + ": " + string.Join(" ", Enumerable.Range(0, s.GetPropertyCount()).Select(i => s.GetPropertyName(i) + ":" + s.GetPropertyType(i) + (s.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Color ? "=" + m.GetColor(s.GetPropertyName(i)) : s.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Texture ? "=" + (m.GetTexture(s.GetPropertyName(i))?.name ?? "-") : "=" + m.GetFloat(s.GetPropertyName(i)).ToString("0.##")))) + " keys " + string.Join(",", m.shaderKeywords)); }
                var way = Quaternion.LookRotation(Vector3.ProjectOnPlane(u.GetComponentsInChildren<WeaponSystem>().First().MuzzleIdentity.position - bone.position, Vector3.up));
                var frame = new GameObject("frame").transform; frame.position = new Vector3(bone.position.x, u.transform.position.y, bone.position.z); frame.rotation = way; frame.SetParent(bone, true);
                var aim = frame.TransformPoint(new Vector3(side, 2.2f, -1.6f)); Shots.Clear();
                Fire("155mm HE shell", aim + Vector3.up * 70, aim, 330); yield return new WaitForSeconds(3f);
                Out.AppendLine(tag + ": " + string.Join(" > ", Shots) + " | panels thrown off by the game: " + loose.Count(d => d && d.Detached));
                Vector3 from = new Vector3(side + 0.6f, 4.0f, -2.9f), at = new Vector3(side, 2.1f, -1.6f);
                yield return Photo(u, "bustle-" + tag, from, at, frame);
                // While the vehicle burns the game keeps setting its own burnt layer, starting from nothing.
                foreach (var f in u.GetComponentsInChildren<GHPC.Effects.FlammablesManager>()) f.ForceScorchAll(0.02f);
                yield return Photo(u, "bustle-" + tag + "-later", from, at, frame, 0);
                Out.AppendLine($"{tag}: inside burnt {InsideBurnt(u):0.00}");
                if (Mod && loose.Any(d => d && d.Detached)) Expect(InsideBurnt(u) > 0.9f, "the ammunition compartment stays black while the vehicle burns");
            }
        }

        /// <summary>Only for the eye: darts under different angles, from close by. No two holes may look alike.</summary>
        static IEnumerator Holes()
        {
            float[] angles = { 0, 8, 35, 52, 65 };
            foreach (var (name, y, x) in new[] { ("M113", 1.72f, 1.35f), ("T55A", 0.95f, 1.6f), ("BMP2", 1.5f, 1.4f) })
            {
                var u = Spawn(name); yield return Settle(u); Shots.Clear();
                for (int i = 0; i < angles.Length; i++)
                {
                    var at = new Vector3(x, y, -1.3f + i * 0.55f); var way = Quaternion.Euler(0, angles[i], 0) * Vector3.right;
                    Fire("3BM15 APFSDS-T", u.transform.TransformPoint(at + way * 60), u.transform.TransformPoint(at)); yield return new WaitForSeconds(0.3f);
                }
                Out.AppendLine(name + ": " + string.Join(" > ", Shots));
                yield return Photo(u, "holes-" + name + "-a", new Vector3(x + 1.3f, y + 0.25f, -0.7f), new Vector3(x, y, -0.85f));
                yield return Photo(u, "holes-" + name + "-b", new Vector3(x + 1.3f, y + 0.25f, 0.45f), new Vector3(x, y, 0.35f));
                yield return Photo(u, "holes-" + name + "-out", new Vector3(-x - 1.5f, y + 0.25f, -0.9f), new Vector3(-x, y, -1.0f));
            }
            var m1 = Spawn("M1IP"); yield return Settle(m1);
            for (int i = 0; i < 3; i++) { var at = new Vector3(-0.6f + i * 0.6f, 1.0f, 3.4f); Fire("3BM15 APFSDS-T", m1.transform.TransformPoint(at + new Vector3(i * 12, 0, 80)), m1.transform.TransformPoint(at), 0, 0.8f); yield return new WaitForSeconds(0.3f); }
            // Along the front deck: a glancing hit.
            for (int i = 0; i < 2; i++) { var at = new Vector3(-0.4f + i * 0.8f, 1.38f, 2.4f); Fire("3BM15 APFSDS-T", m1.transform.TransformPoint(at + new Vector3(0, 9, 80)), m1.transform.TransformPoint(at)); yield return new WaitForSeconds(0.3f); }
            yield return Photo(m1, "holes-M1IP-front", new Vector3(0.2f, 1.25f, 5.1f), new Vector3(0, 1.0f, 3.5f));
            yield return Photo(m1, "holes-M1IP-deck", new Vector3(0.2f, 2.9f, 3.9f), new Vector3(0, 1.3f, 2.4f));
        }

        /// <summary>Hits that do not get through, each from close by: darts on thick armour, autocannon and machine guns, jets, and glancing hits.</summary>
        static IEnumerator Stopped()
        {
            // The rounds of the autocannons are only there once their vehicles are.
            yield return Settle(Spawn("BMP2"));
            foreach (var (name, list) in new[]
            {
                ("M1IP", new[] {
                    ("dart-turret", "3BM15 APFSDS-T", new Vector3(-0.75f, 1.9f, 1.5f), 0f, 0f, 1), ("dart-hull", "3BM20 APFSDS-T", new Vector3(0.3f, 1.0f, 3.4f), 0f, 0f, 1),
                    ("30mm-turret", "3UBR6", new Vector3(0.75f, 1.95f, 1.5f), 0f, 0f, 4), ("heat-turret", "PG-15V HEAT", new Vector3(1.0f, 1.8f, 1.2f), 0f, 0f, 1),
                    ("dart-glance", "3BM15 APFSDS-T", new Vector3(0.4f, 1.38f, 2.4f), 0f, 4f, 1), ("30mm-glance", "3UBR6", new Vector3(-0.5f, 1.38f, 2.4f), 0f, 5f, 3) }),
                ("T72M1", new[] {
                    ("dart-glacis", "M735 APFSDS-T", new Vector3(0.5f, 1.15f, 2.7f), 0f, 0f, 1), ("apds-glacis", "M392A2 APDS-T", new Vector3(-0.4f, 1.15f, 2.7f), 0f, 0f, 1),
                    ("apds-turret", "M392A2 APDS-T", new Vector3(0.5f, 1.75f, 0.9f), 0f, 0f, 1), ("50cal-turret", "M8 API", new Vector3(-0.7f, 1.8f, 0.9f), 0f, 0f, 6) }),
                ("T55A", new[] {
                    ("30mm-turret", "3UBR6", new Vector3(0.6f, 1.75f, 0.8f), 0f, 0f, 4), ("30mm-glacis", "3UBR6", new Vector3(0.5f, 1.1f, 2.6f), 0f, 0f, 4), ("50cal-side", "M8 API", new Vector3(1.4f, 1.0f, 0f), 90f, 0f, 6),
                    ("rifle-turret", "7.62x51mm Ball M80", new Vector3(-0.6f, 1.75f, 0.8f), 0f, 0f, 10) }),
            })
            {
                var u = Spawn(name); yield return Settle(u);
                foreach (var r in u.GetComponentsInChildren<Renderer>()) if (r.sharedMaterial && r.sharedMaterial.shader.name.Contains("Net")) r.enabled = false;
                // The turret may look aside: the barrel tells where to.
                float Turn()
                {
                var barrel = u.GetComponentsInChildren<Collider>().Where(c => c.TryGetComponent<IArmor>(out var a) && a.Name != null && a.Name.Contains("barrel")).Select(c => c.bounds.center).DefaultIfEmpty(u.transform.TransformPoint(0, 0, 9)).First();
                var ahead = u.transform.InverseTransformPoint(barrel); return Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg;
                }
                foreach (var (what, ammo, aim0, yaw0, pitch, count) in list)
                {
                    bool turret = what.EndsWith("turret"); float turn = Turn(), yaw = yaw0 + (turret ? turn : 0); var aim = turret ? Quaternion.Euler(0, turn, 0) * aim0 : aim0;
                    Shots.Clear(); _hitPart = null; Transform part = null; Vector3 local = default, eye = default, shooter = u.transform.rotation * Quaternion.Euler(-pitch, yaw, 0) * Vector3.forward;
                    for (int i = 0; i < count; i++)
                    {
                        var at = aim + (count > 1 ? Quaternion.Euler(0, yaw, 0) * new Vector3((i % 3 - 1) * 0.09f + 0.013f * i, (i / 3) * 0.08f + 0.017f * (i % 2), 0) : Vector3.zero);
                        var way = Quaternion.Euler(-pitch, yaw, 0) * Vector3.forward;
                        _watch = true; Fire(ammo, u.transform.TransformPoint(at + way * 60), u.transform.TransformPoint(at)); yield return new WaitForSeconds(0.25f);
                        if (i != (count > 3 ? 1 : count / 2) || !_hitPart) continue;
                        // From where the round came, but more square to the plate. Kept with the part that was hit: turrets do not stand still.
                        part = _hitPart; local = _hitAt; var outward = part.TransformDirection(_hitOut); var side = Vector3.Cross(outward, Vector3.up).normalized;
                        eye = part.InverseTransformPoint(part.TransformPoint(local) + (outward * 0.75f + shooter * 0.35f + side * 0.25f + Vector3.up * 0.15f) * (count > 1 ? 0.75f : 0.5f));
                    }
                    Out.AppendLine($"{name} {what}: " + string.Join(" > ", Shots.Take(12)));
                    if (part) yield return Photo(u, $"stop-{name}-{what}", eye, local, part);
                }
                yield return Photo(u, $"stop-{name}-all", new Vector3(1.6f, 2.7f, 6.2f), new Vector3(0, 1.4f, 1.6f));
            }
        }

        // Stands in for the hands of the player.
        static readonly HashSet<string> Down = new HashSet<string>(); static float _wheel;
        static bool Press(string __0, ref bool __result) { if (!Down.Contains(__0)) return true; __result = true; return false; }
        static bool Wheel(string __0, ref float __result) { if (__0 != "Mouse ScrollWheel") return true; __result = _wheel; return false; }

        /// <summary>Metres flown in a while with these keys held.</summary>
        static IEnumerator Fly(Transform cam, Action<float> speed, params string[] keys)
        {
            foreach (var k in keys) Down.Add(k);
            yield return null; var from = cam.position; float t = Time.realtimeSinceStartup;
            yield return new WaitForSecondsRealtime(0.6f); speed(Vector3.Distance(from, cam.position) / (Time.realtimeSinceStartup - t)); Down.Clear(); yield return null;
        }

        static IEnumerator Scroll(float clicks, params string[] keys)
        {
            foreach (var k in keys) Down.Add(k);
            _wheel = clicks; yield return null; _wheel = 0; yield return new WaitForSecondsRealtime(0.4f); Down.Clear(); yield return null;
        }

        static IEnumerator Controls(GHPC.Camera.BufferedCameraFollow cam, Camera main, string when)
        {
            float start = cam.freeFlySpeed, sense = cam.freeCamSpeedSensitivity, a = 0, b = 0, c = 0; var fov = cam.fovRange;
            yield return Fly(cam.transform, v => a = v, "Camera Forward"); yield return Fly(cam.transform, v => b = v, "Camera Reverse", "LeftShift"); yield return Fly(cam.transform, v => c = v, "Camera Forward");
            Out.AppendLine($"{when}: {a:0.0} m/s, with Shift {b:0.0}, after that {c:0.0}");
            // Paused, the game itself flies twice as fast: it moves the camera twice in every frame.
            Expect(Mathf.Abs(a / start - (when == "paused" ? 2 : 1)) < 0.2f && Mathf.Abs(c / a - 1) < 0.2f, when + ": the normal speed is that of the game, also after Shift"); Expect(b > a * 6 && b < a * 10, when + ": Shift flies about eight times as fast");
            float wide = main.fieldOfView; yield return Scroll(3); float near = main.fieldOfView; bool same = cam.freeFlySpeed == start;
            yield return Scroll(3, "LeftShift"); float still = main.fieldOfView, faster = cam.freeFlySpeed; yield return Scroll(-3, "LeftShift"); yield return Scroll(-3); float back = main.fieldOfView;
            Out.AppendLine($"{when}: view {wide:0.0} -> {near:0.0} -> {still:0.0} -> {back:0.0} degrees, speed {start:0.00} -> {faster:0.00} -> {cam.freeFlySpeed:0.00}");
            Expect(Mathf.Abs(near / wide - 0.614f) < 0.02f && same, when + ": scrolling zooms and leaves the speed alone"); Expect(Mathf.Abs(still - near) < 0.1f && faster > start * 1.3f, when + ": Shift with the wheel changes the speed and not the view");
            Expect(Mathf.Abs(back - wide) < 0.2f && Mathf.Abs(cam.freeFlySpeed - start) < 0.01f, when + ": scrolling back gives the same view and speed"); Expect(cam.freeCamSpeedSensitivity == sense && cam.fovRange == fov, when + ": the numbers of the game are back");
        }

        /// <summary>The free camera of the game itself: which keys it has here, what the mod does to its controls, and what damage looks like through it.</summary>
        static IEnumerator FreeCam()
        {
            foreach (var what in new[] { "Pause", "Free Cam", "Camera Forward", "Camera Reverse", "Camera Pan Left", "Camera Pan Right", "Camera Raise", "Camera Lower", "Smooth Aim", "Reset Camera", "LeftShift", "LeftControl", "Toggle Tooltips", "Toggle Exterior Camera", "Cycle View", "Decrease Time Scale", "Increase Time Scale", "Screenshot", "Start AAR", "X-Ray" })
            {
                var keys = new List<string>();
                foreach (var type in new[] { Rewired.ControllerType.Keyboard, Rewired.ControllerType.Mouse })
                    foreach (var m in GHPC.Utility.InputUtil.MainPlayer.controllers.maps.ElementMapsWithAction(type, what, false)) keys.Add(m.elementIdentifierName + (m.enabled ? "" : " (off)"));
                Out.AppendLine($"KEY {what}: {string.Join(" / ", keys.Distinct())}");
            }
            var u = Spawn("T72M1"); yield return Settle(u);
            Fire("9M14M Malyutka-M", u.transform.TransformPoint(new Vector3(60, 1, 0.5f)), u.transform.TransformPoint(new Vector3(0, 1, 0.5f))); yield return new WaitForSeconds(2);
            Fire("155mm HE shell", u.transform.TransformPoint(new Vector3(3.4f, 60, 0.5f)), u.transform.TransformPoint(new Vector3(3.4f, 0, 0.5f)), 330); yield return new WaitForSeconds(4);
            var man = GHPC.Camera.CameraManager.Instance; var cam = man.CameraFollow; var main = GHPC.Camera.CameraManager.MainCam;
            Out.AppendLine($"near clip {main.nearClipPlane} fov {main.fieldOfView} slot {(GHPC.Camera.CameraSlot.ActiveInstance ? GHPC.Camera.CameraSlot.ActiveInstance.name : "-")}");
            GHPC.State.TimeController.Pause(); cam.ToggleFreeFlyMode(); yield return new WaitForSecondsRealtime(0.5f);
            Out.AppendLine($"paused {GHPC.State.TimeController.Paused} time {Time.timeScale} free {cam.IsInFreeFlyMode}"); Expect(cam.IsInFreeFlyMode && GHPC.State.TimeController.Paused, "the free camera of the game works while paused");
            var h = new HarmonyLib.Harmony("GhpcDestruction.GameTest.hands");
            h.Patch(AccessTools.Method(typeof(Rewired.Player), "GetButton", new[] { typeof(string) }), prefix: new HarmonyMethod(typeof(Scenarios), nameof(Press)));
            h.Patch(AccessTools.Method(typeof(Rewired.Player), "GetAxis", new[] { typeof(string) }), prefix: new HarmonyMethod(typeof(Scenarios), nameof(Wheel)));
            yield return Controls(cam, main, "paused"); GHPC.State.TimeController.Unpause(); yield return null; yield return Controls(cam, main, "running");
            if (Mod)
            {
                var on = (MelonLoader.MelonPreferences_Entry<bool>)AccessTools.Field(_settings, "_cam").GetValue(null); float speed = cam.freeFlySpeed, view = main.fieldOfView;
                on.Value = false; yield return Scroll(3); Expect(Mathf.Abs(main.fieldOfView - view) < 0.1f && cam.freeFlySpeed > speed * 1.1f && cam.freeFlySpeed < speed * 1.2f, "switched off, the wheel changes the speed again, as in the game");
                on.Value = true; cam.freeFlySpeed = speed;
            }
            GHPC.State.TimeController.Pause(); yield return null;
            int n = 0;
            foreach (var (from, at) in new[] { (new Vector3(8, 3, 4), new Vector3(0, 1, 0)), (new Vector3(3.6f, 1.6f, 1.4f), new Vector3(1.5f, 1, 0.5f)), (new Vector3(2.5f, 1.2f, 0.7f), new Vector3(1.5f, 1, 0.5f)) })
            {
                cam.transform.position = u.transform.TransformPoint(from); cam.ForceAimPoint(u.transform.TransformPoint(at)); yield return new WaitForSecondsRealtime(0.6f);
                Out.AppendLine($"camera wanted {u.transform.TransformPoint(from).ToString("0.00")} is {main.transform.position.ToString("0.00")} looks {main.transform.forward.ToString("0.00")} fov {main.fieldOfView:0}");
                var rt = new RenderTexture(1920, 1080, 24); var was = main.targetTexture; main.targetTexture = rt; main.Render(); main.targetTexture = was;
                var old = RenderTexture.active; RenderTexture.active = rt; var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); tex.Apply(); RenderTexture.active = old;
                File.WriteAllBytes(Path.Combine(GameTestMod.OutDir, "freecam-" + ++n + ".png"), tex.EncodeToPNG());
            }
            cam.ToggleFreeFlyMode(); GHPC.State.TimeController.Unpause(); yield return new WaitForSeconds(0.5f); Expect(!cam.IsInFreeFlyMode && Time.timeScale == 1, "and gives the game back afterwards");
        }

        static IEnumerator Missile()
        {
            foreach (var (name, ammo, y, z) in new[] { ("M1IP", "9M112 Kobra", 1.0f, 0.3f), ("T72M1", "M456A2 HEAT-FS-T", 1.0f, -0.4f), ("BMP2", "9M14M Malyutka-M", 1.2f, 0.5f), ("BMP2", "3OF412 HE-T", 1.2f, 0.5f), ("M113", "M393 HEP-T", 1.4f, 0.3f) })
            {
                var u = Spawn(name); yield return Settle(u);
                var before = Health(u); Shots.Clear();
                Fire(ammo, u.transform.TransformPoint(new Vector3(120, y, z)), u.transform.TransformPoint(new Vector3(0, y, z)));
                yield return new WaitForSeconds(1.4f);
                var lost = Lost(u, before);
                Out.AppendLine($"{ammo} on side of {name}: wounds={Wounds(u)} parts hurt={lost.Count} crew hurt={lost.Count(l => l.Contains("'s "))} | " + string.Join(" > ", Shots.Take(8)) + " | " + string.Join(", ", lost.Where(l => !l.Contains("'s ")).Take(10)));
                Expect(Wounds(u) > 0, $"{ammo} leaves lasting damage on {name}");
                yield return Photo(u, "missile-" + name + "-" + ammo.Split(' ')[0], new Vector3(5.5f, 2.3f, 2.5f), new Vector3(1.2f, y, z));
                yield return Photo(u, "missile-" + name + "-" + ammo.Split(' ')[0] + "-close", new Vector3(3.1f, y + 0.5f, z + 0.5f), new Vector3(1.4f, y, z));
            }
        }

        static IEnumerator Ram()
        {
            foreach (var (a, b, v) in new[] { ("T72M1", "BMP2", 10f), ("M1IP", "T55A", 14f), ("M1IP", "UAZ469", 9f), ("T55A", "T55A", 1.8f) })
            {
                var hit = Spawn(b); var hitter = Spawn(a, near: hit, offset: new Vector3(11, 0.2f, 0.6f), yaw: -90);
                yield return Settle(hit); yield return Settle(hitter);
                var h0 = Health(hit); var r0 = Health(hitter);
                var rb = hitter.GetComponent<Rigidbody>(); var chassis = hitter.GetComponent<NwhChassis>(); var other = hit.GetComponent<Rigidbody>();
                float t0 = Time.time, top = 0; bool met = false;
                chassis.Unfreeze(6f, rotationOnly: false); hit.GetComponent<NwhChassis>().Unfreeze(6f, rotationOnly: false);
                Vector3 dir = (hit.transform.position - hitter.transform.position); dir.y = 0; dir.Normalize();
                while (Time.time - t0 < 4f && !met)
                {
                    rb.velocity = dir * v + Vector3.up * Mathf.Min(0, rb.velocity.y);
                    yield return new WaitForFixedUpdate();
                    top = Mathf.Max(top, rb.velocity.magnitude);
                    met = other.velocity.magnitude > 0.4f;
                }
                yield return new WaitForSeconds(1.2f);
                var lh = Lost(hit, h0); var lr = Lost(hitter, r0);
                Out.AppendLine($"{a} rams {b} at {v} m/s (met={met}, top {top:0.0}): {b}: {string.Join(", ", lh.Where(l => !l.Contains("'s ")))} crew={lh.Count(l => l.Contains("'s "))} || {a}: {string.Join(", ", lr.Where(l => !l.Contains("'s ")))} crew={lr.Count(l => l.Contains("'s "))}");
                if (b == "BMP2") Expect(lh.Any(l => l.Contains("track")), "ramming at 10 m/s breaks the track of a BMP-2");
                if (v < 2) Expect(lh.Count == 0 && lr.Count == 0, "bumping at walking pace does nothing");
                rb.isKinematic = true; hitter.gameObject.SetActive(false); // out of the picture
                yield return Photo(hit, "ram-" + b + "-" + v, new Vector3(5.5f, 2.6f, 3.5f), new Vector3(1.2f, 1f, 0.4f));
            }
        }

        /// <summary>Not a test of the mod: the same picture with different camera settings, to tell a fault of the camera from one of the game.</summary>
        static IEnumerator Look()
        {
            var u = Spawn("T55A"); yield return Settle(u);
            Vector3 from = new Vector3(5.5f, 2.2f, 1.5f), at = new Vector3(1.2f, 1f, -0.3f);
            yield return Photo(u, "look-base", from, at);
            _cam.allowHDR = true; yield return Photo(u, "look-hdr", from, at); _cam.allowHDR = false;
            _cam.renderingPath = RenderingPath.Forward; yield return Photo(u, "look-forward", from, at); _cam.renderingPath = RenderingPath.DeferredShading;
            var light = _cam.GetComponentInChildren<Light>(); light.enabled = false; yield return Photo(u, "look-nolight", from, at); light.enabled = true;
            foreach (var c in Resources.FindObjectsOfTypeAll<Camera>()) if (c.gameObject.scene.IsValid()) Out.AppendLine($"camera {c.name} enabled={c.enabled} path={c.renderingPath}/{c.actualRenderingPath} hdr={c.allowHDR} main={c == Camera.main} mask={c.cullingMask:X} depthMode={c.depthTextureMode} post={string.Join(",", c.GetComponents<MonoBehaviour>().Where(x => x).Select(x => x.GetType().Name + (x.enabled ? "" : "(off)")))}");
            var tracks = u.GetComponentsInChildren<Renderer>().Where(r => r.sharedMaterial && r.sharedMaterial.shader.name.Contains("Track")).ToArray();
            foreach (var r in tracks)
            {
                var m = r.sharedMaterial; var s = m.shader;
                Out.AppendLine($"track {r.name} queue={m.renderQueue} keywords={string.Join(",", m.shaderKeywords)} passes={string.Join(",", Enumerable.Range(0, m.passCount).Select(m.GetPassName))} probes={r.reflectionProbeUsage} lightprobes={r.lightProbeUsage}");
                for (int i = 0; i < s.GetPropertyCount(); i++)
                {
                    string n = s.GetPropertyName(i); var t = s.GetPropertyType(i);
                    Out.AppendLine($"   {n} = {(t == UnityEngine.Rendering.ShaderPropertyType.Texture ? (m.GetTexture(n) ? m.GetTexture(n).name : "none") : t == UnityEngine.Rendering.ShaderPropertyType.Color ? m.GetColor(n).ToString() : t == UnityEngine.Rendering.ShaderPropertyType.Vector ? m.GetVector(n).ToString() : m.GetFloat(n).ToString("0.###"))}");
                }
                break;
            }
            foreach (var r in tracks) r.enabled = false; yield return Photo(u, "look-notracks", from, at); foreach (var r in tracks) r.enabled = true;
            foreach (var r in tracks) r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off; yield return Photo(u, "look-noprobes", from, at);
        }

        // ---- wheels

        static object WheelsOf(Vehicle u) => AccessTools.Property(AccessTools.TypeByName("GhpcDestruction.Runtime.UnitParts"), "Wheels").GetValue(AccessTools.Method(AccessTools.TypeByName("GhpcDestruction.Runtime.UnitParts"), "Of").Invoke(null, new object[] { u }));

        /// <summary>State of every wheel and how high its axle is above the ground.</summary>
        static List<(string Harm, float High)> WheelState(Vehicle u)
        {
            var all = new List<(string, float)>(); if (!Mod) return all;
            foreach (var w in (IEnumerable)WheelsOf(u))
            {
                var node = (Transform)AccessTools.Field(w.GetType(), "Node").GetValue(w);
                all.Add((AccessTools.Field(w.GetType(), "Harm").GetValue(w).ToString(), Physics.Raycast(node.position + Vector3.up * 5, Vector3.down, out var h, 20, 1 << LayerMask.NameToLayer("Terrain")) ? h.distance - 5 : -99));
            }
            return all;
        }


        /// <summary>Heavy shells beside the wheels: right next to them, a few metres away and further off.</summary>
        static IEnumerator WheelShells(params (string Name, float Side)[] all)
        {

            foreach (var (name, side) in all)
            {
                var u = Spawn(name); yield return Settle(u);
                var c = u.GetComponent<NwhChassis>().VehicleController; var hit = c.axles[c.axles.Count / 2].rightWheel.wheelController.Visual.transform; var hub = u.transform.InverseTransformPoint(hit.position);
                Vector3 from = new Vector3(hub.x + 4.4f, 1.5f, hub.z + 1.6f), at = new Vector3(hub.x, 0.55f, hub.z); string pic = $"wheels-{name}-{side:0.0}";
                yield return Photo(u, pic + "-1", from, at);
                int made = Pieces(); float roll = u.transform.eulerAngles.z; var was = WheelState(u); var aim = u.transform.TransformPoint(new Vector3(hub.x + side, 0, hub.z));
                Fire("155mm HE shell", aim + Vector3.up * 60 + u.transform.right * 42, aim, 330); yield return new WaitForSeconds(0.5f);
                yield return Photo(u, pic + "-2", from, at, null, 0);
                yield return Photo(u, pic + "-3", from, at, null, 3f);
                yield return Photo(u, pic + "-4", new Vector3(hub.x + 6.5f, 3.2f, hub.z - 5f), new Vector3(0, 0.7f, hub.z), null, 0);
                var now = WheelState(u);
                // One of every kind of damage on this side, from close by.
                var parts = Mod ? ((IEnumerable)WheelsOf(u)).Cast<object>().ToList() : new List<object>(); var seen = new HashSet<string>();
                for (int i = 1; i < parts.Count; i += 2)
                    if (now[i].Harm != "None" && seen.Add(now[i].Harm)) { var p = u.transform.InverseTransformPoint(((Transform)AccessTools.Field(parts[i].GetType(), "Node").GetValue(parts[i])).position); yield return Photo(u, pic + "-" + now[i].Harm, p + new Vector3(1.7f, 0.35f, 0.7f), p, null, 0); }
                Out.AppendLine($"155 mm at {side} m of the wheels of {name}: {Pieces() - made} pieces, roll {Mathf.DeltaAngle(roll, u.transform.eulerAngles.z):0.0} deg, {TrackState(u)}, " + Resting());
                Out.AppendLine("    " + string.Join(", ", now.Select((x, i) => $"{(i % 2 == 0 ? "L" : "R")}{i / 2 + 1} {x.Harm} {was[i].High:0.00}>{x.High:0.00}")));
                bool tracked = c.tracks.trackedVehicle; int off = now.Count(x => x.Harm == "Off"), hurt = now.Count(x => x.Harm != "None");
                if (side <= 1.5f) Expect(off > 0, $"a shell right beside a {name} takes a wheel off"); else if (!tracked) Expect(hurt > 0, $"a shell at {side} m damages the tires of a {name}");
                if (Mod) Expect(now.All(x => x.High > -0.25f), $"no axle of the {name} is under the ground");
            }
        }

        /// <summary>Rounds straight at a wheel, and driving on with flat tires.</summary>
        static IEnumerator WheelRounds()
        {
            foreach (var (name, ammo, shots, want) in new[] { ("BTR60PB", "B-32 API", 6, "Flat"), ("URAL375D", "M8 API", 6, "Flat"), ("M1IP", "BR-412D", 5, "Off"), ("M60A3TTS", "3OF412 HE-T", 2, "Off"), ("T72M1", "M456A2", 1, null), ("T55A", "M735", 1, null) })
            {
                var u = Spawn(name); yield return Settle(u);
                var c = u.GetComponent<NwhChassis>().VehicleController; var wheel = c.axles[1].rightWheel.wheelController.Visual.transform; float R = c.tracks.trackedVehicle ? 0.2f : 0.45f;
                string round; try { round = Ammo(ammo).Name; } catch (Exception e) { Out.AppendLine(e.Message); continue; }
                for (int i = 0; i < shots; i++) { var aim = wheel.position + u.transform.up * (Mathf.Sin(i * 2.1f + 0.6f) * R) + u.transform.forward * (Mathf.Cos(i * 2.1f + 0.6f) * R); Fire(round, aim + u.transform.right * 25 + Vector3.up * 1.5f, aim); yield return new WaitForSeconds(0.25f); }
                yield return new WaitForSeconds(1);
                var hub = u.transform.InverseTransformPoint(wheel.position); yield return Photo(u, "rounds-" + name, hub + new Vector3(2.2f, 0.7f, 0.9f), hub, null, 0.5f);
                Out.AppendLine($"{shots} x {round} at a wheel of {name}: " + string.Join(", ", WheelState(u).Select(x => x.Harm)));
                if (want != null) Expect(WheelState(u).Any(x => x.Harm == want), $"{round} leaves a wheel of the {name} {want}");
                if (name != "URAL375D") continue;
                // The flat part of the tire has to stay at the bottom while the wheel turns.
                var rb = u.GetComponent<Rigidbody>(); u.GetComponent<NwhChassis>().Unfreeze(6f, rotationOnly: false); float t0 = Time.time; var from = u.transform.position;
                while (Time.time - t0 < 1.3f) { rb.velocity = u.transform.forward * 7 + Vector3.up * Mathf.Min(0, rb.velocity.y); yield return new WaitForFixedUpdate(); }
                yield return Photo(u, "rounds-" + name + "-driving", hub + new Vector3(2.2f, 0.7f, 0.9f), hub, null, 0);
                Out.AppendLine($"    drove {Vector3.Distance(from, u.transform.position):0.0} m, axles " + string.Join(" ", WheelState(u).Select(x => x.High.ToString("0.00")))); Expect(WheelState(u).All(x => x.High > 0), "flat tires carry the vehicle while it drives");
            }
        }

        /// <summary>Vehicles of other mods that hide a vehicle of the game and draw their own over it. What is hidden may not come flying out.</summary>
        static IEnumerator Own()
        {
            var names = UnitSpawner.Instance.PrefabLookup.AllUnits.Select(x => x.Name).Distinct().Where(x => x.StartsWith("UK_") || x.Contains("292") || x.Contains("FV438")).ToList(); Out.AppendLine("vehicles of other mods: " + string.Join(", ", names));
            foreach (string name in names.Where(x => x.Contains("MK3") || x.Contains("MK10") || !x.StartsWith("UK_CH")))
            {
                var u = Spawn(name); yield return Settle(u); yield return new WaitForSeconds(1);
                var c = u.GetComponent<NwhChassis>().VehicleController; var hub = u.transform.InverseTransformPoint(c.axles[c.axles.Count / 2].rightWheel.wheelController.Visual.transform.position);
                Vector3 from = new Vector3(hub.x + 6f, 1.7f, hub.z + 2.6f), at = new Vector3(hub.x, 0.7f, hub.z); string pic = "own-" + name;
                var seen = u.GetComponentsInChildren<Renderer>(false).Where(r => r.enabled && (r is MeshRenderer || r is SkinnedMeshRenderer)).ToList();
                Out.AppendLine($"{name}: {seen.Count(r => !r.forceRenderingOff)} parts drawn, {seen.Count(r => r.forceRenderingOff)} hidden; wheels of the mod " + (Mod ? WheelState(u).Count : 0));
                yield return Photo(u, pic + "-1", from, at); int made = Pieces(); var aim = u.transform.TransformPoint(new Vector3(hub.x + 1, 0, hub.z));
                Fire("155mm HE shell", aim + Vector3.up * 60 + u.transform.right * 42, aim, 330); yield return new WaitForSeconds(0.5f);
                yield return Photo(u, pic + "-2", from, at, null, 0);
                yield return Photo(u, pic + "-3", from, at, null, 3f);
                yield return Photo(u, pic + "-4", new Vector3(hub.x + 7f, 3.6f, hub.z - 6f), new Vector3(0, 0.7f, hub.z), null, 0);
                Out.AppendLine($"    {Pieces() - made} pieces, " + string.Join(", ", WheelState(u).Select((x, i) => $"{(i % 2 == 0 ? "L" : "R")}{i / 2 + 1} {x.Harm} {x.High:0.00}")));
                if (!Mod) continue;
                var ghosts = u.GetComponentsInChildren<Renderer>(true).Where(r => r.forceRenderingOff && (r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh) is Mesh m && m && m.name.EndsWith("(damaged)")).Select(r => r.name).ToList();
                Expect(ghosts.Count == 0, $"no damage to parts of the {name} that nobody sees" + (ghosts.Count > 0 ? ": " + string.Join(", ", ghosts) : ""));
                int off = 0, still = 0; foreach (var w in (IEnumerable)WheelsOf(u)) if (AccessTools.Field(w.GetType(), "Harm").GetValue(w).ToString() == "Off") { off++; if (((Transform)AccessTools.Field(w.GetType(), "Node").GetValue(w)).TryGetComponent<Renderer>(out var r) && r.enabled) still++; }
                Expect(off > 0 && still == 0, $"the wheels you see come off the {name}: {off} off, {still} still drawn"); Expect(TrackCut(u, 1), $"its track breaks");
            }
        }

        /// <summary>What the game itself says about the tracks, also without the mod.</summary>
        static string TrackState(Vehicle u)
        {
            var d = u.GetComponentInChildren<ChassisDamageManager>(); string Say(GHPC.Equipment.DestructibleComponent z) => !z ? "no health" : z.IsDestroyed ? "broken" : "whole";
            return d ? $"tracks in the game: left {Say(d.LeftTrackHitZone)}, right {Say(d.RightTrackHitZone)}" : "no tracks";
        }

        /// <summary>Whether the model of a track that is on screen has a gap in it.</summary>
        static bool TrackCut(Vehicle u, int side)
        {
            var type = AccessTools.TypeByName("GhpcDestruction.Runtime.UnitParts"); var t = ((Array)AccessTools.Property(type, "Tracks").GetValue(AccessTools.Method(type, "Of").Invoke(null, new object[] { u }))).GetValue(side);
            return ((IEnumerable)AccessTools.Field(t.GetType(), "Models").GetValue(t)).Cast<SkinnedMeshRenderer>().Any(s => s && s.enabled && !s.forceRenderingOff && s.sharedMesh.name.EndsWith("(damaged)"));
        }

        /// <summary>Every kind of track in the game, broken between two wheels.</summary>
        static IEnumerator Tracks(bool second)
        {
            var all = new[] { "M1IP", "T72M1", "M113", "T55A", "BMP2", "LEO2", "M60A3TTS", "LEO1A3", "T64A", "T80B", "MARDERA1", "M2BRADLEY", "PT76B", "T3485" }; int n = 0;
            foreach (string name in all.Where((x, i) => i % 2 == (second ? 1 : 0)))
            {
                var u = Spawn(name); yield return Settle(u); var c = u.GetComponent<NwhChassis>().VehicleController; int k = c.axles.Count / 2; Vector3 Hub(int i) => u.transform.InverseTransformPoint(c.axles[i].rightWheel.wheelController.Visual.transform.position);
                var hub = (Hub(k) + Hub(k - 1)) * 0.5f; int made = Pieces(); float tnt = new[] { 0f, 3f, 20f }[n++ % 3];
                if (Mod) AccessTools.Method(AccessTools.TypeByName("GhpcDestruction.Runtime.TrackDamage"), "Note").Invoke(null, new object[] { u, u.transform.TransformPoint(new Vector3(hub.x + 0.3f, 0.1f, hub.z)), tnt });
                var zone = u.GetComponentInChildren<GHPC.Vehicle.ChassisDamageManager>()?.RightTrackHitZone;
                if (!zone) { Out.AppendLine($"{name}: no health for the track"); if (Mod) AccessTools.Method(AccessTools.TypeByName("GhpcDestruction.Runtime.TrackDamage"), "Thrown").Invoke(null, new object[] { u, u.GetComponent<NwhChassis>(), false }); }
                else zone.SetHealthPercent(0);
                yield return new WaitForSeconds(0.3f);
                yield return Photo(u, "tracks-" + name + "-1", new Vector3(hub.x + 4.2f, 1.5f, hub.z + 1.8f), new Vector3(hub.x, 0.4f, hub.z), null, 2.4f);
                yield return Photo(u, "tracks-" + name + "-2", new Vector3(hub.x + 1.7f, 0.75f, hub.z + 1.1f), new Vector3(hub.x, 0.1f, hub.z), null, 0);
                Out.AppendLine($"{name}: {Pieces() - made} pieces, {Resting()}"); if (Mod) Expect(TrackCut(u, 1) && !TrackCut(u, 0) && Pieces() == made + 1, $"the right track of the {name} loses one piece, the left one stays whole");
            }
        }

        /// <summary>Heavy shells on the edge of a turret: the burnt hole may not stick out on the other side.</summary>
        static IEnumerator Corner()
        {
            foreach (var (name, x, z) in new[] { ("M1IP", 1.55f, -1.2f), ("M1IP", 1.7f, -2.2f), ("M1IP", 1.4f, -3f), ("T55A", 0.95f, 0.2f), ("LEO1A3", 1.1f, -0.8f), ("M60A3TTS", 1.2f, -1.2f) })
            {
                var u = Spawn(name); yield return Settle(u); var aim = u.transform.TransformPoint(new Vector3(x, 0, z));
                Fire("155mm HE shell", aim + Vector3.up * 70, aim, 330); yield return new WaitForSeconds(0.5f);
                yield return Photo(u, $"corner-{name}-{x}-{z}-1", new Vector3(5.2f, 1.6f, z - 2.2f), new Vector3(x, 1.7f, z), null, 1);
                yield return Photo(u, $"corner-{name}-{x}-{z}-2", new Vector3(4.2f, 4.4f, z + 2.5f), new Vector3(x, 1.8f, z), null, 0);
                yield return Photo(u, $"corner-{name}-{x}-{z}-3", new Vector3(3.6f, 0.9f, z + 0.6f), new Vector3(x, 0.7f, z), null, 0);
            }
        }

        // ---- tools

        internal static Vehicle Spawn(string name, Vehicle near = null, Vector3 offset = default, float yaw = 0, Vector3? at = null)
        {
            Vector3 p; Quaternion q;
            if (near) { p = near.transform.TransformPoint(offset); q = near.transform.rotation * Quaternion.Euler(0, yaw, 0); }
            else if (at != null) { p = at.Value; q = Quaternion.identity; _slot++; }
            // Rows of three: further to that side the forest starts, where trees stop shells and leaves hide the pictures.
            else { p = _origin + new Vector3(45f * (_slot / 3 + 1), 0, 45f * (_slot % 3 - 2)); q = Quaternion.identity; _slot++; }
            if (Physics.Raycast(new Vector3(p.x, p.y + 200, p.z), Vector3.down, out var h, 500, 1 << LayerMask.NameToLayer("Terrain"))) p = h.point + Vector3.up * 0.5f;
            var u = UnitSpawner.Instance.SpawnUnit(name, new UnitMetaData { Name = "test " + name + _slot, Position = p, Rotation = q, Allegiance = Faction.Neutral }) as Vehicle;
            if (u == null) throw new InvalidOperationException("could not spawn " + name);
            return u;
        }

        internal static IEnumerator Settle(Vehicle u) { u.GetComponent<NwhChassis>()?.Unfreeze(1.5f, rotationOnly: false); yield return new WaitForSeconds(1.6f); }

        static AmmoType Ammo(string name)
        {
            var all = Resources.FindObjectsOfTypeAll<AmmoCodexScriptable>().Select(x => x.AmmoType).ToList();
            return all.FirstOrDefault(a => a.Name == name) ?? all.FirstOrDefault(a => a.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) ?? throw new InvalidOperationException("no ammo " + name);
        }

        internal static void Fire(string ammo, Vector3 from, Vector3 at, float speed = 0, float speedShare = 1)
        {
            var info = Ammo(ammo);
            var r = LiveRoundUtility.GetNewLiveRound(info);
            // Aim off for the drop on the way.
            float time = Vector3.Distance(from, at) / ((speed > 0 ? speed : info.MuzzleVelocity) * speedShare); if (Mathf.Abs((at - from).normalized.y) < 0.5f) from += Vector3.up * (4.9f * time * time);
            r.Info = info; r.transform.position = from; r.transform.rotation = Quaternion.LookRotation(at + (Mathf.Abs((at - from).normalized.y) < 0.5f ? Vector3.up * (4.9f * time * time) : Vector3.zero) - from);
            r.MaxSpeed = speed > 0 ? speed : info.MuzzleVelocity; r.CurrentSpeed = r.MaxSpeed * speedShare;
            r.UseGravity = false; r.Guided = false; r.IsSpall = false; r.NpcRound = true;
            r.Init();
        }

        static IEnumerable<Part> Parts(Vehicle u) => Resources.FindObjectsOfTypeAll<Part>().Where(p => p.gameObject.scene.IsValid() && p.Unit == u);
        static Dictionary<Part, float> Health(Vehicle u) => Parts(u).ToDictionary(p => p, p => p.HealthPercent);
        static List<string> Lost(Vehicle u, Dictionary<Part, float> before) => before.Where(k => k.Key && k.Key.HealthPercent < k.Value - 0.5f).Select(k => $"{k.Key.Name} {k.Value:0}>{k.Key.HealthPercent:0}%".Replace(">0%", "> 0%")).ToList();

        static int Wounds(Vehicle u)
        {
            if (!Mod) return 0;
            var count = AccessTools.Method(_state, "WoundCount");
            return Resources.FindObjectsOfTypeAll<MonoBehaviour>().Where(m => m is IArmor a && m.gameObject.scene.IsValid() && ReferenceEquals(a.Unit, u)).Sum(m => (int)count.Invoke(null, new object[] { m }));
        }

        static Camera _cam; static RenderTexture _rt;
        static IEnumerator Photo(Vehicle u, string name, Vector3 localFrom, Vector3 localAt, Transform frame = null, float wait = 1, bool smoke = false)
        {
            // Smoke and the queue of the mod need a moment.
            if (wait > 0) yield return new WaitForSeconds(wait);
            for (int i = 0; i < 90 && !smoke && Mod && (int)AccessTools.Property(_mesh, "Pending").GetValue(null) > 0; i++) yield return null;
            if (!smoke) foreach (var ps in UnityEngine.Object.FindObjectsOfType<ParticleSystem>()) ps.Clear(true);
            yield return null;
            if (!_cam)
            {
                _cam = new GameObject("test camera").AddComponent<Camera>(); _cam.enabled = false; _cam.fieldOfView = 50; _cam.nearClipPlane = 0.05f; _cam.farClipPlane = 800;
                _cam.renderingPath = RenderingPath.DeferredShading; _cam.allowHDR = false; _cam.backgroundColor = new Color(0.55f, 0.65f, 0.75f); _cam.clearFlags = CameraClearFlags.SolidColor;
                // Only the layers the player sees; the game draws white helper surfaces for its track marks on another one.
                if (Camera.main) _cam.cullingMask = Camera.main.cullingMask;
                _rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32); _cam.targetTexture = _rt;
                var light = new GameObject("test light").AddComponent<Light>(); light.type = LightType.Point; light.range = 14; light.intensity = 1.1f; light.transform.SetParent(_cam.transform, false); light.transform.localPosition = new Vector3(-1.5f, 1.5f, 0);
            }
            if (!frame) frame = u.transform;
            _cam.transform.position = frame.TransformPoint(localFrom); _cam.transform.LookAt(frame.TransformPoint(localAt), Vector3.up);
            _cam.Render();
            var old = RenderTexture.active; RenderTexture.active = _rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply(); RenderTexture.active = old;
            File.WriteAllBytes(Path.Combine(GameTestMod.OutDir, name + ".png"), tex.EncodeToPNG());
            UnityEngine.Object.Destroy(tex);
        }
    }
}
