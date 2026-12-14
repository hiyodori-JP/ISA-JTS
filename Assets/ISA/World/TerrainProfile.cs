using Unity.Mathematics;

namespace ISA.World
{
    /// <summary>
    /// 地図全体の低解像度の高さ(遠景タイル、約 62 m 間隔)。地形が読み込まれていない所でも、電波の見通しなどを調べられる。
    /// </summary>
    public static class TerrainProfile
    {
        const double EARTH_EFFECTIVE = 8_500_000.0;   // 電波の屈折を入れた地球の半径(4/3)

        static ushort[][] tiles;
        static MapMeta meta;
        static readonly object gate = new object();

        public static bool Load(string mapName = "Hokkaido")
        {
            if (tiles != null) return true;
            lock (gate)
            {
                if (tiles != null) return true;
                var m = MapMeta.Load(mapName);
                if (m == null) return false;
                int n = m.farTilesPerSide, res = m.farResolution;
                var t = new ushort[n * n][];
                for (int fz = 0; fz < n; fz++)
                    for (int fx = 0; fx < n; fx++)
                    {
                        byte[] b = System.IO.File.ReadAllBytes(m.FarTilePath(fx, fz));
                        var a = new ushort[res * res];
                        System.Buffer.BlockCopy(b, 0, a, 0, math.min(b.Length, a.Length * 2));
                        t[fz * n + fx] = a;
                    }
                meta = m;
                tiles = t;
                return true;
            }
        }

        /// <summary>ワールド座標(x, z)の地面の高さ(m)。海は 0 にする</summary>
        public static float Height(double x, double z)
        {
            if (tiles == null && !Load()) return 0f;
            double gx = x + meta.mapSize * 0.5, gz = z + meta.mapSize * 0.5;
            int n = meta.farTilesPerSide, res = meta.farResolution;
            int fx = (int)math.floor(gx / meta.farTileSize), fz = (int)math.floor(gz / meta.farTileSize);
            if (fx < 0 || fz < 0 || fx >= n || fz >= n) return 0f;
            double u = (gx - fx * meta.farTileSize) / meta.farTileSize * (res - 1), v = (gz - fz * meta.farTileSize) / meta.farTileSize * (res - 1);
            int iu = math.min((int)u, res - 2), iv = math.min((int)v, res - 2);
            float a = (float)(u - iu), b = (float)(v - iv);
            ushort[] t = tiles[fz * n + fx];
            float h00 = t[iv * res + iu], h10 = t[iv * res + iu + 1], h01 = t[(iv + 1) * res + iu], h11 = t[(iv + 1) * res + iu + 1];
            float k = math.lerp(math.lerp(h00, h10, a), math.lerp(h01, h11, a), b) / 65535f;
            return math.max(0f, meta.heightMin + k * meta.HeightRange);
        }

        /// <summary>
        /// 2 点の間の見通し。clearance = 電波の通り道と地形のいちばん近い所の差(m、マイナスなら山に隠れている)。地球の丸みも入れる。
        /// </summary>
        /// skip = 両端のこの距離(m)は調べない(アンテナのすぐ下の地面は粗い高さだと山に見える)。
        public static float Clearance(double3 a, double3 b, double step = 400.0, double skip = 0.0)
        {
            double d = math.distance(a.xz, b.xz);
            int count = math.max(2, (int)(d / step));
            float worst = float.MaxValue;
            for (int i = 1; i < count; i++)
            {
                double t = (double)i / count;
                if (t * d < skip || (1 - t) * d < skip) continue;
                double x = math.lerp(a.x, b.x, t), z = math.lerp(a.z, b.z, t);
                double bulge = (t * d) * ((1 - t) * d) / (2 * EARTH_EFFECTIVE);
                double ray = math.lerp(a.y, b.y, t) - bulge;
                worst = math.min(worst, (float)(ray - Height(x, z)));
            }
            return worst;
        }

        /// <summary>電波の届く地平線の距離(m)。高さは地面からではなく海面から</summary>
        public static double Horizon(double heightA, double heightB) =>
            math.sqrt(2 * EARTH_EFFECTIVE * math.max(heightA, 1.5)) + math.sqrt(2 * EARTH_EFFECTIVE * math.max(heightB, 1.5));
    }
}
