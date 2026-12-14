using Unity.Mathematics;

namespace ISA.World
{
    /// <summary>
    /// 緯度経度 → ワールド座標(m)。WGS84 の横メルカトル(k0, 中心 lat0/lon0、Krüger の級数)。
    /// GIS/tools/build_heightmap.py と同じ投影。x = 東, z = 北, 原点 = 地図の中心。
    /// </summary>
    public static class GeoProjection
    {
        const double A = 6378137.0, F = 1 / 298.257223563;

        public static double3 ToWorld(double lat, double lon, double height, double lat0, double lon0, double k0 = 1.0)
        {
            double2 en = Forward(lat, lon - lon0, k0);
            double n0 = Forward(lat0, 0, k0).y;
            return new double3(en.x, height, en.y - n0);
        }

        public const double Lat0 = 43.1, Lon0 = 143.0;

        /// <summary>ワールド座標(m) → 緯度経度(度)。ToWorld をニュートン法で逆に解く</summary>
        public static double2 ToGeo(double3 world, double lat0 = Lat0, double lon0 = Lon0, double k0 = 1.0)
        {
            double lat = lat0 + world.z / 111132.0, lon = lon0 + world.x / (111320.0 * math.cos(math.radians(lat0)));
            for (int i = 0; i < 6; i++)
            {
                double3 p = ToWorld(lat, lon, 0, lat0, lon0, k0);
                double3 pa = ToWorld(lat + 1e-5, lon, 0, lat0, lon0, k0);
                double3 po = ToWorld(lat, lon + 1e-5, 0, lat0, lon0, k0);
                double a = (pa.x - p.x) / 1e-5, b = (po.x - p.x) / 1e-5, c = (pa.z - p.z) / 1e-5, d = (po.z - p.z) / 1e-5;
                double ex = world.x - p.x, ez = world.z - p.z, det = a * d - b * c;
                lat += (d * ex - b * ez) / det;
                lon += (-c * ex + a * ez) / det;
                if (math.abs(ex) + math.abs(ez) < 0.01) break;
            }
            return new double2(lat, lon);
        }

        static double2 Forward(double latDeg, double dLonDeg, double k0)
        {
            double n = F / (2 - F);
            double n2 = n * n, n3 = n2 * n;
            double a = A / (1 + n) * (1 + n2 / 4 + n2 * n2 / 64);
            double a1 = n / 2 - 2 * n2 / 3 + 5 * n3 / 16;
            double a2 = 13 * n2 / 48 - 3 * n3 / 5;
            double a3 = 61 * n3 / 240;
            double phi = math.radians(latDeg), lam = math.radians(dLonDeg);
            double e = 2 * math.sqrt(n) / (1 + n);
            double t = math.sinh(Atanh(math.sin(phi)) - e * Atanh(e * math.sin(phi)));
            double xi = math.atan2(t, math.cos(lam));
            double eta = Atanh(math.sin(lam) / math.sqrt(1 + t * t));
            double E = eta + a1 * math.cos(2 * xi) * math.sinh(2 * eta) + a2 * math.cos(4 * xi) * math.sinh(4 * eta) + a3 * math.cos(6 * xi) * math.sinh(6 * eta);
            double N = xi + a1 * math.sin(2 * xi) * math.cosh(2 * eta) + a2 * math.sin(4 * xi) * math.cosh(4 * eta) + a3 * math.sin(6 * xi) * math.cosh(6 * eta);
            return new double2(k0 * a * E, k0 * a * N);
        }

        static double Atanh(double x) => 0.5 * math.log((1 + x) / (1 - x));
    }
}
