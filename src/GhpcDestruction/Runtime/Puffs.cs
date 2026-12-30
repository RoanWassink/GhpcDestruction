using System;
using System.Collections.Generic;
using System.Linq;
using GHPC.Effects;
using GhpcDestruction.Logic;
using HarmonyLib;
using UnityEngine;

namespace GhpcDestruction.Runtime
{
    /// <summary>Where a round went into or out of loose gear, as the worker found it.</summary>
    struct Puff
    {
        public DamagedMesh Source; public int Part; public Vector2 Uv; public GearKind Kind; public float Radius; public bool Exit;
        /// <summary>World space at the moment the hit was worked out; <see cref="Out"/> points away from the gear.</summary>
        public Vector3 At, Out;
    }

    /// <summary>
    /// What flies off loose gear when a round goes through: a puff of dust and shreds. The dust is the one the game shows when a bullet hits
    /// concrete, without the chips. The shreds carry the picture of the gear on the spot that was hit, so a green bag gives green shreds.
    /// </summary>
    static class Puffs
    {
        sealed class Cloud { public GameObject Object; public ParticleSystem Front; public ParticleSystem[] Side, Splash, All; public Color[] Own; public float Since = -99; }
        sealed class Shreds { public ParticleSystem System; public Material Material; public (int, int, int) Key; public float Since = -99; }

        static readonly List<Cloud> _clouds = new List<Cloud>(); static readonly List<Shreds> _shreds = new List<Shreds>();
        static GameObject _home, _pattern; static Mesh[] _shapes; static bool _tried;
        const int MostClouds = 14, MostShreds = 16; const float Busy = 0.7f;
        const string Dust = "Bullet Concrete Medium";
        /// <summary>For the test bed.</summary>
        public static int Shown;

        public static void Clear() { _clouds.Clear(); _shreds.Clear(); if (_home) UnityEngine.Object.Destroy(_home); _home = null; _pattern = null; _tried = false; }

        /// <summary>Makes one thing per frame while nothing happens, so the first hit does not have to.</summary>
        public static void Prepare()
        {
            if (!Settings.Gear || !Settings.Visuals) return;
            if (_clouds.Count < MostClouds && (_pattern || !_tried)) Make(); else if (_shreds.Count < MostShreds) { Home(); _shreds.Add(Sew()); }
        }

        static void Home() { if (_home) return; _home = new GameObject("GhpcDestruction puffs"); }

        static Cloud Make()
        {
            if (!_pattern)
            {
                var all = ParticleEffectsManager.Instance; if (!all) return null;
                _tried = true;
                var data = AccessTools.Field(typeof(ParticleEffectsManager), "_impactEffectsScriptable").GetValue(all) as ImpactEffectsDatabaseScriptable;
                var source = data ? data.AllImpactEffects.FirstOrDefault(x => x && x.name == Dust) : null;
                if (!source || !source.EffectPrefab) { Plugin.Log("no dust: the game has no effect called " + Dust); return null; }
                Home(); var closed = new GameObject("pattern"); closed.SetActive(false); closed.transform.SetParent(_home.transform, false);
                _pattern = UnityEngine.Object.Instantiate(source.EffectPrefab, closed.transform);
                // The scripts on it put it back in the stock of the game, or hide it depending on the camera.
                foreach (var s in _pattern.GetComponentsInChildren<MonoBehaviour>(true)) UnityEngine.Object.DestroyImmediate(s);
                foreach (var p in _pattern.GetComponentsInChildren<ParticleSystem>(true)) if (p && p.gameObject != _pattern && !p.name.StartsWith("Dust ")) UnityEngine.Object.DestroyImmediate(p.gameObject);
                foreach (var p in _pattern.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = p.main; main.playOnAwake = false; main.loop = false; main.scalingMode = ParticleSystemScalingMode.Hierarchy; main.stopAction = ParticleSystemStopAction.None;
                    if (p.gameObject == _pattern) { var none = p.emission; none.enabled = false; var r = p.GetComponent<ParticleSystemRenderer>(); if (r) r.enabled = false; } else p.gameObject.SetActive(true);
                }
                _pattern.SetActive(true); return null;
            }
            var o = UnityEngine.Object.Instantiate(_pattern, _home.transform); o.name = "dust";
            var systems = o.GetComponentsInChildren<ParticleSystem>(true).Where(p => p.gameObject != o).ToArray();
            var c = new Cloud { Object = o, All = systems, Front = systems.FirstOrDefault(p => p.name.StartsWith("Dust Front")), Side = systems.Where(p => p.name.StartsWith("Dust Side")).ToArray(), Splash = systems.Where(p => p.name.StartsWith("Dust Splash")).ToArray(), Own = systems.Select(p => p.main.startColor.color).ToArray() };
            _clouds.Add(c); return c;
        }

        public static void Show(in Puff p)
        {
            Shown++; Home(); var gone = p.Out.sqrMagnitude > 1e-6f ? p.Out.normalized : Vector3.up;
            float size = (float)Gear.DustM(p.Kind, p.Radius) * (p.Exit ? 1.15f : 0.8f); if (size > 0.05f) Blow(p.At, gone, size, Tint(p.Kind));
            int n = Gear.Shreds(p.Kind, p.Radius); n = p.Exit ? n : n / 2; if (n > 0) Tear(p, gone, n);
        }

        static Color Tint(GearKind k) => k == GearKind.Net ? new Color(0.60f, 0.58f, 0.49f, 0.6f) : k == GearKind.Can || k == GearKind.Tool ? new Color(0.70f, 0.69f, 0.66f, 0.6f) : new Color(0.74f, 0.69f, 0.60f, 0.9f);

        static void Blow(Vector3 at, Vector3 gone, float size, Color tint)
        {
            Cloud c = null; foreach (var x in _clouds) if (x.Object && (c == null || x.Since < c.Since)) c = x;
            // All of them in use: a burst already gives plenty of dust.
            if (c == null || Time.time - c.Since < Busy) return;
            c.Since = Time.time; c.Object.transform.SetPositionAndRotation(at, Quaternion.LookRotation(gone, Mathf.Abs(gone.y) > 0.95f ? Vector3.forward : Vector3.up) * Quaternion.Euler(0, 0, UnityEngine.Random.Range(0f, 360f)));
            // The cloud of the game is a bit over a metre wide when you can see it best.
            c.Object.transform.localScale = Vector3.one * (size * 0.72f);
            for (int i = 0; i < c.All.Length; i++) { c.All[i].Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear); var main = c.All[i].main; main.startColor = new Color(c.Own[i].r * tint.r, c.Own[i].g * tint.g, c.Own[i].b * tint.b, tint.a); }
            if (c.Front) c.Front.Play(false);
            if (c.Side.Length > 0) c.Side[UnityEngine.Random.Range(0, c.Side.Length)].Play(false);
            if (c.Splash.Length > 0) c.Splash[UnityEngine.Random.Range(0, c.Splash.Length)].Play(false);
        }

        // ---- shreds

        static readonly string[] _pictures = { "_MainTex", "_Albedo", "_BaseMap", "_BaseColorMap" };
        static Texture PictureOf(Material m) { if (!m) return null; foreach (var n in _pictures) if (m.HasTexture(n) && m.GetTexture(n) is Texture t && t) return t; return null; }

        static void Tear(in Puff p, Vector3 gone, int n)
        {
            var r = p.Source?.Renderer; if (!r) return;
            var own = p.Source.MaterialOf(p.Part, r.sharedMaterials); var picture = PictureOf(own);
            float u = p.Uv.x - Mathf.Floor(p.Uv.x), v = p.Uv.y - Mathf.Floor(p.Uv.y);
            var key = (picture ? picture.GetInstanceID() : 0, (int)(u * 12), (int)(v * 12));
            Shreds s = null, old = null;
            foreach (var x in _shreds) { if (!x.System) continue; if (x.Key.Equals(key)) { s = x; break; } if (old == null || x.Since < old.Since) old = x; }
            if (s == null)
            {
                if (old == null || Time.time - old.Since < 3.2f) return;
                s = old;
                s.Key = key; s.Material.mainTexture = picture; s.Material.mainTextureScale = Vector2.one * 0.025f; s.Material.mainTextureOffset = new Vector2(u, v);
                // Bags are drawn dark in the folds, and a rag in the air catches more light.
                s.Material.color = picture ? new Color(1.5f, 1.5f, 1.5f, 1) : new Color(0.24f, 0.23f, 0.17f, 1);
            }
            s.Since = Time.time;
            float wide = Mathf.Clamp(p.Radius / 0.012f, 0.7f, 1.8f);
            for (int i = 0; i < n; i++)
            {
                var e = new ParticleSystem.EmitParams { position = p.At + UnityEngine.Random.insideUnitSphere * 0.04f };
                e.velocity = (gone + UnityEngine.Random.insideUnitSphere * 0.75f + Vector3.up * 0.25f) * UnityEngine.Random.Range(1.5f, p.Exit ? 9f : 5f);
                float big = UnityEngine.Random.value; e.startSize = (0.012f + 0.05f * big * big * big) * wide; e.startLifetime = UnityEngine.Random.Range(1.4f, 3.2f);
                e.rotation3D = new Vector3(UnityEngine.Random.Range(0f, 360f), UnityEngine.Random.Range(0f, 360f), UnityEngine.Random.Range(0f, 360f));
                e.angularVelocity3D = UnityEngine.Random.insideUnitSphere * 700;
                s.System.Emit(e, 1);
            }
        }

        static Shreds Sew()
        {
            var o = new GameObject("shreds"); o.transform.SetParent(_home.transform, false);
            var ps = o.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main; main.loop = false; main.playOnAwake = false; main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 150; main.gravityModifier = 1; main.startRotation3D = true;
            var emission = ps.emission; emission.enabled = false; var shape = ps.shape; shape.enabled = false;
            // Light things: they stop in the air almost at once and then flutter down.
            var slow = ps.limitVelocityOverLifetime; slow.enabled = true; slow.limit = 1.6f; slow.dampen = 0.11f;
            var stir = ps.noise; stir.enabled = true; stir.strength = 0.5f; stir.frequency = 1.3f; stir.quality = ParticleSystemNoiseQuality.Low;
            var end = ps.sizeOverLifetime; end.enabled = true; end.size = new ParticleSystem.MinMaxCurve(1, new AnimationCurve(new Keyframe(0, 1), new Keyframe(0.85f, 1), new Keyframe(1, 0)));
            var r = o.GetComponent<ParticleSystemRenderer>(); r.renderMode = ParticleSystemRenderMode.Mesh; r.alignment = ParticleSystemRenderSpace.World; r.enableGPUInstancing = false;
            r.SetMeshes(_shapes ?? (_shapes = new[] { Shape(1), Shape(2), Shape(3), Shape(4) })); r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var m = new Material(MeshDamage.Soot()) { name = "GhpcDestruction shreds" }; r.sharedMaterial = m;
            return new Shreds { System = ps, Material = m };
        }

        /// <summary>A small bent rag with an uneven edge, seen from both sides.</summary>
        static Mesh Shape(int seed)
        {
            uint s = (uint)seed * 2654435761; float Next() { s = s * 1664525 + 1013904223; return (s >> 8) / 16777216f; }
            const int n = 7; float longer = 0.3f + 0.6f * Next(); var v = new Vector3[(n + 1) * 2]; var uv = new Vector2[v.Length]; var normal = new Vector3[v.Length]; var t = new int[n * 6];
            for (int k = 0; k <= n; k++)
            {
                float a = k * Mathf.PI * 2 / n, r = 0.2f + 0.4f * Next(); var p = k == n ? Vector3.zero : new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r * longer);
                p.y = 0.9f * p.x * p.x + (Next() - 0.5f) * 0.08f; v[k] = v[k + n + 1] = p; uv[k] = uv[k + n + 1] = new Vector2(p.x + 0.5f, p.z + 0.5f);
                normal[k] = new Vector3(-1.8f * p.x, 1, 0).normalized; normal[k + n + 1] = -normal[k];
            }
            for (int k = 0; k < n; k++) { int q = (k + 1) % n; t[k * 6] = n; t[k * 6 + 1] = q; t[k * 6 + 2] = k; t[k * 6 + 3] = n * 2 + 1; t[k * 6 + 4] = k + n + 1; t[k * 6 + 5] = q + n + 1; }
            var m = new Mesh { name = "GhpcDestruction rag", vertices = v, uv = uv, normals = normal, triangles = t, hideFlags = HideFlags.DontSave }; m.RecalculateBounds(); m.RecalculateTangents(); return m;
        }
    }
}
