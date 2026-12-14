using Unity.Mathematics;
using UnityEngine;

namespace ISA.World
{
    /// <summary>
    /// 地形の自動の塗り分け(高さ・傾き・ノイズから、TerrainLayer の割合を決める)。
    /// レイヤーの順番: 0 草地 / 1 土・荒れた草 / 2 岩 / 3 高山の低木(ハイマツ帯)/ 4 雪 / 5 砂(海岸・川原)
    /// 計算は純粋な数式だけなので、別スレッドでも呼べる。
    /// </summary>
    [System.Serializable]
    public class TerrainPainter
    {
        public const int LayerCount = 6;

        [Header("傾き(度)")]
        public float soilSlope = 18f;
        public float rockSlope = 34f;
        [Header("高さ(m)")]
        public float sandMaxHeight = 4f;
        public float alpineHeight = 1300f;
        public float snowHeight = 1850f;
        [Header("ばらつき")]
        public float noiseScale = 0.004f;
        public float noiseStrength = 0.35f;

        /// <summary>
        /// heights: [z, x](0〜1)。worldX0/Z0: タイルの南西の角のワールド座標。返り値: [z, x, layer]
        /// </summary>
        public float[,,] Compute(float[,] heights, float tileSize, float heightMin, float heightRange,
                                 double worldX0, double worldZ0, int alphaRes)
        {
            int res = heights.GetLength(0);
            float cell = tileSize / (res - 1);
            var a = new float[alphaRes, alphaRes, LayerCount];
            float step = (res - 1) / (float)(alphaRes - 1);
            float px = tileSize / (alphaRes - 1);
            var w = new float[LayerCount];

            for (int z = 0; z < alphaRes; z++)
                for (int x = 0; x < alphaRes; x++)
                {
                    float fx = x * step, fz = z * step;
                    int hx = math.clamp((int)math.round(fx), 1, res - 2);
                    int hz = math.clamp((int)math.round(fz), 1, res - 2);
                    float h = heightMin + Sample(heights, fx, fz, res) * heightRange;
                    float dx = (heights[hz, hx + 1] - heights[hz, hx - 1]) * heightRange / (2 * cell);
                    float dz = (heights[hz + 1, hx] - heights[hz - 1, hx]) * heightRange / (2 * cell);
                    float slope = math.degrees(math.atan(math.sqrt(dx * dx + dz * dz)));
                    // 曲率(谷 = 正): 谷は土・砂利がたまる
                    float lap = (heights[hz, hx + 1] + heights[hz, hx - 1] + heights[hz + 1, hx] + heights[hz - 1, hx] - 4 * heights[hz, hx]) * heightRange / (cell * cell);

                    double wx = worldX0 + x * px, wz = worldZ0 + z * px;
                    float n1 = Fbm(wx * noiseScale, wz * noiseScale);
                    float n2 = Fbm(wx * noiseScale * 4.7 + 31.7, wz * noiseScale * 4.7 - 11.3);
                    float jitter = (n1 - 0.5f) * noiseStrength;

                    float sand = Smooth(sandMaxHeight + 2f, sandMaxHeight - 1f, h) * (1f - Smooth(8f, 14f, slope));
                    float snow = Smooth(snowHeight - 120f, snowHeight + 80f, h + jitter * 300f) * (1f - Smooth(38f, 48f, slope));
                    float alpine = Smooth(alpineHeight - 150f, alpineHeight + 100f, h + jitter * 250f) * (1f - snow);
                    float rock = Smooth(rockSlope - 6f, rockSlope + 4f, slope + jitter * 12f);
                    float soil = Smooth(soilSlope - 6f, soilSlope + 6f, slope + jitter * 10f) * (1f - rock)
                               + math.saturate(lap * 0.6f) * 0.5f + math.saturate(n2 - 0.62f) * 1.5f;

                    w[5] = sand;
                    w[4] = snow * (1f - sand);
                    w[2] = rock * (1f - sand) * (1f - snow * 0.7f);
                    w[3] = alpine * (1f - w[2]) * (1f - sand);
                    w[1] = soil * (1f - w[2]) * (1f - w[3]) * (1f - w[4]) * (1f - sand);
                    w[0] = math.max(0f, 1f - w[1] - w[2] - w[3] - w[4] - w[5]);

                    float sum = 0f;
                    for (int i = 0; i < LayerCount; i++) sum += w[i];
                    float inv = sum > 1e-5f ? 1f / sum : 0f;
                    for (int i = 0; i < LayerCount; i++) a[z, x, i] = w[i] * inv;
                }
            return a;
        }

        static float Sample(float[,] h, float fx, float fz, int res)
        {
            int x0 = math.min((int)fx, res - 2), z0 = math.min((int)fz, res - 2);
            float tx = fx - x0, tz = fz - z0;
            return math.lerp(math.lerp(h[z0, x0], h[z0, x0 + 1], tx), math.lerp(h[z0 + 1, x0], h[z0 + 1, x0 + 1], tx), tz);
        }

        static float Smooth(float e0, float e1, float v) => math.smoothstep(math.min(e0, e1), math.max(e0, e1), e0 < e1 ? v : e0 + e1 - v);

        static float Fbm(double x, double z)
        {
            float s = 0f, amp = 0.5f;
            for (int o = 0; o < 4; o++) { s += amp * ValueNoise(x, z); x *= 2.03; z *= 2.03; amp *= 0.5f; }
            return s / 0.9375f;
        }

        static float ValueNoise(double x, double z)
        {
            double fx = math.floor(x), fz = math.floor(z);
            int ix = (int)(long)fx, iz = (int)(long)fz;
            float tx = (float)(x - fx), tz = (float)(z - fz);
            tx = tx * tx * (3 - 2 * tx); tz = tz * tz * (3 - 2 * tz);
            return math.lerp(math.lerp(Hash(ix, iz), Hash(ix + 1, iz), tx), math.lerp(Hash(ix, iz + 1), Hash(ix + 1, iz + 1), tx), tz);
        }

        static float Hash(int x, int z)
        {
            uint h = (uint)(x * 374761393 + z * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777215f;
        }
    }
}
