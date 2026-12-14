using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace ISA.Weather
{
    /// <summary>積乱雲セル（GPU の WeatherCell と同じ並び、32 byte）</summary>
    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct WeatherCell
    {
        public Vector2 position;    // ワールド XZ (m)
        public float radius;        // 本体半径 (m)
        public float anvilRadius;   // かなとこ半径 (m)
        [Range(0, 1)] public float intensity;
        [Range(0, 1)] public float rain;
        public float seed;
        public float pad;
        public const int Stride = 32;
    }

    /// <summary>雲マップに渡す天候パラメータ（DynamicWeatherSystem から設定）</summary>
    [Serializable]
    public struct CloudMapState
    {
        [Range(0, 1)] public float coverage;
        [Range(0, 1)] public float coverageVariance;
        [Range(0, 1)] public float stratiform;     // 0 = 対流性（積雲）, 1 = 層状
        [Range(0, 1)] public float convection;     // 塔状積雲の発達度
        [Range(0, 1)] public float altoAmount;     // 中層雲の量
        [Range(0, 1)] public float rain;
        public float cloudBase;                    // 雲底 (m MSL)
        public float cloudTop;                     // ボリューム上端 (m MSL)
        public float altoBase;                     // 中層雲の下端 (m MSL)
        public float altoThickness;                // 中層雲の厚さ (m)
        public float bandScaleKm;                  // 雲帯の波長 (km)
        public float warpKm;                       // ドメインワーピング量 (km)
        [Range(0, 1)] public float density;
        [Range(0, 1)] public float cirrusCoverage;
        public float cirrusAltitude;               // 巻雲 (m)
        public Vector2 windDirection;              // 雲が流れていく向き (XZ)
        public float windSpeed;                    // m/s

        public static CloudMapState Default => new CloudMapState
        {
            coverage = 0.45f, coverageVariance = 0.35f, stratiform = 0.2f, convection = 0.2f,
            altoAmount = 0.2f, rain = 0f, cloudBase = 1200f, cloudTop = 11000f,
            altoBase = 4500f, altoThickness = 900f, bandScaleKm = 40f, warpKm = 12f,
            density = 0.45f, cirrusCoverage = 0.3f, cirrusAltitude = 10500f,
            windDirection = new Vector2(1f, 0.3f).normalized, windSpeed = 8f,
        };

        public static CloudMapState Lerp(in CloudMapState a, in CloudMapState b, float t)
        {
            Vector2 w = Vector2.Lerp(a.windDirection, b.windDirection, t);
            return new CloudMapState
            {
                coverage = Mathf.Lerp(a.coverage, b.coverage, t),
                coverageVariance = Mathf.Lerp(a.coverageVariance, b.coverageVariance, t),
                stratiform = Mathf.Lerp(a.stratiform, b.stratiform, t),
                convection = Mathf.Lerp(a.convection, b.convection, t),
                altoAmount = Mathf.Lerp(a.altoAmount, b.altoAmount, t),
                rain = Mathf.Lerp(a.rain, b.rain, t),
                cloudBase = Mathf.Lerp(a.cloudBase, b.cloudBase, t),
                cloudTop = Mathf.Lerp(a.cloudTop, b.cloudTop, t),
                altoBase = Mathf.Lerp(a.altoBase, b.altoBase, t),
                altoThickness = Mathf.Lerp(a.altoThickness, b.altoThickness, t),
                bandScaleKm = Mathf.Lerp(a.bandScaleKm, b.bandScaleKm, t),
                warpKm = Mathf.Lerp(a.warpKm, b.warpKm, t),
                density = Mathf.Lerp(a.density, b.density, t),
                cirrusCoverage = Mathf.Lerp(a.cirrusCoverage, b.cirrusCoverage, t),
                cirrusAltitude = Mathf.Lerp(a.cirrusAltitude, b.cirrusAltitude, t),
                windDirection = w.sqrMagnitude > 1e-6f ? w.normalized : a.windDirection,
                windSpeed = Mathf.Lerp(a.windSpeed, b.windSpeed, t),
            };
        }
    }

    /// <summary>
    /// HDRP 純正 Volumetric Clouds（Manual）へ 200 km 四方の Cloud Map と多層 Cloud LUT を流し込む。
    /// Cloud Layer（巻雲）も同じ Volume で制御する。
    /// </summary>
    [ExecuteAlways, DefaultExecutionOrder(-50)]
    public class DynamicCloudMapController : MonoBehaviour
    {
        public static DynamicCloudMapController Instance { get; private set; }

        public const int TypeCount = 9;
        public const int MaxCells = 64;
        const float HdrpEarthRadius = 6378100f;

        [Header("参照")]
        public Volume volume;
        public ComputeShader generator;

        [Header("マップ（200 km 四方）")]
        public Vector2 mapCenter = Vector2.zero;
        public float mapSize = 200000f;
        public int resolution = 4096;
        public float fadeStart = 90000f;
        public float fadeEnd = 100000f;
        [Range(0, 1)] public float edgeCoverage = 0f;
        public int seed = 1234;

        [Header("生成の間引き")]
        [Tooltip("1 フレームで生成する行数（4096 行を数フレームに分割）")]
        public int rowsPerFrame = 512;
        public float minBakeInterval = 3f;
        public float maxBakeInterval = 30f;
        public float valueThreshold = 0.02f;
        public float scaleThreshold = 0.03f;

        [Header("補間")]
        [Tooltip("目標値へ寄せる速さ (1/s)")]
        public float smoothing = 0.35f;

        [Header("Cloud LUT")]
        public int lutWidth = 64;
        public int lutHeight = 256;

        [Header("CPU 参照用プレビュー")]
        public int previewSize = 256;

        [Header("目標の天候")]
        public CloudMapState target = CloudMapState.Default;

        public CloudMapState Current => current;
        public RenderTexture CloudMap => front;
        public Texture2D CloudLut => lut;
        public bool IsBaking => baking;
        public IReadOnlyList<WeatherCell> Cells => cells;
        /// <summary>雲場の累積移流量 (m)</summary>
        public Vector2 Drift => drift;

        static readonly int IdCloudMap = Shader.PropertyToID("_CloudMap");
        static readonly int IdPreviewMap = Shader.PropertyToID("_PreviewMap");
        static readonly int IdCells = Shader.PropertyToID("_Cells");
        static readonly int IdMapCenterSize = Shader.PropertyToID("_MapCenterSize");
        static readonly int IdDrift = Shader.PropertyToID("_Drift");
        static readonly int IdShape = Shader.PropertyToID("_Shape");
        static readonly int IdKind = Shader.PropertyToID("_Kind");
        static readonly int IdEdge = Shader.PropertyToID("_Edge");
        static readonly int IdTypeTops = Shader.PropertyToID("_TypeTops");
        static readonly int IdCellCount = Shader.PropertyToID("_CellCount");
        static readonly int IdRowOffset = Shader.PropertyToID("_RowOffset");
        static readonly int IdPreviewSize = Shader.PropertyToID("_PreviewSize");

        RenderTexture front, back, preview;
        Texture2D lut;
        Color[] lutPixels;
        ComputeBuffer cellBuffer;
        readonly List<WeatherCell> cells = new List<WeatherCell>();
        readonly WeatherCell[] cellUpload = new WeatherCell[MaxCells];
        bool cellsDirty = true;

        CloudMapState current, baked;
        Vector2 drift, frontDrift, bakeDrift, previewDrift;
        bool baking;
        int bakeRow, kMain = -1, kPreview = -1;
        float lastBake = -999f;

        readonly float[] typeTops = new float[TypeCount];
        readonly Vector4[] typeTopsPacked = new Vector4[3];
        float lutBase = float.NaN, lutTop, lutAltoBase, lutAltoThick;

        Vector4[] previewData;
        bool previewValid;

        VolumetricClouds clouds;
        CloudLayer cirrus;
        VisualEnvironment env;

        // ------------------------------------------------------------------ 公開 API

        public void SetTarget(in CloudMapState state) => target = state;

        public void SetTargetImmediate(in CloudMapState state)
        {
            target = current = state;
            RebuildLutIfNeeded(true);
            Bake(true);
        }

        public int AddCell(Vector2 worldXZ, float radius, float anvilRadius, float intensity, float rain)
        {
            if (cells.Count >= MaxCells) return -1;
            cells.Add(new WeatherCell
            {
                position = worldXZ, radius = radius, anvilRadius = Mathf.Max(radius, anvilRadius),
                intensity = Mathf.Clamp01(intensity), rain = Mathf.Clamp01(rain),
                seed = UnityEngine.Random.Range(0f, 1000f),
            });
            cellsDirty = true;
            return cells.Count - 1;
        }

        public void SetCell(int index, WeatherCell cell)
        {
            if (index < 0 || index >= cells.Count) return;
            WeatherCell old = cells[index];
            cells[index] = cell;
            if (Mathf.Abs(old.intensity - cell.intensity) > valueThreshold || Mathf.Abs(old.rain - cell.rain) > valueThreshold ||
                Mathf.Abs(old.radius - cell.radius) > 200f || Mathf.Abs(old.anvilRadius - cell.anvilRadius) > 200f ||
                (old.position - cell.position).sqrMagnitude > 250000f)
                cellsDirty = true;
        }

        public void RemoveCell(int index)
        {
            if (index < 0 || index >= cells.Count) return;
            cells.RemoveAt(index);
            cellsDirty = true;
        }

        public void ClearCells()
        {
            cells.Clear();
            cellsDirty = true;
        }

        /// <summary>即座に作り直す（ミッション開始時など）</summary>
        public void ForceRebake() => Bake(true);

        /// <summary>ワールド座標の雲マップ値 (coverage, rain, type 0..1, 雲頂 0..1)。CPU 用 256 解像度。</summary>
        public Vector4 SampleMap(Vector3 world)
        {
            if (!previewValid) return Vector4.zero;
            Vector2 p = new Vector2(world.x, world.z) - mapCenter - (drift - previewDrift);
            float u = p.x / mapSize + 0.5f, v = p.y / mapSize + 0.5f;
            u -= Mathf.Floor(u);
            v -= Mathf.Floor(v);
            float fx = u * previewSize - 0.5f, fy = v * previewSize - 0.5f;
            int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
            float tx = fx - x0, ty = fy - y0;
            Vector4 a = Texel(x0, y0), b = Texel(x0 + 1, y0), c = Texel(x0, y0 + 1), d = Texel(x0 + 1, y0 + 1);
            return Vector4.Lerp(Vector4.Lerp(a, b, tx), Vector4.Lerp(c, d, tx), ty);
        }

        /// <summary>その地点の雲の濃さ 0..1（雲中判定・視程計算用の近似）</summary>
        public float SampleCloudDensity(Vector3 world)
        {
            Vector4 m = SampleMap(world);
            if (m.x <= 0.01f) return 0f;
            float range = Mathf.Max(100f, current.cloudTop - current.cloudBase);
            float h = (world.y - current.cloudBase) / range;
            if (h < 0f || h > 1f || h > m.w) return 0f;
            Color l = SampleLut(m.z, h);
            return Mathf.Clamp01(m.x * l.r * (0.5f + current.density));
        }

        /// <summary>LUT（type 0..1, 正規化高度 0..1）→ (density, erosion, AO)</summary>
        public Color SampleLut(float type, float height)
        {
            if (lutPixels == null) return Color.clear;
            float fx = Mathf.Clamp01(type) * (lutWidth - 1), fy = Mathf.Clamp01(height) * (lutHeight - 1);
            int x0 = (int)fx, y0 = (int)fy;
            int x1 = Mathf.Min(x0 + 1, lutWidth - 1), y1 = Mathf.Min(y0 + 1, lutHeight - 1);
            float tx = fx - x0, ty = fy - y0;
            Color a = lutPixels[y0 * lutWidth + x0], b = lutPixels[y0 * lutWidth + x1];
            Color c = lutPixels[y1 * lutWidth + x0], d = lutPixels[y1 * lutWidth + x1];
            return Color.Lerp(Color.Lerp(a, b, tx), Color.Lerp(c, d, tx), ty);
        }

        // ------------------------------------------------------------------ ライフサイクル

        void OnEnable()
        {
            Instance = this;
            if (generator == null || volume == null) return;
            kMain = generator.FindKernel("CSMain");
            kPreview = generator.FindKernel("CSPreview");
            CreateResources();
            BindVolume();
            current = baked = target;
            RebuildLutIfNeeded(true);
            Bake(true);
            ApplyVolume();
        }

        void OnDisable()
        {
            if (Instance == this) Instance = null;
            baking = false;
            if (clouds != null) clouds.cloudMap.value = null;
            Release(ref front);
            Release(ref back);
            Release(ref preview);
            cellBuffer?.Release();
            cellBuffer = null;
            if (lut != null) DestroyImmediate(lut);
            lut = null;
        }

        void Update()
        {
            if (front == null || clouds == null) return;
            float dt = Application.isPlaying ? Time.deltaTime : 0f;

            current = CloudMapState.Lerp(current, target, 1f - Mathf.Exp(-smoothing * dt));

            Vector2 move = current.windDirection * (current.windSpeed * dt);
            drift += move;
            for (int i = 0; i < cells.Count; i++)
            {
                WeatherCell c = cells[i];
                c.position += move;
                cells[i] = c;
            }

            RebuildLutIfNeeded(false);

            float now = Time.realtimeSinceStartup;
            if (!baking && now - lastBake >= minBakeInterval && (NeedsBake() || now - lastBake >= maxBakeInterval))
                StartBake();
            if (baking) ContinueBake();

            ApplyVolume();
        }

        // ------------------------------------------------------------------ 生成

        void CreateResources()
        {
            front = CreateMap("ISA_CloudMap_A");
            back = CreateMap("ISA_CloudMap_B");
            preview = new RenderTexture(previewSize, previewSize, 0, GraphicsFormat.R32G32B32A32_SFloat)
            {
                name = "ISA_CloudMap_Preview", enableRandomWrite = true, wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Point, hideFlags = HideFlags.DontSave,
            };
            preview.Create();
            previewData = new Vector4[previewSize * previewSize];
            cellBuffer = new ComputeBuffer(MaxCells, WeatherCell.Stride, ComputeBufferType.Structured);
            lut = new Texture2D(lutWidth, lutHeight, GraphicsFormat.R16G16B16A16_SFloat, TextureCreationFlags.None)
            {
                name = "ISA_CloudLut", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave,
            };
            lutPixels = new Color[lutWidth * lutHeight];
        }

        RenderTexture CreateMap(string name)
        {
            var rt = new RenderTexture(resolution, resolution, 0, GraphicsFormat.R8G8B8A8_UNorm)
            {
                name = name, enableRandomWrite = true, useMipMap = false, autoGenerateMips = false,
                wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, anisoLevel = 0,
                hideFlags = HideFlags.DontSave,
            };
            rt.Create();
            return rt;
        }

        static void Release(ref RenderTexture rt)
        {
            if (rt == null) return;
            rt.Release();
            DestroyImmediate(rt);
            rt = null;
        }

        bool NeedsBake()
        {
            if (cellsDirty) return true;
            ref CloudMapState a = ref current;
            ref CloudMapState b = ref baked;
            if (Mathf.Abs(a.coverage - b.coverage) > valueThreshold) return true;
            if (Mathf.Abs(a.coverageVariance - b.coverageVariance) > valueThreshold) return true;
            if (Mathf.Abs(a.stratiform - b.stratiform) > valueThreshold) return true;
            if (Mathf.Abs(a.convection - b.convection) > valueThreshold) return true;
            if (Mathf.Abs(a.altoAmount - b.altoAmount) > valueThreshold) return true;
            if (Mathf.Abs(a.rain - b.rain) > valueThreshold) return true;
            if (Mathf.Abs(a.bandScaleKm - b.bandScaleKm) > b.bandScaleKm * scaleThreshold) return true;
            if (Mathf.Abs(a.warpKm - b.warpKm) > Mathf.Max(0.5f, b.warpKm * scaleThreshold)) return true;
            // 雲頂・雲底が動くと種別ごとの雲頂（A チャンネル）が変わる
            if (Mathf.Abs(a.cloudBase - b.cloudBase) > 150f || Mathf.Abs(a.cloudTop - b.cloudTop) > 300f) return true;
            if (Mathf.Abs(a.altoBase - b.altoBase) > 150f || Mathf.Abs(a.altoThickness - b.altoThickness) > 100f) return true;
            return false;
        }

        void SetParams(in CloudMapState s, Vector2 driftAt)
        {
            int n = Mathf.Min(cells.Count, MaxCells);
            for (int i = 0; i < n; i++) cellUpload[i] = cells[i];
            cellBuffer.SetData(cellUpload, 0, 0, Mathf.Max(1, n));
            cellsDirty = false;

            for (int i = 0; i < 3; i++)
                typeTopsPacked[i] = new Vector4(Top(i * 4), Top(i * 4 + 1), Top(i * 4 + 2), Top(i * 4 + 3));

            float cyclesPerMap = Mathf.Max(1f, mapSize / Mathf.Max(1000f, s.bandScaleKm * 1000f));
            generator.SetVector(IdMapCenterSize, new Vector4(mapCenter.x, mapCenter.y, mapSize, resolution));
            generator.SetVector(IdDrift, new Vector4(driftAt.x, driftAt.y, seed & 0xffff, (seed >> 16) & 0xff));
            generator.SetVector(IdShape, new Vector4(s.coverage, s.coverageVariance, cyclesPerMap, s.warpKm * 1000f / mapSize));
            generator.SetVector(IdKind, new Vector4(s.stratiform, s.convection, s.altoAmount, s.rain));
            generator.SetVector(IdEdge, new Vector4(fadeStart, fadeEnd, edgeCoverage, 0f));
            generator.SetVectorArray(IdTypeTops, typeTopsPacked);
            generator.SetInt(IdCellCount, n);
            generator.SetInt(IdPreviewSize, previewSize);
            foreach (int k in new[] { kMain, kPreview }) generator.SetBuffer(k, IdCells, cellBuffer);
            generator.SetTexture(kMain, IdCloudMap, back);
            generator.SetTexture(kPreview, IdPreviewMap, preview);
        }

        float Top(int i) => i < TypeCount ? typeTops[i] : 0f;

        void StartBake()
        {
            baked = current;
            bakeDrift = drift;
            SetParams(baked, bakeDrift);
            int g = Mathf.CeilToInt(previewSize / 8f);
            generator.Dispatch(kPreview, g, g, 1);
            RequestPreview(bakeDrift);
            bakeRow = 0;
            baking = true;
        }

        void ContinueBake()
        {
            int rows = Mathf.Clamp(rowsPerFrame, 8, resolution - bakeRow);
            generator.SetTexture(kMain, IdCloudMap, back);
            generator.SetBuffer(kMain, IdCells, cellBuffer);
            generator.SetInt(IdRowOffset, bakeRow);
            generator.Dispatch(kMain, Mathf.CeilToInt(resolution / 8f), Mathf.CeilToInt(rows / 8f), 1);
            bakeRow += rows;
            if (bakeRow < resolution) return;

            (front, back) = (back, front);
            frontDrift = bakeDrift;
            baking = false;
            lastBake = Time.realtimeSinceStartup;
            clouds.cloudMap.Override(front);
        }

        /// <summary>全行を 1 フレームで生成（起動時・強制更新）</summary>
        void Bake(bool immediate)
        {
            if (front == null) return;
            StartBake();
            if (!immediate) return;
            int keep = rowsPerFrame;
            rowsPerFrame = resolution;
            ContinueBake();
            rowsPerFrame = keep;
        }

        void RequestPreview(Vector2 driftAt)
        {
            AsyncGPUReadback.Request(preview, 0, req =>
            {
                if (req.hasError || previewData == null) return;
                var data = req.GetData<Vector4>();
                if (data.Length != previewData.Length) return;
                data.CopyTo(previewData);
                previewDrift = driftAt;
                previewValid = true;
            });
        }

        Vector4 Texel(int x, int y)
        {
            x = (x % previewSize + previewSize) % previewSize;
            y = (y % previewSize + previewSize) % previewSize;
            return previewData[y * previewSize + x];
        }

        // ------------------------------------------------------------------ 多層 Cloud LUT

        void RebuildLutIfNeeded(bool force)
        {
            CloudMapState s = current;
            if (!force && !float.IsNaN(lutBase) &&
                Mathf.Abs(s.cloudBase - lutBase) < 50f && Mathf.Abs(s.cloudTop - lutTop) < 100f &&
                Mathf.Abs(s.altoBase - lutAltoBase) < 50f && Mathf.Abs(s.altoThickness - lutAltoThick) < 50f)
                return;

            lutBase = s.cloudBase;
            lutTop = s.cloudTop;
            lutAltoBase = s.altoBase;
            lutAltoThick = s.altoThickness;

            float range = Mathf.Max(500f, s.cloudTop - s.cloudBase);
            float altoLo = Mathf.Max(0f, s.altoBase - s.cloudBase);
            float altoHi = Mathf.Min(range, altoLo + Mathf.Max(100f, s.altoThickness));

            for (int y = 0; y < lutHeight; y++)
            {
                float z = (y + 0.5f) / lutHeight * range;
                for (int x = 0; x < lutWidth; x++)
                {
                    float t = x / (float)(lutWidth - 1) * (TypeCount - 1);
                    int a = Mathf.FloorToInt(t), b = Mathf.Min(a + 1, TypeCount - 1);
                    Vector3 pa = Profile(a, z, range, altoLo, altoHi);
                    Vector3 pb = Profile(b, z, range, altoLo, altoHi);
                    Vector3 p = Vector3.Lerp(pa, pb, t - a);
                    lutPixels[y * lutWidth + x] = new Color(p.x, p.y, p.z, 1f);
                }
            }
            lut.SetPixels(lutPixels);
            lut.Apply(false, false);

            const float margin = 150f;
            float[] tops = { altoHi, 350f, 900f, 1800f, Mathf.Max(1800f, altoHi), 4500f, 7500f, range, range };
            for (int i = 0; i < TypeCount; i++) typeTops[i] = Mathf.Clamp01((tops[i] + margin) / range);
        }

        static float Bump(float z, float lo, float hi, float fadeIn, float fadeOut)
        {
            if (z < lo || z > hi) return 0f;
            return Mathf.SmoothStep(0f, 1f, (z - lo) / Mathf.Max(1f, fadeIn)) *
                   (1f - Mathf.SmoothStep(0f, 1f, (z - (hi - fadeOut)) / Mathf.Max(1f, fadeOut)));
        }

        // (density, erosion, AO)
        static Vector3 Cumulus(float z, float top)
        {
            float d = Bump(z, 0f, top, top * 0.08f, top * 0.55f);
            float h = Mathf.Clamp01(z / top);
            return new Vector3(d, Mathf.Lerp(0.55f, 1f, h), 0.5f * (1f - h));
        }

        static Vector3 Alto(float z, float lo, float hi)
        {
            float th = hi - lo;
            return new Vector3(Bump(z, lo, hi, th * 0.25f, th * 0.45f) * 0.8f, 0.85f, 0.25f);
        }

        static Vector3 Profile(int type, float z, float range, float altoLo, float altoHi)
        {
            switch (type)
            {
                case 0: return Alto(z, altoLo, altoHi);                                        // 高積雲
                case 1: return new Vector3(Bump(z, 0f, 350f, 60f, 150f), 0.45f, 0.15f);         // 層雲
                case 2: return new Vector3(Bump(z, 0f, 900f, 120f, 350f), 0.6f, 0.3f);          // 層積雲
                case 3: return Cumulus(z, 1800f);                                               // 積雲
                case 4:                                                                         // 積雲 + 高積雲
                {
                    Vector3 cu = Cumulus(z, 1800f), ac = Alto(z, altoLo, altoHi);
                    return cu.x >= ac.x ? cu : ac;
                }
                case 5: return Cumulus(z, Mathf.Min(4500f, range));                             // 雄大積雲
                case 6: return Cumulus(z, Mathf.Min(7500f, range));                             // 塔状積雲
                case 7:                                                                         // 積乱雲
                {
                    float h = z / range;
                    float d = Bump(z, 0f, range, 200f, range * 0.06f);
                    return new Vector3(d, Mathf.Lerp(0.7f, 0.45f, h), 0.6f * (1f - h));
                }
                default:                                                                        // かなとこ + 下層のちぎれ雲
                {
                    float anvil = Bump(z, range - 2200f, range, 700f, 500f);
                    float scud = 0.35f * Bump(z, 0f, 500f, 80f, 200f);
                    return anvil >= scud ? new Vector3(anvil, 0.5f, 0.2f) : new Vector3(scud, 0.8f, 0.3f);
                }
            }
        }

        // ------------------------------------------------------------------ HDRP Volume

        void BindVolume()
        {
            VolumeProfile profile = volume.profile;   // インスタンス（アセットは書き換えない）
            if (!profile.TryGet(out clouds)) clouds = profile.Add<VolumetricClouds>(true);
            if (!profile.TryGet(out cirrus)) cirrus = profile.Add<CloudLayer>(true);
            if (!profile.TryGet(out env)) env = profile.Add<VisualEnvironment>(true);

            clouds.active = true;
            clouds.enable.Override(true);
            clouds.cloudControl.Override(VolumetricClouds.CloudControl.Manual);
            clouds.cloudMap.Override(front);
            clouds.cloudLut.Override(lut);
            clouds.cloudMapSpeedMultiplier.Override(0f);   // マップの移流はこちらで行う

            env.cloudType.Override((int)CloudType.CloudLayer);
            cirrus.active = true;
            cirrus.layers.Override(CloudMapMode.Single);
            cirrus.layerA.opacityR.Override(1f);
            cirrus.layerA.lighting.Override(true);
        }

        void ApplyVolume()
        {
            CloudMapState s = current;
            float range = Mathf.Max(500f, s.cloudTop - s.cloudBase);
            clouds.bottomAltitude.Override(s.cloudBase);
            clouds.altitudeRange.Override(range);
            clouds.densityMultiplier.Override(s.density);
            clouds.shapeFactor.Override(Mathf.Lerp(0.9f, 0.65f, s.stratiform));
            clouds.erosionFactor.Override(Mathf.Lerp(0.8f, 0.55f, s.stratiform));
            clouds.cloudLut.Override(lut);

            float angle = Mathf.Atan2(s.windDirection.y, s.windDirection.x) * Mathf.Rad2Deg;
            if (angle < 0f) angle += 360f;
            clouds.orientation.Override(new WindParameter.WindParamaterValue { mode = WindParameter.WindOverrideMode.Custom, customValue = angle });
            clouds.globalWindSpeed.Override(new WindParameter.WindParamaterValue { mode = WindParameter.WindOverrideMode.Custom, customValue = s.windSpeed * 3.6f });

            // HDRP の UV = posPS.xz / N * tiling + offset + 0.5 を 200 km 固定に合わせる
            VisualEnvironment ve = VolumeManager.instance.isInitialized && VolumeManager.instance.stack != null
                ? VolumeManager.instance.stack.GetComponent<VisualEnvironment>() : null;
            if (ve == null) ve = env;
            float planetRadius = ve.planetRadius.value * 1000f;
            float mid = s.cloudBase + range * 0.5f;
            float n2 = (HdrpEarthRadius + mid) * (HdrpEarthRadius + mid) - HdrpEarthRadius * planetRadius;
            float normalization = Mathf.Sqrt(Mathf.Max(1f, n2));
            Vector2 planetXZ = Vector2.zero;
            if (ve.renderingSpace.value == RenderingSpace.World && ve.centerMode.value != VisualEnvironment.PlanetMode.Automatic)
                planetXZ = new Vector2(ve.planetCenter.value.x, ve.planetCenter.value.z) * 1000f;
            Vector2 scroll = drift - frontDrift;
            float tiling = normalization / mapSize;
            clouds.cloudTiling.Override(new Vector2(tiling, tiling));
            clouds.cloudOffset.Override((planetXZ - mapCenter - scroll) / mapSize);

            cirrus.opacity.Override(s.cirrusCoverage);
            cirrus.layerA.altitude.Override(s.cirrusAltitude);
            cirrus.layerA.scrollOrientation.Override(new WindParameter.WindParamaterValue { mode = WindParameter.WindOverrideMode.Custom, customValue = angle });
            cirrus.layerA.scrollSpeed.Override(new WindParameter.WindParamaterValue { mode = WindParameter.WindOverrideMode.Custom, customValue = s.windSpeed * 3.6f * 2.5f });
        }
    }
}
