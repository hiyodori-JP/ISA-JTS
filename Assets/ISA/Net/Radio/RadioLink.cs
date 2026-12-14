using ISA.World;
using Unity.Mathematics;

namespace ISA.Net
{
    /// <summary>
    /// 電波が届くか。距離(出力で決まる)、地平線(地球の丸み)、地形の見通しで 0〜1 の受信の良さを出す。サーバーで使う
    /// </summary>
    public static class RadioLink
    {
        public struct Result { public float quality, clearance; public double distance, horizon; }

        /// <summary>届く距離(m)。携帯無線機は出力が小さい</summary>
        public static double Range(RadioKind a, RadioKind b)
        {
            if (a == RadioKind.Aircraft && b == RadioKind.Aircraft) return 450_000;
            if (a == RadioKind.Aircraft || b == RadioKind.Aircraft) return 90_000;
            return 15_000;
        }

        static float Smooth(double lo, double hi, double x)
        {
            double t = math.saturate((x - lo) / (hi - lo));
            return (float)(t * t * (3 - 2 * t));
        }

        public static Result Quality(double3 a, RadioKind ka, double3 b, RadioKind kb, int khz)
        {
            a.y += ka == RadioKind.Handheld ? 1.8 : 1.0;
            b.y += kb == RadioKind.Handheld ? 1.8 : 1.0;
            var r = new Result { distance = math.distance(a, b), clearance = float.MaxValue };
            double range = Range(ka, kb);
            float q = 1f - Smooth(range * 0.55, range, r.distance);
            r.horizon = TerrainProfile.Horizon(a.y, b.y);
            q *= 1f - Smooth(r.horizon * 0.92, r.horizon * 1.02, r.distance);
            if (q <= 0f) { r.quality = 0f; return r; }

            double step = math.clamp(r.distance / 200.0, 60.0, 400.0);
            r.clearance = TerrainProfile.Clearance(a, b, step, 150.0);
            float soft = RadioBand.LowBand(khz) ? 400f : 180f;
            float terrain = r.clearance == float.MaxValue ? 1f : Smooth(-soft, 25.0, r.clearance);
            if (r.distance < 3000) terrain = math.max(terrain, 0.75f * (float)(1.0 - r.distance / 3000.0));   // 近ければ回り込む
            r.quality = math.saturate(q * terrain);
            return r;
        }
    }
}
