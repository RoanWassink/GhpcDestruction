using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using GHPC;
using GHPC.Mission;
using GHPC.Mission.Data;
using GHPC.Vehicle;
using UnityEngine;
using UnityEngine.Rendering;

namespace GhpcDestruction.GameTest
{
    static class ArmorProbe
    {
        public static readonly string[] Names = { "M1IP", "T72M1", "T80B", "BMP2", "M2BRADLEY", "LEO2", "M113", "UAZ469", "M60A3TTS", "T64B1" };

        public static List<Vehicle> Spawn(Vector3 origin)
        {
            var list = new List<Vehicle>();
            for (int i = 0; i < Names.Length; i++)
            {
                var p = origin + new Vector3(14f * (i + 1), 0, 0);
                if (Physics.Raycast(p + Vector3.up * 200, Vector3.down, out var h, 500, 1 << LayerMask.NameToLayer("Terrain"))) p = h.point + Vector3.up * 0.6f;
                var u = UnitSpawner.Instance.SpawnUnit(Names[i], new UnitMetaData { Name = "test " + Names[i], Position = p, Rotation = Quaternion.identity, Allegiance = Faction.Neutral });
                if (u is Vehicle v) list.Add(v);
            }
            return list;
        }

        public static void Dump(string path)
        {
            var sb = new StringBuilder();
            var all = Resources.FindObjectsOfTypeAll<MonoBehaviour>().Where(m => m is IArmor && m.gameObject.scene.IsValid()).ToList();
            var byUnit = all.GroupBy(m => ((IArmor)m).Unit as Unit);
            var seen = new HashSet<string>();
            foreach (var g in byUnit)
            {
                if (g.Key == null || !seen.Add(g.Key.UniqueName)) continue;
                sb.AppendLine().AppendLine("=== " + g.Key.UniqueName + " pieces=" + g.Count() + " root=" + g.First().transform.root.name + " underUnit=" + g.Count(m => m.transform.IsChildOf(g.Key.transform)));
                foreach (var m in g)
                {
                    var a = (IArmor)m; var c = m.GetComponent<Collider>(); var mc = c as MeshCollider;
                    sb.AppendLine(a.GetType().Name[0] + " '" + a.Name + "' go=" + m.name + " ke=" + a.SabotRha.ToString("0") + " ce=" + a.HeatRha.ToString("0") + " simple=" + a.SimpleRha.ToString("0") + " mat=" + (a.ArmorType ? a.ArmorType.name : "-") + (a.IsEra ? " ERA" : "") + (a.IsSlatArmor ? " SLAT" : "") + " layer=" + m.gameObject.layer + " tag=" + m.tag + " " + (c ? c.GetType().Name + (mc && mc.convex ? "(convex)" : "") + " trig=" + c.isTrigger : "none") + " size=" + (c ? c.bounds.size.ToString("0.00") : "-") + " root=" + m.transform.root.name);
                }
                foreach (var d in Resources.FindObjectsOfTypeAll<GHPC.Equipment.DestructibleComponent>().Where(d => d.gameObject.scene.IsValid() && d.Unit == g.Key))
                    sb.AppendLine("D '" + d.Name + "' hp=" + d.Health + " thr=" + d.DamageThreshold + " press=" + d.PressureTolerance + " local=" + g.Key.transform.InverseTransformPoint(d.transform.position).ToString("0.0"));
            }
            File.WriteAllText(path, sb.ToString());
        }

        /// <summary>Can the vertex data of a non-readable mesh be read back from the GPU, and how long does it take?</summary>
        public static string Readback(IEnumerable<Vehicle> units)
        {
            var sb = new StringBuilder();
            foreach (var u in units)
                foreach (var r in u.GetComponentsInChildren<Renderer>())
                {
                    var m = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                    if (!m || m.vertexCount < 4000 || r.gameObject.layer != 0) continue;
                    var sw = Stopwatch.StartNew();
                    try
                    {
                        long sum = 0; var info = "";
                        for (int i = 0; i < m.vertexBufferCount; i++)
                            using (var vb = m.GetVertexBuffer(i)) { var b = new byte[vb.count * vb.stride]; vb.GetData(b); sum += b.Length; if (i == 0) { var min = Vector3.positiveInfinity; var max = Vector3.negativeInfinity; for (int v = 0; v < m.vertexCount; v++) { var p = new Vector3(BitConverter.ToSingle(b, v * vb.stride), BitConverter.ToSingle(b, v * vb.stride + 4), BitConverter.ToSingle(b, v * vb.stride + 8)); min = Vector3.Min(min, p); max = Vector3.Max(max, p); } info = " size=" + (max - min).ToString("0.00") + " bounds=" + m.bounds.size.ToString("0.00"); } }
                        using (var ib = m.GetIndexBuffer()) { var b = new byte[ib.count * ib.stride]; ib.GetData(b); sum += b.Length; }
                        sb.AppendLine(u.UniqueName + " " + r.name + " read=" + m.isReadable + " bytes=" + sum + info + " bind=" + m.bindposes.Length + " bones=" + ((r as SkinnedMeshRenderer)?.bones.Length ?? 0) + " lod=" + (r.GetComponentInParent<LODGroup>() != null) + " mat=" + string.Join(";", r.sharedMaterials.Select(x => x ? x.shader.name : "null")) + " ms=" + sw.Elapsed.TotalMilliseconds.ToString("0.00"));
                    }
                    catch (Exception e) { sb.AppendLine(u.UniqueName + " " + r.name + " FAILED " + e.GetType().Name + " " + e.Message); }
                }
            return sb.ToString();
        }
    }
}
