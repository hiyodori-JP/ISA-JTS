using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace Foliage
{
    /// <summary>
    /// Terrain の草の位置(ComputeDetailInstanceTransforms の結果)から、根元の行列を作る(並列、Burst)。
    /// Align To Ground が 0 より大きければ、地形の傾き(高さのデータから計算)に合わせて傾ける。
    /// </summary>
    [BurstCompile]
    internal struct DetailRootsJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<DetailInstanceTransform> items;
        public float3 origin;            // Terrain の位置
        public float alignToGround;      // 0 = まっすぐ立つ、1 = 地面の傾きどおり
        [ReadOnly] public NativeArray<float> heights;   // 高さ(0〜1)。[z × 解像度 + x]
        public int heightRes;
        public float3 heightScale;       // 1 マスの大きさ(x, z)と、高さの倍率(y)
        [WriteOnly] public NativeArray<float4x4> roots;

        public void Execute(int i)
        {
            DetailInstanceTransform d = items[i];
            float3 local = new float3(d.posX, d.posY, d.posZ);
            quaternion rot = quaternion.RotateY(d.rotationY);
            if (alignToGround > 0f && heights.Length > 0)
            {
                float3 n = SampleNormal(local.x / heightScale.x, local.z / heightScale.z);
                float3 up = new float3(0f, 1f, 0f);
                float3 target = math.normalizesafe(math.lerp(up, n, math.saturate(alignToGround)), up);
                rot = math.mul(FromTo(up, target), rot);
            }
            roots[i] = float4x4.TRS(origin + local, rot, new float3(d.scaleXZ, d.scaleY, d.scaleXZ));
        }

        private float Height(int x, int z)
        {
            x = math.clamp(x, 0, heightRes - 1);
            z = math.clamp(z, 0, heightRes - 1);
            return heights[z * heightRes + x] * heightScale.y;
        }

        private float3 SampleNormal(float fx, float fz)
        {
            int x = (int)math.round(fx), z = (int)math.round(fz);
            float dx = (Height(x + 1, z) - Height(x - 1, z)) / (2f * heightScale.x);
            float dz = (Height(x, z + 1) - Height(x, z - 1)) / (2f * heightScale.z);
            return math.normalize(new float3(-dx, 1f, -dz));
        }

        private static quaternion FromTo(float3 from, float3 to)
        {
            float3 axis = math.cross(from, to);
            float len = math.length(axis);
            if (len < 1e-5f) return quaternion.identity;
            float angle = math.acos(math.clamp(math.dot(from, to), -1f, 1f));
            return quaternion.AxisAngle(axis / len, angle);
        }
    }

    /// <summary>
    /// 根元の行列から、GPU に送る行列(正・逆)と、選別に使う球・LOD の基準点を作る(並列、Burst)。
    /// 一つの「行列のまとまり」ぶん。
    /// </summary>
    [BurstCompile]
    internal struct BuildChunkJob : IJobParallelFor
    {
        public const int HeaderFloats = 16;      // 先頭 64 バイトは 0
        public const int FloatsPerMatrix = 12;   // 3x4

        [ReadOnly] public NativeArray<float4x4> roots;
        public int start;                 // roots の中の、この Chunk の最初の位置
        public int count;
        public float4x4 groupLocal;       // 根元から部品まで
        public float3 groupCenter;        // 根元から見た、部品の箱の中心
        public float groupRadius;
        public float3 lodRefLocal;
        public float lodSize;

        [NativeDisableParallelForRestriction] public NativeArray<float> upload;
        [WriteOnly] public NativeArray<float4> spheres;
        [WriteOnly] public NativeArray<float4> lodRefs;

        public void Execute(int i)
        {
            float4x4 root = roots[start + i];
            float4x4 m = math.mul(root, groupLocal);
            Pack(HeaderFloats + i * FloatsPerMatrix, m);
            Pack(HeaderFloats + (count + i) * FloatsPerMatrix, math.inverse(m));

            float scale = math.max(math.length(root.c0.xyz), math.max(math.length(root.c1.xyz), math.length(root.c2.xyz)));
            float3 c = math.transform(root, groupCenter);
            spheres[i] = new float4(c, groupRadius * scale);
            lodRefs[i] = new float4(math.transform(root, lodRefLocal), lodSize * scale);
        }

        private void Pack(int o, float4x4 m)
        {
            upload[o + 0] = m.c0.x; upload[o + 1] = m.c0.y; upload[o + 2] = m.c0.z;
            upload[o + 3] = m.c1.x; upload[o + 4] = m.c1.y; upload[o + 5] = m.c1.z;
            upload[o + 6] = m.c2.x; upload[o + 7] = m.c2.y; upload[o + 8] = m.c2.z;
            upload[o + 9] = m.c3.x; upload[o + 10] = m.c3.y; upload[o + 11] = m.c3.z;
        }
    }
}
