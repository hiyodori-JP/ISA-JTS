// 自前のボリュメトリック雲: HDRP のカスタムパス(透明物の前)でレイマーチし、画面に重ねる。
// 雲の層は高さの帯にまとめ、帯ごとに光線が通る区間だけを歩く。雲の影の地図で、雲が地面と他の雲に影を落とす。
using System;
using System.Collections.Generic;
using ISA.Core;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace ISA.Air
{
    /// <summary>雲の描画の状態と GPU の資源。FcSky が天気・光・風を入れる</summary>
    public static class FcClouds
    {
        public const float EARTH = 6371000f;
        const float RADIANCE_SCALE = 1f / 1024f;
        const int MAX_BANDS = 4, MAX_LAYERS = 16, SHAPE = 128, DETAIL = 32, CELLS = 2048, WEATHER = 1024;

        public static FcCloudLibrary Library;
        public static FcWeatherSetting Setting;
        public static FcCloudQuality Quality = FcCloudQuality.High;
        /// <summary>光源(太陽か月)へ向かう向き、雲の上に届く照度 [lx](色付き)</summary>
        public static Vector3 LightDir = Vector3.up;
        public static Color LightColor = Color.white * 100000f;
        /// <summary>雲の上側・下側の環境光の輝度 [cd/m2]</summary>
        public static Color AmbientTop = Color.white * 3000f, AmbientBottom = Color.white * 1000f;
        /// <summary>遠くの雲が溶け込む大気のかすみの色(輝度)</summary>
        public static Color Haze = Color.white * 4000f;
        /// <summary>地面に落ちる雲の影の濃さ 0..1</summary>
        public static float GroundShadow = 0.85f;
        /// <summary>カメラの位置の雲の消散係数 [1/m](数フレーム遅れ)</summary>
        public static float DensityAtCamera { get; private set; }

        static ComputeShader cs;
        static Material mat;
        static RenderTexture shape, detail, cells, weather, shadow;
        static GraphicsBuffer layerBuffer, probeIn, probeOut, camIn, camOut;
        static int kShape, kDetail, kCells, kWeather, kShadow, kTrace, kTemporal, kProbe;
        static bool failed;
        static int generatedSeed = int.MinValue;
        static float weatherTime, weatherBuilt = -1e9f, shadowBuilt = -1e9f;
        static int shadowFrame = -1;
        static Vector3 shadowCenter, shadowRight, shadowUp, shadowDir;
        static float shadowExtent = 60000f;
        static bool readbackPending;

        // 雲の層(帯ごとに並べた GPU 用の値)と風で流れた量
        struct Layer { public Vector4 a, b, c, d; }
        static readonly Layer[] layers = new Layer[MAX_LAYERS];
        static readonly Vector4[] bands = new Vector4[MAX_BANDS];
        static int bandCount, layerCount;
        static FcWeatherSetting builtFor;
        static readonly List<(FcCloudLayer layer, FcCloudProfile profile, float bottom, float top)> sorted = new();
        static double[] drift = new double[MAX_LAYERS * 2];
        static float rise;
        static Vector2 downwind = Vector2.right;
        static readonly Dictionary<Camera, View> views = new();

        class View
        {
            public RenderTexture depth, color, cloudDepth;
            public RenderTexture[] history = new RenderTexture[2];
            public int index, w, h, frame;
            public bool valid;
            public Vector3 prevRight, prevUp, prevFwd;
            public double3d prevPos;
            public float prevTime;
        }

        struct double3d { public double x, y, z; }

        public static bool Active => Setting != null && layerCount > 0 && !failed;

        static bool Init()
        {
            if (failed) return false;
            if (cs != null) return true;
            cs = Resources.Load<ComputeShader>("Clouds/FcClouds");
            var sh = Shader.Find("Hidden/ISA/FcCloudComposite");
            if (cs == null || sh == null || !SystemInfo.supportsComputeShaders)
            {
                Debug.LogError("[CLOUDS] FcClouds.compute または FcCloudComposite が見つからない");
                failed = true;
                return false;
            }
            mat = CoreUtils.CreateEngineMaterial(sh);
            kShape = cs.FindKernel("GenShape"); kDetail = cs.FindKernel("GenDetail"); kCells = cs.FindKernel("GenCells");
            kWeather = cs.FindKernel("GenWeather"); kShadow = cs.FindKernel("Shadow"); kTrace = cs.FindKernel("Trace");
            kTemporal = cs.FindKernel("Temporal"); kProbe = cs.FindKernel("Probe");
            shape = Tex3D("FcCloudShape", SHAPE, GraphicsFormat.R8G8B8A8_UNorm);
            detail = Tex3D("FcCloudDetail", DETAIL, GraphicsFormat.R8G8B8A8_UNorm);
            cells = Tex2D("FcCloudCells", CELLS, CELLS, GraphicsFormat.R16G16B16A16_UNorm, true);
            weather = Tex2D("FcCloudWeather", WEATHER, WEATHER, GraphicsFormat.R8G8B8A8_UNorm, false);
            layerBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MAX_LAYERS, 64);
            camIn = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, 16);
            camOut = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, 4);
            var cmd = new CommandBuffer { name = "FcClouds noise" };
            cmd.SetComputeTextureParam(cs, kShape, "_FcOut3D", shape);
            cmd.DispatchCompute(cs, kShape, SHAPE / 4, SHAPE / 4, SHAPE / 4);
            cmd.SetComputeTextureParam(cs, kDetail, "_FcOut3D", detail);
            cmd.DispatchCompute(cs, kDetail, DETAIL / 4, DETAIL / 4, DETAIL / 4);
            Graphics.ExecuteCommandBuffer(cmd);
            cmd.Release();
            return true;
        }

        static RenderTexture Tex3D(string name, int n, GraphicsFormat f)
        {
            var t = new RenderTexture(n, n, 0, f) { name = name, dimension = TextureDimension.Tex3D, volumeDepth = n, enableRandomWrite = true,
                wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            t.Create();
            return t;
        }

        static RenderTexture Tex2D(string name, int w, int h, GraphicsFormat f, bool mips, bool repeat = true)
        {
            var t = new RenderTexture(w, h, 0, f) { name = name, enableRandomWrite = true, useMipMap = mips, autoGenerateMips = false,
                wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            t.Create();
            return t;
        }

        /// <summary>天気の層を高さの帯にまとめ直す(天気が変わったとき)</summary>
        static void BuildLayers()
        {
            builtFor = Setting;
            layerCount = bandCount = 0;
            sorted.Clear();
            if (Setting == null || Library == null) return;
            foreach (var l in Setting.layers)
            {
                var p = Library.Profile(l.kind);
                if (p == null || l.coverage <= 0f) continue;
                Library.Heights(l, out float b, out float t);
                sorted.Add((l, p, b, t));
                if (sorted.Count == MAX_LAYERS) break;
            }
            sorted.Sort((x, y) => x.bottom.CompareTo(y.bottom));
            // 重なる層は同じ帯に
            var groups = new List<(float b, float t, int first, int count)>();
            for (int i = 0; i < sorted.Count; i++)
            {
                var s = sorted[i];
                if (groups.Count > 0 && s.bottom <= groups[^1].t + 100f)
                {
                    var g = groups[^1];
                    groups[^1] = (g.b, Mathf.Max(g.t, s.top), g.first, g.count + 1);
                }
                else groups.Add((s.bottom, s.top, i, 1));
            }
            while (groups.Count > MAX_BANDS)
            {
                int best = 0; float gap = float.MaxValue;
                for (int i = 0; i + 1 < groups.Count; i++)
                    if (groups[i + 1].b - groups[i].t < gap) { gap = groups[i + 1].b - groups[i].t; best = i; }
                var a = groups[best]; var c = groups[best + 1];
                groups[best] = (a.b, Mathf.Max(a.t, c.t), a.first, a.count + c.count);
                groups.RemoveAt(best + 1);
            }
            bandCount = groups.Count;
            for (int i = 0; i < bandCount; i++) bands[i] = new Vector4(groups[i].b, groups[i].t, groups[i].first, groups[i].count);
            layerCount = sorted.Count;
            Array.Clear(drift, 0, drift.Length);
            // 種ごとに地図の場所をずらす
            var rnd = new System.Random(Setting.seed);
            for (int i = 0; i < layerCount; i++) { drift[i * 2] = rnd.NextDouble() * 50000.0; drift[i * 2 + 1] = rnd.NextDouble() * 50000.0; }
            weatherTime = (float)(rnd.NextDouble() * 100.0);
            weatherBuilt = -1e9f;
            shadowBuilt = -1e9f;
            foreach (var v in views.Values) v.valid = false;
        }

        static int Channel(FcCloudKind k) => k switch
        {
            FcCloudKind.Cumulus or FcCloudKind.Cumulonimbus => 0,
            FcCloudKind.Stratus or FcCloudKind.Stratocumulus => 1,
            FcCloudKind.Altocumulus or FcCloudKind.Altostratus => 2,
            _ => 3,
        };

        /// <summary>風で雲を流し、天気を少しずつ変える(毎フレーム)</summary>
        public static void Advance(float dt)
        {
            if (Setting != builtFor) BuildLayers();
            if (Setting == null) return;
            float toward = (Setting.windFrom + 180f) * Mathf.Deg2Rad;
            downwind = new Vector2(Mathf.Sin(toward), Mathf.Cos(toward));
            for (int i = 0; i < layerCount; i++)
            {
                var s = sorted[i];
                // 上空ほど風が強い(巻雲の高さで地上の 2.5 倍ほど)
                float speed = Setting.windSpeed / 3.6f * (1f + (s.bottom + s.top) * 0.5f / 6000f);
                drift[i * 2] -= downwind.x * speed * dt;
                drift[i * 2 + 1] -= downwind.y * speed * dt;
            }
            rise += dt;
            weatherTime += dt / 3600f * Mathf.Max(0f, Setting.evolution);
        }

        static void FillLayers()
        {
            for (int i = 0; i < layerCount; i++)
            {
                var (l, p, b, t) = sorted[i];
                float scale = Mathf.Max(0.1f, l.scale);
                float dev = l.kind == FcCloudKind.Cumulus ? l.development : 1f;
                float sigma = p.extinction * l.density * (1f + p.rain * 0.5f);
                float evolve = -(float)(rise * (p.shape == FcCloudShape.Cumulus || p.shape == FcCloudShape.Storm ? 2.0 : 0.5));
                layers[i] = new Layer
                {
                    a = new Vector4(b, t, l.coverage, sigma),
                    b = new Vector4((int)p.shape, p.shapeSize * scale, p.detailSize * scale, p.erosion),
                    c = new Vector4(p.cellPeriod * scale, dev, Channel(l.kind), Mathf.Max(1f, p.stretch)),
                    d = new Vector4((float)drift[i * 2], (float)drift[i * 2 + 1], evolve, p.rain),
                };
            }
            layerBuffer.SetData(layers, 0, 0, layerCount);
        }

        static void Quality_(out float scale, out int steps, out int lightSteps, out float detailDist, out int shadowRes, out float temporal)
        {
            switch (Quality)
            {
                case FcCloudQuality.Low: scale = 0.25f; steps = 64; lightSteps = 4; detailDist = 15000f; shadowRes = 512; temporal = 0.8f; break;
                case FcCloudQuality.Medium: scale = 0.5f; steps = 96; lightSteps = 5; detailDist = 25000f; shadowRes = 512; temporal = 0.85f; break;
                case FcCloudQuality.High: scale = 0.5f; steps = 128; lightSteps = 6; detailDist = 40000f; shadowRes = 1024; temporal = 0.9f; break;
                default: scale = 1f; steps = 192; lightSteps = 8; detailDist = 60000f; shadowRes = 1024; temporal = 0.9f; break;
            }
        }

        // ---- 値を compute と合成シェーダーの両方に ----
        static void V(CommandBuffer cmd, string name, Vector4 v) { cmd.SetComputeVectorParam(cs, name, v); cmd.SetGlobalVector(name, v); }

        /// <summary>雲の濃さと光に要る値(カメラの絶対位置 cam)</summary>
        static void Common(CommandBuffer cmd, Vector3 camAbs, int lightSteps)
        {
            FillLayers();
            V(cmd, "_FcCamAbs", new Vector4(camAbs.x, camAbs.y, camAbs.z, EARTH));
            Vector3 ld = LightDir.normalized;
            V(cmd, "_FcSunDir", ld);
            V(cmd, "_FcSunColor", (Vector4)LightColor * 1f);
            V(cmd, "_FcAmbTop", (Vector4)AmbientTop);
            V(cmd, "_FcAmbBottom", (Vector4)AmbientBottom);
            V(cmd, "_FcHaze", (Vector4)Haze);
            V(cmd, "_FcWind", new Vector4(downwind.x, downwind.y, 0f, 0f));
            float ws = Library.weatherSize * 1000f;
            var rnd = new System.Random(Setting.seed * 7 + 3);
            V(cmd, "_FcWeatherParams", new Vector4((float)rnd.NextDouble() * ws, (float)rnd.NextDouble() * ws, 1f / ws, weatherTime));
            V(cmd, "_FcLight", new Vector4(lightSteps, 60f, 0f, 0f));
            V(cmd, "_FcBandInfo", new Vector4(bandCount, 0f, 0f, 0f));
            cmd.SetComputeVectorArrayParam(cs, "_FcBands", bands);
            V(cmd, "_FcShadowCenter", new Vector4(shadowCenter.x, 0f, shadowCenter.z, shadowExtent));
            V(cmd, "_FcShadowRight", shadowRight);
            V(cmd, "_FcShadowUp", shadowUp);
            V(cmd, "_FcShadowDir", shadowDir);
            V(cmd, "_FcGen", new Vector4(Setting.seed, 0f, 0f, 0f));
        }

        static void Bind(CommandBuffer cmd, int k)
        {
            cmd.SetComputeTextureParam(cs, k, "_FcShape", shape);
            cmd.SetComputeTextureParam(cs, k, "_FcDetail", detail);
            cmd.SetComputeTextureParam(cs, k, "_FcCells", cells);
            cmd.SetComputeTextureParam(cs, k, "_FcWeather", weather);
            cmd.SetComputeTextureParam(cs, k, "_FcShadow", shadow != null ? (Texture)shadow : Texture2D.whiteTexture);
            cmd.SetComputeBufferParam(cs, k, "_FcLayers", layerBuffer);
        }

        /// <summary>塊の地図(種が変わったとき)、気象の地図(数秒ごと)、雲の影の地図(0.5 秒ごと)</summary>
        static void Maps(CommandBuffer cmd, Vector3 camAbs, int shadowRes, bool force)
        {
            if (generatedSeed != Setting.seed)
            {
                generatedSeed = Setting.seed;
                cmd.SetComputeTextureParam(cs, kCells, "_FcOut2D", cells, 0);
                cmd.DispatchCompute(cs, kCells, CELLS / 8, CELLS / 8, 1);
                cmd.GenerateMips(cells);
            }
            float now = Time.realtimeSinceStartup;
            if (force || now - weatherBuilt > 5f)
            {
                weatherBuilt = now;
                cmd.SetComputeTextureParam(cs, kWeather, "_FcOut2D", weather);
                cmd.DispatchCompute(cs, kWeather, WEATHER / 8, WEATHER / 8, 1);
            }
            if (shadow == null || shadow.width != shadowRes)
            {
                if (shadow != null) shadow.Release();
                shadow = Tex2D("FcCloudShadow", shadowRes, shadowRes, GraphicsFormat.R16G16B16A16_SFloat, false, false);
                shadowBuilt = -1e9f;
            }
            Vector3 c = new Vector3(camAbs.x, 0f, camAbs.z);
            if (force || now - shadowBuilt > 0.5f || (c - shadowCenter).magnitude > shadowExtent * 0.15f)
            {
                shadowBuilt = now;
                shadowFrame = Time.frameCount;
                Vector3 sd = LightDir.normalized;
                sd.y = Mathf.Max(sd.y, 0.12f);
                sd.Normalize();
                Vector3 r = Vector3.Cross(sd, Vector3.forward);
                if (r.sqrMagnitude < 1e-4f) r = Vector3.Cross(sd, Vector3.right);
                r.Normalize();
                shadowDir = sd; shadowRight = r; shadowUp = Vector3.Cross(r, sd).normalized;
                float texel = shadowExtent / shadowRes;
                shadowCenter = new Vector3(Mathf.Round(c.x / texel) * texel, 0f, Mathf.Round(c.z / texel) * texel);
                V(cmd, "_FcShadowCenter", new Vector4(shadowCenter.x, 0f, shadowCenter.z, shadowExtent));
                V(cmd, "_FcShadowRight", shadowRight);
                V(cmd, "_FcShadowUp", shadowUp);
                V(cmd, "_FcShadowDir", shadowDir);
                V(cmd, "_FcShadowSize", new Vector4(shadowRes, 0f, 0f, 0f));
                Bind(cmd, kShadow);
                cmd.SetComputeTextureParam(cs, kShadow, "_FcShadow", Texture2D.whiteTexture);
                cmd.SetComputeTextureParam(cs, kShadow, "_FcOutShadow", shadow);
                cmd.DispatchCompute(cs, kShadow, shadowRes / 8, shadowRes / 8, 1);
            }
        }

        static RenderTexture Screen(string name, int w, int h, GraphicsFormat f)
        {
            var t = new RenderTexture(w, h, 0, f) { name = name, enableRandomWrite = true, filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            t.Create();
            return t;
        }

        static View ViewFor(Camera cam, int w, int h)
        {
            if (!views.TryGetValue(cam, out var v)) views[cam] = v = new View();
            if (v.w != w || v.h != h || v.color == null)
            {
                Free(v);
                v.w = w; v.h = h;
                v.depth = new RenderTexture(w, h, 0, GraphicsFormat.R32_SFloat) { name = "FcCloudSceneDepth", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
                v.depth.Create();
                v.color = Screen("FcCloudTrace", w, h, GraphicsFormat.R16G16B16A16_SFloat);
                v.cloudDepth = Screen("FcCloudDepth", w, h, GraphicsFormat.R32_SFloat);
                v.history[0] = Screen("FcCloudHistory0", w, h, GraphicsFormat.R16G16B16A16_SFloat);
                v.history[1] = Screen("FcCloudHistory1", w, h, GraphicsFormat.R16G16B16A16_SFloat);
                v.valid = false;
            }
            return v;
        }

        static void Free(View v)
        {
            foreach (var t in new[] { v.depth, v.color, v.cloudDepth, v.history[0], v.history[1] }) if (t != null) { t.Release(); Object.DestroyImmediate(t); }
            v.depth = v.color = v.cloudDepth = v.history[0] = v.history[1] = null;
        }

        static Vector3 CamAbs(Vector3 p)
        {
            var o = WorldSpace.Origin;
            return new Vector3((float)(p.x + o.x), (float)(p.y + o.y), (float)(p.z + o.z));
        }

        /// <summary>カスタムパスから: 雲を描いて画面に重ねる</summary>
        public static void Render(CustomPassContext ctx)
        {
            if (Setting != builtFor) BuildLayers();
            if (Setting == null || layerCount == 0 || Library == null || !Init()) return;
            var hd = ctx.hdCamera;
            var cam = hd.camera;
            var cmd = ctx.cmd;
            Quality_(out float scale, out int steps, out int lightSteps, out float detailDist, out int shadowRes, out float temporal);
            int fw = hd.actualWidth, fh = hd.actualHeight;
            int w = Mathf.Max(8, Mathf.CeilToInt(fw * scale)), h = Mathf.Max(8, Mathf.CeilToInt(fh * scale));
            var v = ViewFor(cam, w, h);

            var tr = cam.transform;
            float tanY = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad), tanX = tanY * fw / fh;
            Vector3 right = tr.right, up = tr.up, fwd = tr.forward;
            var o = WorldSpace.Origin;
            var pos = new double3d { x = tr.position.x + o.x, y = tr.position.y + o.y, z = tr.position.z + o.z };
            Vector3 camAbs = new Vector3((float)pos.x, (float)pos.y, (float)pos.z);

            Common(cmd, camAbs, lightSteps);
            Maps(cmd, camAbs, shadowRes, false);
            V(cmd, "_FcCamRight", right * tanX);
            V(cmd, "_FcCamUp", up * tanY);
            V(cmd, "_FcCamFwd", fwd);
            V(cmd, "_FcTraceSize", new Vector4(w, h, 1f / w, 1f / h));
            V(cmd, "_FcFullSize", new Vector4(fw, fh, 1f / fw, 1f / fh));
            V(cmd, "_FcFrame", new Vector4(v.frame++, 0f, 0f, 0f));
            float n = cam.nearClipPlane, f = cam.farClipPlane, zx = -1f + f / n;
            V(cmd, "_FcZParams", new Vector4(zx, 1f, zx / f, 1f / f));
            V(cmd, "_FcSteps", new Vector4(steps, 40f, 1500f, detailDist));
            float vis = Mathf.Max(1000f, Setting.visibility);
            V(cmd, "_FcMaxDist", new Vector4(Library.maxDistance, 3.912f / vis * 0.25f, RADIANCE_SCALE, 1f / RADIANCE_SCALE));
            float sunUp = Mathf.Clamp01(LightDir.y * 8f);
            V(cmd, "_FcGround", new Vector4(GroundShadow * sunUp, 0f, 0f, 0f));

            // 深度を雲の解像度へ
            ctx.propertyBlock.SetTexture("_FcSceneDepth", ctx.cameraDepthBuffer);
            CoreUtils.SetRenderTarget(cmd, v.depth, ClearFlag.None);
            CoreUtils.DrawFullScreen(cmd, mat, ctx.propertyBlock, 0);

            // レイマーチ
            Bind(cmd, kTrace);
            cmd.SetComputeTextureParam(cs, kTrace, "_FcDepth", v.depth);
            cmd.SetComputeTextureParam(cs, kTrace, "_FcOutColor", v.color);
            cmd.SetComputeTextureParam(cs, kTrace, "_FcOutDepth", v.cloudDepth);
            cmd.DispatchCompute(cs, kTrace, (w + 7) / 8, (h + 7) / 8, 1);

            // 前のフレームを重ねる(速いほど弱く、大きく動いたら捨てる)
            float now = Time.unscaledTime;
            var delta = new Vector3((float)(pos.x - v.prevPos.x), (float)(pos.y - v.prevPos.y), (float)(pos.z - v.prevPos.z));
            float dt = Mathf.Max(1e-3f, now - v.prevTime);
            bool valid = v.valid && delta.magnitude < 2000f;
            float speed = delta.magnitude / dt;
            float blend = temporal * Mathf.Lerp(1f, 0.7f, Mathf.InverseLerp(150f, 600f, speed));
            int prev = v.index, next = 1 - v.index;
            V(cmd, "_FcPrevRight", v.prevRight);
            V(cmd, "_FcPrevUp", v.prevUp);
            V(cmd, "_FcPrevFwd", v.prevFwd);
            V(cmd, "_FcCamDelta", delta);
            V(cmd, "_FcTemporal", new Vector4(blend, valid ? 1f : 0f, 0f, 0f));
            cmd.SetComputeTextureParam(cs, kTemporal, "_FcCurColor", v.color);
            cmd.SetComputeTextureParam(cs, kTemporal, "_FcCurDepth", v.cloudDepth);
            cmd.SetComputeTextureParam(cs, kTemporal, "_FcHistColor", v.history[prev]);
            cmd.SetComputeTextureParam(cs, kTemporal, "_FcOutColor", v.history[next]);
            cmd.DispatchCompute(cs, kTemporal, (w + 7) / 8, (h + 7) / 8, 1);
            v.index = next;
            v.valid = true;
            v.prevRight = right / tanX; v.prevUp = up / tanY; v.prevFwd = fwd;
            v.prevPos = pos; v.prevTime = now;

            // 画面に重ねる
            cmd.SetGlobalTexture("_FcCloudTex", v.history[next]);
            cmd.SetGlobalTexture("_FcCloudDepthTex", v.cloudDepth);
            cmd.SetGlobalTexture("_FcShadowTex", shadow);
            CoreUtils.SetRenderTarget(cmd, ctx.cameraColorBuffer, ClearFlag.None);
            CoreUtils.DrawFullScreen(cmd, mat, ctx.propertyBlock, 1);

            // カメラの位置の雲の濃さ(雲の中か)
            if (cam.cameraType == CameraType.Game && !readbackPending)
            {
                readbackPending = true;
                cmd.SetBufferData(camIn, new[] { new Vector4(camAbs.x, camAbs.y, camAbs.z, 0f) });
                Bind(cmd, kProbe);
                cmd.SetComputeBufferParam(cs, kProbe, "_FcProbeIn", camIn);
                cmd.SetComputeBufferParam(cs, kProbe, "_FcProbeOut", camOut);
                cmd.SetComputeVectorParam(cs, "_FcProbeCount", new Vector4(1f, 0f, 0f, 0f));
                cmd.DispatchCompute(cs, kProbe, 1, 1, 1);
                cmd.RequestAsyncReadback(camOut, r =>
                {
                    readbackPending = false;
                    if (!r.hasError) DensityAtCamera = r.GetData<float>()[0];
                });
            }
        }

        /// <summary>シーンの位置の雲の消散係数 [1/m](その場で GPU に問い合わせる。遅いので試験用)</summary>
        public static float[] DensityAt(Vector3[] positions)
        {
            var result = new float[positions.Length];
            if (Setting != builtFor) BuildLayers();
            if (Setting == null || layerCount == 0 || Library == null || positions.Length == 0 || !Init()) return result;
            if (probeIn == null || probeIn.count < positions.Length)
            {
                probeIn?.Release(); probeOut?.Release();
                int n = Mathf.NextPowerOfTwo(Mathf.Max(64, positions.Length));
                probeIn = new GraphicsBuffer(GraphicsBuffer.Target.Structured, n, 16);
                probeOut = new GraphicsBuffer(GraphicsBuffer.Target.Structured, n, 4);
            }
            var pts = new Vector4[positions.Length];
            for (int i = 0; i < positions.Length; i++) { var a = CamAbs(positions[i]); pts[i] = new Vector4(a.x, a.y, a.z, 0f); }
            probeIn.SetData(pts);
            var cmd = new CommandBuffer { name = "FcClouds probe" };
            Vector3 cam = Camera.main != null ? CamAbs(Camera.main.transform.position) : (Vector3)pts[0];
            Quality_(out _, out _, out int lightSteps, out _, out int shadowRes, out _);
            Common(cmd, cam, lightSteps);
            Maps(cmd, cam, shadowRes, false);
            Bind(cmd, kProbe);
            cmd.SetComputeBufferParam(cs, kProbe, "_FcProbeIn", probeIn);
            cmd.SetComputeBufferParam(cs, kProbe, "_FcProbeOut", probeOut);
            cmd.SetComputeVectorParam(cs, "_FcProbeCount", new Vector4(positions.Length, 0f, 0f, 0f));
            cmd.DispatchCompute(cs, kProbe, (positions.Length + 63) / 64, 1, 1);
            Graphics.ExecuteCommandBuffer(cmd);
            cmd.Release();
            probeOut.GetData(result, 0, 0, positions.Length);
            return result;
        }

        /// <summary>今の天気の雲の帯(下端、上端)</summary>
        public static int Bands(Vector2[] into)
        {
            if (Setting != builtFor) BuildLayers();
            for (int i = 0; i < bandCount && i < into.Length; i++) into[i] = new Vector2(bands[i].x, bands[i].y);
            return bandCount;
        }

        /// <summary>カメラを動かした直後に、前のフレームを捨てる</summary>
        public static void ResetHistory()
        {
            foreach (var v in views.Values) v.valid = false;
            shadowBuilt = -1e9f;
        }

        public static void Release()
        {
            foreach (var v in views.Values) Free(v);
            views.Clear();
            foreach (var t in new[] { shape, detail, cells, weather, shadow }) if (t != null) { t.Release(); Object.DestroyImmediate(t); }
            shape = detail = cells = weather = shadow = null;
            layerBuffer?.Release(); probeIn?.Release(); probeOut?.Release(); camIn?.Release(); camOut?.Release();
            layerBuffer = probeIn = probeOut = camIn = camOut = null;
            if (mat != null) CoreUtils.Destroy(mat);
            mat = null; cs = null;
            generatedSeed = int.MinValue;
            builtFor = null;
            readbackPending = false;
        }
    }

    /// <summary>HDRP のカスタムパス(透明物の前): 自前の雲</summary>
    [Serializable]
    public class FcCloudPass : CustomPass
    {
        protected override bool executeInSceneView => true;

        protected override void Execute(CustomPassContext ctx)
        {
            var t = ctx.hdCamera.camera.cameraType;
            if (t != CameraType.Game && t != CameraType.SceneView) return;
            FcClouds.Render(ctx);
        }

        protected override void Cleanup() => FcClouds.Release();
    }
}
