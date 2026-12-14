using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// GunshotAcoustics の、周りの様子(こだま・スラップバック・囲まれ具合・部屋の広さ)の計算
/// </summary>
public partial class GunshotAcoustics
{
    // ================================================================
    // 周りの様子(こだま・スラップバック・囲まれ具合)の計算
    // ================================================================

    /// <summary>周りの様子(使い回しがあれば、それ。線の数の上限を超えるときは null)</summary>
    private Surroundings GetSurroundings(Vector3 shot, Vector3 ear)
    {
        float now = Time.time;
        long key = CacheKey(shot, ear);
        if (echoCacheTime > 0f && echoCache.TryGetValue(key, out Surroundings cached) && now - cached.time <= echoCacheTime)
        {
            dbgEchoFromCache = true;
            return cached;
        }
        dbgEchoFromCache = false;

        if (rayFrame == Time.frameCount && raysThisFrame + rayCount * 2 + 1 > rayBudgetPerFrame) return null;   // このフレームは、もう線を飛ばさない

        // 古い使い回しを捨てる
        expiredKeys.Clear();
        foreach (KeyValuePair<long, Surroundings> kv in echoCache)
            if (now - kv.Value.time > echoCacheTime) expiredKeys.Add(kv.Key);
        foreach (long k in expiredKeys) echoCache.Remove(k);

        var entry = new Surroundings { time = now };
        Scan(shot, ear, entry);
        if (echoCacheTime > 0f) echoCache[key] = entry;
        return entry;
    }

    /// <summary>撃った位置と耳の位置を、2m の升目にまとめた鍵(同じ升目なら、同じこだまを使い回す)</summary>
    private static long CacheKey(Vector3 shot, Vector3 ear)
    {
        unchecked
        {
            long h = 17;
            h = h * 31 + Mathf.FloorToInt(shot.x * 0.5f);
            h = h * 31 + Mathf.FloorToInt(shot.y * 0.5f);
            h = h * 31 + Mathf.FloorToInt(shot.z * 0.5f);
            h = h * 31 + Mathf.FloorToInt(ear.x * 0.5f);
            h = h * 31 + Mathf.FloorToInt(ear.y * 0.5f);
            h = h * 31 + Mathf.FloorToInt(ear.z * 0.5f);
            return h;
        }
    }

    /// <summary>
    /// 周りへ線を飛ばし、反射する面を探す。
    ///  ・Min Distance より遠い面 → こだま(大きいものから Max Echoes 個)
    ///  ・それより近い面 → スラップバック(大きいものから Max Slapbacks 個)
    ///  ・Space Radius より近い面の数と近さ、真上の屋根 → 囲まれ具合
    /// 結果は遅れの順
    /// </summary>
    private void Scan(Vector3 shot, Vector3 ear, Surroundings entry)
    {
        candidates.Clear();
        slapCandidates.Clear();
        float c = Mathf.Max(speedOfSound, 1f);
        float closed = 0f;
        float sizeSum = 0f;
        int sizeCount = 0;
        int rays = 0;
        for (int level = 0; level < 2; level++)
        {
            float elev = level == 0 ? rayElevations.x : rayElevations.y;
            for (int i = 0; i < rayCount; i++)
            {
                float yaw = (i + level * 0.5f) * 360f / rayCount;   // 二段目は、半分ずらす
                Vector3 dir = Quaternion.Euler(-elev, yaw, 0f) * Vector3.forward;
                rays++;
                CountRays(1);
                if (!FirstReflector(shot, dir, out RaycastHit hit)) continue;
                if (hit.normal.y > maxSurfaceUp) continue;   // 平らな地面

                // 近くに壁・建物があるほど、囲まれている(近いほど強く数える)。地形の斜面と木は、屋外の響きなので数えない
                if (hit.distance <= spaceRadius && !(spaceIgnoresTerrain && hit.collider is TerrainCollider))
                {
                    closed += 1f - 0.5f * hit.distance / Mathf.Max(spaceRadius, 0.01f);
                    sizeSum += hit.distance;   // 部屋の広さ(壁までの平均の距離)
                    sizeCount++;
                }

                float back = Vector3.Distance(hit.point, ear);
                float path = hit.distance + back;
                // 面が音の来た方を向いているほど、強く返る
                float facing = Mathf.Sqrt(Mathf.Clamp01(Vector3.Dot(hit.normal, -dir)));
                if (hit.distance < minDistance)
                {
                    float sv = slapReflectivity * facing * DistanceGain(path);
                    if (sv > 0.003f) slapCandidates.Add(new Echo { point = hit.point, delay = path / c, volume = sv, pathLength = path });
                    continue;
                }
                float vol = reflectivity * facing * DistanceGain(path);
                if (vol <= 0.003f) continue;
                candidates.Add(new Echo { point = hit.point, delay = path / c, volume = vol, pathLength = path });
            }
        }

        // 真上に屋根・天井があれば、屋根の下(囲まれている)
        CountRays(1);
        bool roofed = FirstReflector(shot, Vector3.up, out RaycastHit roof) && roof.distance <= roofHeight
                      && !(spaceIgnoresTerrain && roof.collider is TerrainCollider);
        float enclosure = rays > 0 ? closed / rays : 0f;
        if (roofed)
        {
            enclosure = 0.5f + 0.5f * enclosure;
            sizeSum += roof.distance;
            sizeCount++;
        }
        entry.enclosure = Mathf.Clamp01(enclosure);
        entry.roomSize = sizeCount > 0 ? sizeSum / sizeCount : spaceRadius;

        SelectReflections(candidates, maxEchoes, mergeWindow, ear, entry.echoes);
        SelectReflections(slapCandidates, maxSlapbacks, 0.005f, ear, entry.slaps);
    }

    /// <summary>大きいものから limit 個を選ぶ(遅れの近いものは一つにまとめる)。反射する点と耳の間が遮られていないかも調べる。結果は遅れの順</summary>
    private void SelectReflections(List<Echo> found, int limit, float window, Vector3 ear, List<Echo> result)
    {
        found.Sort((a, b) => b.volume.CompareTo(a.volume));
        foreach (Echo c in found)
        {
            if (result.Count >= limit) break;
            bool merged = false;
            for (int k = 0; k < result.Count; k++)
            {
                if (Mathf.Abs(result[k].delay - c.delay) > window) continue;
                Echo f = result[k];
                f.volume = Mathf.Min(1f, f.volume + c.volume * 0.5f);   // 同じ頃に返る音は、一つの大きな反射になる
                result[k] = f;
                merged = true;
                break;
            }
            if (!merged) result.Add(c);
        }

        // 反射する点から耳まで、遮られていないか(選んだものだけ調べる)
        for (int k = 0; k < result.Count; k++)
        {
            Echo e = result[k];
            Vector3 toEar = ear - e.point;
            float back = toEar.magnitude;
            Vector3 start = e.point + toEar / Mathf.Max(back, 0.001f) * 0.3f;   // 反射した面そのものに当たらないよう、少し離す
            e.occluded = IsBlocked(start, ear, Mathf.Max(back - 0.3f, 0f), 0.2f, 1f);
            result[k] = e;
        }
        result.Sort((a, b) => a.delay.CompareTo(b.delay));
    }

    private readonly RaycastHit[] echoHits = new RaycastHit[16];

    /// <summary>
    /// 線が、最初に当たる「はね返す物」。撃った人の体(Self Ignore Radius 以内)と、動く物(弾・薬莢)は飛ばす。
    /// それより近くに本当の壁があれば、その壁で決まる(壁の向こうのこだまは鳴らさない)。
    /// </summary>
    private bool FirstReflector(Vector3 origin, Vector3 dir, out RaycastHit best)
    {
        best = default;
        int n = Physics.RaycastNonAlloc(origin, dir, echoHits, maxDistance, reflectorMask, QueryTriggerInteraction.Ignore);
        float bestDist = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = echoHits[i];
            if (h.distance < selfIgnoreRadius) continue;
            if (IsMovingObject(h.collider)) continue;
            if (h.distance < bestDist) { bestDist = h.distance; best = h; }
        }
        return bestDist < float.MaxValue;
    }
}
