using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Foliage
{
    /// <summary>地形の陰の判定に使う、地図の大きさ(選別のジョブへ渡す)</summary>
    internal struct HorizonParams
    {
        public bool enabled;
        public float2 origin;      // 地図の左下(ワールドの x, z)
        public float cellSize;
        public float invCellSize;
        public int width, height;
        public float margin;       // 地形が線より、これ(m)以上高いときだけ「隠れている」とする
    }

    /// <summary>
    /// 地形の陰(丘・尾根の向こう)に隠れた物を描かないための、地形の高さの地図。
    /// マスごとに、そのマスと周りのマスの地形の「いちばん低い高さ」を持つ(低めに見積もるので、見えている物を消すことはない)。
    /// 目(カメラ)から物までの線を、マスの大きさの間隔でたどり、途中の地形が線より高ければ、隠れている。
    /// </summary>
    internal sealed class HorizonMap : IDisposable
    {
        public NativeArray<float> heights;   // [z × width + x]。地形の無いマスは float.MinValue(何も隠さない)
        public HorizonParams param;

        public bool IsCreated => heights.IsCreated;

        public void Dispose()
        {
            if (heights.IsCreated) heights.Dispose();
        }

        /// <summary>Terrain の高さから、地図を作る。cellSize = マスの大きさ(m)。マスが多すぎるときは、大きくする</summary>
        public static HorizonMap Build(List<Terrain> terrains, float cellSize, float margin)
        {
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            foreach (Terrain t in terrains)
            {
                if (t == null || t.terrainData == null) continue;
                Vector3 p = t.GetPosition(), s = t.terrainData.size;
                minX = Mathf.Min(minX, p.x); minZ = Mathf.Min(minZ, p.z);
                maxX = Mathf.Max(maxX, p.x + s.x); maxZ = Mathf.Max(maxZ, p.z + s.z);
            }
            if (minX > maxX) return null;

            float cell = Mathf.Max(cellSize, 0.5f);
            const int MaxCells = 4 * 1024 * 1024;
            while (Mathf.CeilToInt((maxX - minX) / cell + 1) * (long)Mathf.CeilToInt((maxZ - minZ) / cell + 1) > MaxCells) cell *= 2f;
            int w = Mathf.CeilToInt((maxX - minX) / cell) + 1;
            int h = Mathf.CeilToInt((maxZ - minZ) / cell) + 1;
            var raw = new float[w * h];
            for (int i = 0; i < raw.Length; i++) raw[i] = float.MaxValue;   // まだ地形が無い

            // 地形の高さの点を、マスに入れて、いちばん低い高さを残す(縦を少しずつ読む: 大きな地形でも、作業用のメモリを抑える)
            foreach (Terrain t in terrains)
            {
                if (t == null || t.terrainData == null) continue;
                TerrainData td = t.terrainData;
                int res = td.heightmapResolution;
                Vector3 pos = t.GetPosition(), scale = td.heightmapScale;
                const int Rows = 128;
                for (int z0 = 0; z0 < res; z0 += Rows)
                {
                    int rows = Mathf.Min(Rows, res - z0);
                    float[,] hs = td.GetHeights(0, z0, res, rows);
                    for (int dz = 0; dz < rows; dz++)
                    {
                        float wz = pos.z + (z0 + dz) * scale.z;
                        int cz = Mathf.Clamp((int)((wz - minZ) / cell), 0, h - 1);
                        int row = cz * w;
                        for (int x = 0; x < res; x++)
                        {
                            float wx = pos.x + x * scale.x;
                            int cx = Mathf.Clamp((int)((wx - minX) / cell), 0, w - 1);
                            float wy = pos.y + hs[dz, x] * scale.y;
                            if (wy < raw[row + cx]) raw[row + cx] = wy;
                        }
                    }
                }
            }

            // 周りの 8 マスとも比べて、低いほうを使う(マスの境目をまたぐ斜面の、いちばん低い所まで含める)。
            // 地形の無いマスは、何も隠さない
            var map = new HorizonMap();
            map.heights = new NativeArray<float>(w * h, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            for (int z = 0; z < h; z++)
            {
                for (int x = 0; x < w; x++)
                {
                    float v = raw[z * w + x];
                    if (v == float.MaxValue) { map.heights[z * w + x] = float.MinValue; continue; }
                    for (int nz = Mathf.Max(0, z - 1); nz <= Mathf.Min(h - 1, z + 1); nz++)
                        for (int nx = Mathf.Max(0, x - 1); nx <= Mathf.Min(w - 1, x + 1); nx++)
                            v = Mathf.Min(v, raw[nz * w + nx]);
                    map.heights[z * w + x] = v;
                }
            }
            map.param = new HorizonParams
            {
                enabled = true,
                origin = new float2(minX, minZ),
                cellSize = cell,
                invCellSize = 1f / cell,
                width = w,
                height = h,
                margin = margin,
            };
            return map;
        }
    }

    internal static class Horizon
    {
        public const int MaxSteps = 192;

        /// <summary>
        /// eye から target までの線が、地形に遮られているか。線を、マスの大きさの間隔(遠いときは、もっと粗く)でたどる。
        /// 目と目標のそれぞれ 1.5 マスの中は調べない(目の足元・目標の足元の地形で、隠れたことにしない)
        /// </summary>
        public static bool Occluded(in NativeArray<float> heights, in HorizonParams h, float3 eye, float3 target)
        {
            float2 d = target.xz - eye.xz;
            float len = math.length(d);
            if (len < h.cellSize * 4f) return false;
            int steps = (int)math.min(math.ceil(len * h.invCellSize), MaxSteps);
            float skip = h.cellSize * 1.5f / len;
            for (int i = 1; i < steps; i++)
            {
                float t = i / (float)steps;
                if (t < skip || t > 1f - skip) continue;
                float2 p = eye.xz + d * t;
                int cx = (int)math.floor((p.x - h.origin.x) * h.invCellSize);
                int cz = (int)math.floor((p.y - h.origin.y) * h.invCellSize);
                if (cx < 0 || cz < 0 || cx >= h.width || cz >= h.height) continue;
                float ground = heights[cz * h.width + cx];
                if (ground > math.lerp(eye.y, target.y, t) + h.margin) return true;
            }
            return false;
        }

        /// <summary>箱(区画)の上の面の四隅と真ん中(5 点)のうち、地形の陰に隠れている点の数</summary>
        public static int BoxHiddenPoints(in NativeArray<float> heights, in HorizonParams h, float3 eye, float3 min, float3 max)
        {
            if (eye.x >= min.x && eye.x <= max.x && eye.z >= min.z && eye.z <= max.z) return 0;   // 箱の真上・真下・中にいる
            float y = max.y + h.margin;
            int hidden = 0;
            if (Occluded(heights, h, eye, new float3((min.x + max.x) * 0.5f, y, (min.z + max.z) * 0.5f))) hidden++;
            if (Occluded(heights, h, eye, new float3(min.x, y, min.z))) hidden++;
            if (Occluded(heights, h, eye, new float3(max.x, y, min.z))) hidden++;
            if (Occluded(heights, h, eye, new float3(min.x, y, max.z))) hidden++;
            if (Occluded(heights, h, eye, new float3(max.x, y, max.z))) hidden++;
            return hidden;
        }
    }
}
