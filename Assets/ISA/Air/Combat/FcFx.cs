// Visual effects for the ported ISA Flight Core (stands in for the Enfusion .ptc particle files).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace ISA.Air
{
    public enum FxKind { Blast, Flame, Smoke, Contrail, Vortex, Cone, Tyre, Spray, StartPuff, Chaff, Flare, Fire, HurtSmoke, Nozzle }

    /// <summary>
    /// パーティクルの工場と使い回し。原作の .ptc に当たる。マテリアルとテクスチャは 1 度だけ作る。
    /// 置きっぱなしの効果(爆発・タイヤの煙)は種類ごとの 1 つの ParticleSystem に Emit するだけで、GameObject を増やさない。
    /// </summary>
    public static class FcFx
    {
        static Texture2D soft;
        static readonly Dictionary<int, Material> materials = new Dictionary<int, Material>();
        static readonly Dictionary<FxKind, ParticleSystem> loose = new Dictionary<FxKind, ParticleSystem>();
        static Transform root;
        static readonly List<ParticleSystem> worldSpace = new List<ParticleSystem>();
        static ParticleSystem.Particle[] buffer = new ParticleSystem.Particle[1024];

        static FcFx() => ISA.Core.WorldSpace.OriginShifted += Shift;

        /// <summary>浮動原点が動いたら、ワールド空間に残った粒も一緒に動かす(まれにしか起きない)</summary>
        static void Shift(Vector3 d)
        {
            for (int i = worldSpace.Count - 1; i >= 0; i--)
            {
                ParticleSystem ps = worldSpace[i];
                if (ps == null) { worldSpace.RemoveAt(i); continue; }
                int n = ps.particleCount;
                if (n == 0) continue;
                if (buffer.Length < n) buffer = new ParticleSystem.Particle[Mathf.NextPowerOfTwo(n)];
                n = ps.GetParticles(buffer, n);
                for (int k = 0; k < n; k++) buffer[k].position += d;
                ps.SetParticles(buffer, n);
            }
        }

        static Transform Root
        {
            get
            {
                if (root == null)
                {
                    root = new GameObject("FcFx").transform;
                }
                return root;
            }
        }

        static Texture2D Soft()
        {
            if (soft != null) return soft;
            const int n = 64;
            soft = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "FcSoft" };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * a * 255));
                }
            soft.SetPixels32(px);
            soft.Apply(false, true);
            return soft;
        }

        /// <summary>additive: 光る(炎・曳光弾)、そうでなければ煙(アルファ合成)</summary>
        public static Material Material(bool additive, float emission = 0f)
        {
            int key = (additive ? 1 : 0) * 1000003 + Mathf.RoundToInt(emission * 10f);
            if (materials.TryGetValue(key, out Material m) && m != null) return m;
            Shader sh = Shader.Find("HDRP/Unlit");
            m = new Material(sh) { name = additive ? "FcGlow" : "FcSmoke" };
            m.SetTexture("_UnlitColorMap", Soft());
            m.SetColor("_UnlitColor", Color.white);
            m.SetFloat("_SurfaceType", 1f);
            m.SetFloat("_BlendMode", additive ? 1f : 0f);
            m.SetFloat("_AlphaCutoffEnable", 0f);
            m.SetFloat("_DoubleSidedEnable", 1f);
            if (emission > 0f)
            {
                m.SetColor("_EmissiveColor", Color.white * emission);
                m.SetFloat("_EmissiveExposureWeight", 0.6f);
            }
            HDMaterial.ValidateMaterial(m);
            materials[key] = m;
            return m;
        }

        /// <summary>Settings of one kind of effect</summary>
        static void Setup(ParticleSystem ps, FxKind kind)
        {
            worldSpace.Add(ps);
            var main = ps.main;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 600;
            var emission = ps.emission;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.2f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            bool glow = kind == FxKind.Flame || kind == FxKind.Flare || kind == FxKind.Fire || kind == FxKind.Nozzle;
            r.sharedMaterial = Material(glow, glow ? 4000f : 0f);
            r.renderMode = ParticleSystemRenderMode.Billboard;
            Gradient g = new Gradient();
            switch (kind)
            {
                case FxKind.Blast:
                    main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 4f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 18f);
                    main.startSize = new ParticleSystem.MinMaxCurve(6f, 14f);
                    main.startColor = new Color(0.25f, 0.23f, 0.21f, 0.9f);
                    main.gravityModifier = -0.05f;
                    shape.radius = 3f;
                    g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.6f, 0.2f), 0f), new GradientColorKey(new Color(0.3f, 0.28f, 0.26f), 0.15f), new GradientColorKey(new Color(0.4f, 0.4f, 0.4f), 1f) },
                              new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.7f, 0.3f), new GradientAlphaKey(0f, 1f) });
                    size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0, 0.6f, 1, 2.2f));
                    break;
                case FxKind.Flame: case FxKind.Nozzle:
                    main.startLifetime = 0.08f;
                    main.startSpeed = 0f;
                    main.startSize = new ParticleSystem.MinMaxCurve(0.8f, 1.2f);
                    main.startColor = new Color(1f, 0.55f, 0.25f, 1f);
                    emission.rateOverTime = 120f;
                    g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.9f, 0.7f), 0f), new GradientColorKey(new Color(1f, 0.4f, 0.1f), 1f) },
                              new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
                    size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 1f, 1, 0.3f));
                    break;
                case FxKind.Fire:
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.7f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(1f, 4f);
                    main.startSize = new ParticleSystem.MinMaxCurve(1.5f, 3f);
                    main.startColor = new Color(1f, 0.5f, 0.15f, 1f);
                    emission.rateOverTime = 50f;
                    g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.8f, 0.4f), 0f), new GradientColorKey(new Color(0.8f, 0.2f, 0.05f), 1f) },
                              new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
                    size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 1f, 1, 0.4f));
                    break;
                case FxKind.Smoke: case FxKind.HurtSmoke:
                    main.startLifetime = kind == FxKind.HurtSmoke ? new ParticleSystem.MinMaxCurve(4f, 7f) : new ParticleSystem.MinMaxCurve(1f, 2f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 2f);
                    main.startSize = new ParticleSystem.MinMaxCurve(1.5f, 3f);
                    main.startColor = kind == FxKind.HurtSmoke ? new Color(0.12f, 0.12f, 0.12f, 0.8f) : new Color(0.45f, 0.43f, 0.4f, 0.25f);
                    emission.rateOverTime = 40f;
                    g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                              new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
                    size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.6f, 1, 3f));
                    break;
                case FxKind.Contrail:
                    main.startLifetime = 14f;
                    main.startSpeed = 0f;
                    main.startSize = new ParticleSystem.MinMaxCurve(2f, 3f);
                    main.startColor = new Color(1f, 1f, 1f, 0.35f);
                    main.maxParticles = 3000;
                    emission.rateOverDistance = 0.4f;
                    g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                              new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
                    size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.5f, 1, 4f));
                    break;
                case FxKind.Vortex:
                    main.startLifetime = 0.6f;
                    main.startSpeed = 0f;
                    main.startSize = 0.6f;
                    main.startColor = new Color(1f, 1f, 1f, 0.5f);
                    emission.rateOverDistance = 1.2f;
                    g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                              new[] { new GradientAlphaKey(0.8f, 0f), new GradientAlphaKey(0f, 1f) });
                    size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.4f, 1, 1.5f));
                    break;
                case FxKind.Cone:
                    main.startLifetime = 0.12f;
                    main.startSpeed = 0f;
                    main.startSize = 9f;
                    main.startColor = new Color(1f, 1f, 1f, 0.3f);
                    emission.rateOverTime = 60f;
                    shape.radius = 2f;
                    g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                              new[] { new GradientAlphaKey(0.6f, 0f), new GradientAlphaKey(0f, 1f) });
                    break;
                case FxKind.Tyre: case FxKind.Spray: case FxKind.StartPuff: case FxKind.Chaff:
                    main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 3f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 3f);
                    main.startSize = new ParticleSystem.MinMaxCurve(1f, 2.5f);
                    main.startColor = kind == FxKind.Chaff ? new Color(0.8f, 0.8f, 0.85f, 0.5f) : new Color(0.85f, 0.85f, 0.85f, 0.6f);
                    g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                              new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
                    size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.6f, 1, 2.5f));
                    break;
                case FxKind.Flare:
                    main.startLifetime = 0.05f;
                    main.startSpeed = 0f;
                    main.startSize = 2.5f;
                    main.startColor = new Color(1f, 0.95f, 0.8f, 1f);
                    emission.rateOverTime = 60f;
                    g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                              new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.5f, 1f) });
                    break;
            }
            col.color = g;
        }

        /// <summary>A lasting effect hung on a transform (engine flame, smoke, contrail). Emission is set by the caller</summary>
        public static ParticleSystem Attach(Transform parent, FxKind kind, Vector3 local)
        {
            var go = new GameObject("Fx_" + kind);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            Setup(ps, kind);
            return ps;
        }

        /// <summary>A burst left in the world where it was made. One shared system per kind: no GameObject per burst</summary>
        public static void Burst(FxKind kind, Vector3 at, int count, float scale = 1f)
        {
            if (!loose.TryGetValue(kind, out ParticleSystem ps) || ps == null)
            {
                var go = new GameObject("FxLoose_" + kind);
                go.transform.SetParent(Root, false);
                ps = go.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                Setup(ps, kind);
                var em = ps.emission;
                em.enabled = false;
                var main = ps.main;
                main.maxParticles = 4000;
                ps.Play();
                loose[kind] = ps;
            }
            var p = new ParticleSystem.EmitParams { position = at, applyShapeToPosition = true };
            if (scale != 1f) p.startSize = ps.main.startSize.constantMax * scale;
            ps.Emit(p, count);
        }

        /// <summary>The flash of a burst: fire, then a smoke cloud, and a short light</summary>
        public static void Flash(Vector3 at, float size = 1f)
        {
            Burst(FxKind.Fire, at, Mathf.RoundToInt(25 * size), 2.5f * size);
            Burst(FxKind.Blast, at, Mathf.RoundToInt(40 * size), size);
            FcLights.Flash(at, 60f * size, 0.4f);
        }

        /// <summary>Strength 0..1 on an attached effect: emission rate times strength, stopped below 0.03</summary>
        public static void Show(ParticleSystem ps, float strength, float baseRate, float size = 1f)
        {
            if (ps == null) return;
            var em = ps.emission;
            if (strength < 0.03f)
            {
                if (ps.isEmitting) ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                return;
            }
            if (em.rateOverDistanceMultiplier > 0f) em.rateOverDistanceMultiplier = baseRate * strength;
            else em.rateOverTimeMultiplier = baseRate * strength;
            var main = ps.main;
            main.startSizeMultiplier = size;
            if (!ps.isEmitting) ps.Play();
        }
    }

    /// <summary>Short lights of bursts, from a small pool</summary>
    public static class FcLights
    {
        static readonly List<Light> pool = new List<Light>();
        static readonly List<float> ends = new List<float>();
        static FcLightRunner runner;

        public static void Flash(Vector3 at, float range, float time)
        {
            if (runner == null) runner = new GameObject("FcLights").AddComponent<FcLightRunner>();
            int i = ends.FindIndex(e => e < Time.time);
            if (i < 0)
            {
                if (pool.Count >= 8) return;
                var go = new GameObject("BurstLight");
                go.transform.SetParent(runner.transform, false);
                var l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = new Color(1f, 0.7f, 0.4f);
                l.shadows = LightShadows.None;
                pool.Add(l);
                ends.Add(0f);
                i = pool.Count - 1;
            }
            pool[i].transform.position = at;
            pool[i].range = range;
            pool[i].intensity = 2000000f;
            pool[i].enabled = true;
            ends[i] = Time.time + time;
        }

        internal static void Tick()
        {
            for (int i = 0; i < pool.Count; i++)
                if (pool[i].enabled && Time.time > ends[i]) pool[i].enabled = false;
        }
    }

    class FcLightRunner : MonoBehaviour
    {
        void Awake() => ISA.Core.FloatingOrigin.RegisterRoot(transform);
        void Update() => FcLights.Tick();
    }
}
