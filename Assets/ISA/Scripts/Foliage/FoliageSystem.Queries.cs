using System;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace Foliage
{
    /// <summary>
    /// FoliageSystem の、問い合わせ(草の本数、木・置いた物を探す)
    /// </summary>
    public partial class FoliageSystem
    {
        // ================================================================
        // 問い合わせ
        // ================================================================

        /// <summary>球の中にある草(読み込んでいる区画のもの)の本数を数える。ボットの「草に隠れているか」などに使う</summary>
        public int CountDetails(Vector3 center, float radius)
        {
            int n = 0;
            float r2 = radius * radius;
            foreach (Chunk c in EnumerateChunks(FoliageSourceKind.Detail))
            {
                if (!c.primaryGroup || !SphereTouchesBox(center, radius, c.boundsMin, c.boundsMax)) continue;
                for (int i = 0; i < c.lodRefs.Length; i++)
                    if (math.distancesq(c.lodRefs[i].xyz, (float3)center) <= r2) n++;
            }
            return n;
        }

        /// <summary>線分(目から目標まで、など)から radius 以内にある草の本数を数える(間引きは関係なく、全部)</summary>
        public int CountDetailsNearSegment(Vector3 a, Vector3 b, float radius)
        {
            return CountDetailsNearSegmentInternal(a, b, radius, false, default);
        }

        /// <summary>
        /// 線分から radius 以内にある草のうち、viewerPosition から見て描かれている(間引かれていない)本数を数える。
        /// プレイヤーの画面に映る草と、同じルール(同じ乱数・同じ式)で数える。ボットの視界にも使える。
        /// </summary>
        public int CountVisibleDetailsNearSegment(Vector3 a, Vector3 b, float radius, Vector3 viewerPosition)
        {
            return CountDetailsNearSegmentInternal(a, b, radius, true, viewerPosition);
        }

        private int CountDetailsNearSegmentInternal(Vector3 a, Vector3 b, float radius, bool applyDensity, Vector3 viewer)
        {
            int n = 0;
            float r2 = radius * radius;
            Vector3 min = Vector3.Min(a, b) - Vector3.one * radius, max = Vector3.Max(a, b) + Vector3.one * radius;
            float3 fa = a, ab = b - a;
            float len2 = math.max(math.lengthsq(ab), 1e-6f);

            DensitySettings density = Density;
            applyDensity &= density.Enabled;
            float3 eye = viewer;

            foreach (Chunk c in EnumerateChunks(FoliageSourceKind.Detail))
            {
                if (!c.primaryGroup || !BoxesOverlap(min, max, c.boundsMin, c.boundsMax)) continue;
                bool thin = applyDensity && MakeProtoData(c.proto).rangeDensity;
                for (int i = 0; i < c.lodRefs.Length; i++)
                {
                    float4 lr = c.lodRefs[i];
                    float3 p = lr.xyz;
                    float t = math.saturate(math.dot(p - fa, ab) / len2);
                    if (math.distancesq(fa + ab * t, p) > r2) continue;
                    if (thin)
                    {
                        // 選別のジョブと同じルール。ディザで消えかけのもの(帯の後ろ半分)は、描かれていないと数える
                        FoliageCull.InstanceRandom(p, out float _, out float r2nd);
                        float keep = density.Keep(math.distance(p, eye));
                        if (r2nd >= keep - density.FadeWidth(keep) * 0.5f) continue;
                    }
                    n++;
                }
            }
            return n;
        }

        /// <summary>球の中にある木・置いたプレハブなどを探す(根元の位置で判定)</summary>
        public void FindInstances(Vector3 center, float radius, List<FoliageInstanceInfo> results, FoliageSourceKind kinds = FoliageSourceKind.Tree | FoliageSourceKind.Instance)
        {
            float r2 = radius * radius;
            foreach (Chunk c in EnumerateChunks(kinds))
            {
                if (!c.primaryGroup || !SphereTouchesBox(center, radius, c.boundsMin, c.boundsMax)) continue;
                for (int i = 0; i < c.lodRefs.Length; i++)
                {
                    float3 p = c.lodRefs[i].xyz;
                    if (math.distancesq(p, (float3)center) > r2) continue;
                    results.Add(new FoliageInstanceInfo { prototype = c.proto.template, position = p, kind = c.kind });
                }
            }
        }

        private IEnumerable<Chunk> EnumerateChunks(FoliageSourceKind kinds)
        {
            foreach (TerrainEntry e in entries)
            {
                if ((kinds & FoliageSourceKind.Tree) != 0) foreach (Chunk c in e.treeChunks) yield return c;
                if ((kinds & FoliageSourceKind.Detail) != 0) foreach (Patch p in e.patches.Values) foreach (Chunk c in p.chunks) yield return c;
            }
            if ((kinds & FoliageSourceKind.Instance) != 0) foreach (Chunk c in instanceChunks) yield return c;
        }

        private static bool SphereTouchesBox(Vector3 c, float r, Vector3 min, Vector3 max)
        {
            Vector3 p = Vector3.Max(min, Vector3.Min(c, max));
            return (p - c).sqrMagnitude <= r * r;
        }

        private static bool BoxesOverlap(Vector3 aMin, Vector3 aMax, Vector3 bMin, Vector3 bMax)
        {
            return aMin.x <= bMax.x && aMax.x >= bMin.x && aMin.y <= bMax.y && aMax.y >= bMin.y && aMin.z <= bMax.z && aMax.z >= bMin.z;
        }
    }
}
