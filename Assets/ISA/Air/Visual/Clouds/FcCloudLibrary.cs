// 雲の種類(9 種)と気象プリセット。自前のボリュメトリック雲(FcCloudRenderer)の設定。
using System;
using UnityEngine;

namespace ISA.Air
{
    public enum FcCloudKind
    {
        Cirrus,         // 巻雲
        Cirrocumulus,   // 巻積雲
        Cirrostratus,   // 巻層雲
        Altocumulus,    // 高積雲
        Altostratus,    // 高層雲
        Stratus,        // 層雲
        Stratocumulus,  // 層積雲
        Cumulus,        // 積雲(扁平〜雄大は発達度で)
        Cumulonimbus,   // 積乱雲
    }

    /// <summary>雲の立体の作り方(シェーダーの分岐と同じ並び)</summary>
    public enum FcCloudShape { Sheet = 0, Cells = 1, Cumulus = 2, Storm = 3, Fibrous = 4 }

    public enum FcWeatherPreset { Clear, Cloudy, Overcast, Thunderstorm, HighCloud, Mixed }

    public enum FcCloudQuality { Low, Medium, High, Ultra }

    /// <summary>雲の種類ひとつ: 高さ、形の作り方、濃さ、ノイズの大きさ</summary>
    [Serializable]
    public class FcCloudProfile
    {
        public FcCloudKind kind;
        public string label;
        [Tooltip("雲底 [m]")] public float bottom = 1000f;
        [Tooltip("雲頂 [m]")] public float top = 2000f;
        public FcCloudShape shape = FcCloudShape.Cumulus;
        [Tooltip("消散係数 [1/m](密度 1 のとき)。積雲 0.05 前後、巻雲 0.003 前後")] public float extinction = 0.05f;
        [Tooltip("形のノイズの周期 [m](もくもくの大きさ)")] public float shapeSize = 5000f;
        [Tooltip("侵食ノイズの周期 [m](縁の細かさ)")] public float detailSize = 600f;
        [Range(0f, 1f)] [Tooltip("縁の侵食の強さ")] public float erosion = 0.4f;
        [Tooltip("塊の模様の周期 [m](雲の塊の地図が繰り返す長さ)")] public float cellPeriod = 40000f;
        [Tooltip("風下へ引き伸ばす倍率(巻雲の筋)")] public float stretch = 1f;
        [Range(0f, 1f)] [Tooltip("雨(雲底が暗く濃くなる)")] public float rain;
    }

    /// <summary>プリセットの中の雲層ひとつ</summary>
    [Serializable]
    public class FcCloudLayer
    {
        public FcCloudKind kind;
        [Range(0f, 1f)] public float coverage = 0.3f;
        [Tooltip("雲底 [m]、0 以下なら種類の値")] public float bottom = -1f;
        [Tooltip("厚さ [m]、0 以下なら種類の値")] public float thickness = -1f;
        [Range(0f, 2f)] [Tooltip("濃さの倍率")] public float density = 1f;
        [Range(0f, 1f)] [Tooltip("積雲の発達(0 扁平積雲 .. 1 雄大積雲)")] public float development = 0.3f;
        [Tooltip("塊・ノイズの大きさの倍率")] public float scale = 1f;
    }

    [Serializable]
    public class FcWeatherSetting
    {
        public FcWeatherPreset preset;
        public string label;
        public FcCloudLayer[] layers = new FcCloudLayer[0];
        [Tooltip("風の吹いて来る向き [deg]、北 0 東 90")] public float windFrom = 270f;
        [Tooltip("地上付近の風速 [km/h](上空ほど強い)")] public float windSpeed = 40f;
        [Tooltip("視程 [m](大気のかすみ)")] public float visibility = 60000f;
        [Range(0f, 1f)] public float rain;
        [Tooltip("全体の雲量の目安(シーカー、露出)")] [Range(0f, 1f)] public float cloudiness = 0.3f;
        [Tooltip("雲の生成・発達・減衰の速さ(1 で 1 時間ほどで雲の多い所が入れ替わる)")] public float evolution = 1f;
        public int seed = 1;
    }

    /// <summary>Resources/Clouds/FcCloudLibrary: 雲の種類、気象プリセット</summary>
    [CreateAssetMenu(menuName = "ISA/Cloud Library")]
    public class FcCloudLibrary : ScriptableObject
    {
        public const string RESOURCE = "Clouds/FcCloudLibrary";

        [Tooltip("広域の気象の地図の一辺 [km](雲の多い所・少ない所。繰り返す)")] public float weatherSize = 1200f;
        [Tooltip("雲を描く最大距離 [m]")] public float maxDistance = 160000f;
        public FcCloudProfile[] profiles = new FcCloudProfile[0];
        public FcWeatherSetting[] presets = new FcWeatherSetting[0];

        public FcCloudProfile Profile(FcCloudKind kind)
        {
            foreach (var p in profiles) if (p.kind == kind) return p;
            return null;
        }

        public FcWeatherSetting Preset(FcWeatherPreset preset)
        {
            foreach (var p in presets) if (p.preset == preset) return p;
            return presets.Length > 0 ? presets[0] : null;
        }

        public void Heights(FcCloudLayer l, out float bottom, out float top)
        {
            var p = Profile(l.kind);
            bottom = l.bottom > 0f ? l.bottom : p.bottom;
            top = bottom + (l.thickness > 0f ? l.thickness : p.top - p.bottom);
        }

        static FcCloudProfile P(FcCloudKind k, string label, float bottom, float top, FcCloudShape shape, float extinction,
            float shapeSize, float detailSize, float erosion, float cellPeriod, float stretch = 1f, float rain = 0f) =>
            new FcCloudProfile { kind = k, label = label, bottom = bottom, top = top, shape = shape, extinction = extinction,
                shapeSize = shapeSize, detailSize = detailSize, erosion = erosion, cellPeriod = cellPeriod, stretch = stretch, rain = rain };

        static FcCloudLayer L(FcCloudKind k, float coverage, float development = 0.3f, float bottom = -1f, float thickness = -1f, float density = 1f, float scale = 1f) =>
            new FcCloudLayer { kind = k, coverage = coverage, development = development, bottom = bottom, thickness = thickness, density = density, scale = scale };

        /// <summary>初期値: 9 種の雲と 6 つの天気</summary>
        public void Defaults()
        {
            weatherSize = 1200f;
            maxDistance = 160000f;
            profiles = new[]
            {
                P(FcCloudKind.Cirrus, "巻雲 Ci", 8500f, 9800f, FcCloudShape.Fibrous, 0.0015f, 9000f, 900f, 0.6f, 60000f, 6f),
                P(FcCloudKind.Cirrocumulus, "巻積雲 Cc", 7500f, 7900f, FcCloudShape.Cells, 0.004f, 900f, 120f, 0.55f, 4000f),
                P(FcCloudKind.Cirrostratus, "巻層雲 Cs", 8000f, 9200f, FcCloudShape.Sheet, 0.0004f, 20000f, 1500f, 0.3f, 60000f, 3f),
                P(FcCloudKind.Altocumulus, "高積雲 Ac", 3500f, 4100f, FcCloudShape.Cells, 0.012f, 1500f, 200f, 0.55f, 14000f),
                P(FcCloudKind.Altostratus, "高層雲 As", 3200f, 4800f, FcCloudShape.Sheet, 0.012f, 18000f, 1200f, 0.25f, 60000f),
                P(FcCloudKind.Stratus, "層雲 St", 250f, 700f, FcCloudShape.Sheet, 0.025f, 12000f, 800f, 0.3f, 60000f, 1f, 0.2f),
                P(FcCloudKind.Stratocumulus, "層積雲 Sc", 900f, 1500f, FcCloudShape.Cells, 0.025f, 1600f, 220f, 0.6f, 26000f),
                P(FcCloudKind.Cumulus, "積雲 Cu", 1100f, 3300f, FcCloudShape.Cumulus, 0.03f, 1100f, 180f, 0.55f, 40000f),
                P(FcCloudKind.Cumulonimbus, "積乱雲 Cb", 900f, 12000f, FcCloudShape.Storm, 0.05f, 3000f, 400f, 0.6f, 120000f, 1f, 1f),
            };
            presets = new[]
            {
                new FcWeatherSetting { preset = FcWeatherPreset.Clear, label = "晴天", windFrom = 270f, windSpeed = 25f, visibility = 80000f, cloudiness = 0.2f, seed = 11,
                    layers = new[] { L(FcCloudKind.Cumulus, 0.3f, 0.15f, 1000f, 1300f), L(FcCloudKind.Cirrus, 0.25f, 0f, -1f, -1f, 0.8f) } },
                new FcWeatherSetting { preset = FcWeatherPreset.Cloudy, label = "雲量の多い天気", windFrom = 250f, windSpeed = 35f, visibility = 50000f, cloudiness = 0.6f, seed = 23,
                    layers = new[] { L(FcCloudKind.Cumulus, 0.55f, 0.7f, 1100f, 4200f), L(FcCloudKind.Altocumulus, 0.3f), L(FcCloudKind.Cirrostratus, 0.35f) } },
                new FcWeatherSetting { preset = FcWeatherPreset.Overcast, label = "曇天", windFrom = 200f, windSpeed = 30f, visibility = 20000f, rain = 0.1f, cloudiness = 0.95f, seed = 37, evolution = 0.5f,
                    layers = new[] { L(FcCloudKind.Stratocumulus, 0.9f), L(FcCloudKind.Stratus, 0.45f), L(FcCloudKind.Altostratus, 0.8f) } },
                new FcWeatherSetting { preset = FcWeatherPreset.Thunderstorm, label = "雷雨", windFrom = 220f, windSpeed = 45f, visibility = 15000f, rain = 0.8f, cloudiness = 0.85f, seed = 41, evolution = 2f,
                    layers = new[] { L(FcCloudKind.Cumulonimbus, 0.55f), L(FcCloudKind.Cumulus, 0.5f, 0.9f, 1000f, 5500f), L(FcCloudKind.Altostratus, 0.35f, 0f, 5500f, 1500f, 0.8f) } },
                new FcWeatherSetting { preset = FcWeatherPreset.HighCloud, label = "高層雲主体", windFrom = 260f, windSpeed = 50f, visibility = 50000f, cloudiness = 0.7f, seed = 53,
                    layers = new[] { L(FcCloudKind.Altostratus, 0.7f), L(FcCloudKind.Cirrostratus, 0.6f), L(FcCloudKind.Cirrus, 0.5f), L(FcCloudKind.Cumulus, 0.12f, 0f, 1200f, 700f) } },
                new FcWeatherSetting { preset = FcWeatherPreset.Mixed, label = "複数の雲の混在", windFrom = 240f, windSpeed = 40f, visibility = 40000f, rain = 0.2f, cloudiness = 0.55f, seed = 67,
                    layers = new[] { L(FcCloudKind.Cumulus, 0.4f, 0.55f, 1100f, 3800f), L(FcCloudKind.Cumulonimbus, 0.12f), L(FcCloudKind.Altocumulus, 0.4f),
                        L(FcCloudKind.Cirrocumulus, 0.35f), L(FcCloudKind.Cirrus, 0.4f) } },
            };
        }
    }
}
