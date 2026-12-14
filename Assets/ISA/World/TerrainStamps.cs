using System.Collections.Generic;
using Unity.Mathematics;

namespace ISA.World
{
    /// <summary>
    /// 地形を平らにする場所(滑走路・誘導路・エプロン)。地形タイルを作るとき、高さに当てはめる。
    /// 回転した長方形 + まわりの margin でなだらかにつなぐ。
    /// </summary>
    public static class TerrainStamps
    {
        public struct Stamp
        {
            public double2 center;    // ワールド x, z
            public double2 along;     // 長辺の向き(単位)
            public double halfLength, halfWidth, margin;
            public float height;      // ワールド高さ(m)
        }

        static readonly List<Stamp> stamps = new List<Stamp>();
        public static IReadOnlyList<Stamp> All => stamps;
        public static void Add(Stamp s) { lock (stamps) stamps.Add(s); }
        public static void Clear() { lock (stamps) stamps.Clear(); }

        /// <summary>heights[z, x](0〜1)。sw = タイルの南西の角のワールド座標。当たったら true</summary>
        public static bool Apply(float[,] heights, double2 sw, double tileSize, float heightMin, float heightRange)
        {
            bool any = false;
            int res = heights.GetLength(0);
            double cell = tileSize / (res - 1);
            lock (stamps)
            {
                foreach (Stamp s in stamps)
                {
                    double reach = math.sqrt(s.halfLength * s.halfLength + s.halfWidth * s.halfWidth) + s.margin;
                    if (s.center.x + reach < sw.x || s.center.x - reach > sw.x + tileSize ||
                        s.center.y + reach < sw.y || s.center.y - reach > sw.y + tileSize) continue;
                    double2 across = new double2(s.along.y, -s.along.x);
                    float target = (s.height - heightMin) / heightRange;
                    int x0 = math.max(0, (int)((s.center.x - reach - sw.x) / cell));
                    int x1 = math.min(res - 1, (int)math.ceil((s.center.x + reach - sw.x) / cell));
                    int z0 = math.max(0, (int)((s.center.y - reach - sw.y) / cell));
                    int z1 = math.min(res - 1, (int)math.ceil((s.center.y + reach - sw.y) / cell));
                    for (int z = z0; z <= z1; z++)
                        for (int x = x0; x <= x1; x++)
                        {
                            double2 d = new double2(sw.x + x * cell, sw.y + z * cell) - s.center;
                            double u = math.abs(math.dot(d, s.along)) - s.halfLength;
                            double v = math.abs(math.dot(d, across)) - s.halfWidth;
                            double outside = math.length(math.max(new double2(u, v), 0));
                            if (outside >= s.margin) continue;
                            float w = (float)(1 - math.smoothstep(0, s.margin, outside));
                            heights[z, x] = math.lerp(heights[z, x], target, w);
                            any = true;
                        }
                }
            }
            return any;
        }
    }
}
