using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Foliage
{
    /// <summary>描く種類(プレハブ)ごとの、選別に使う値</summary>
    internal unsafe struct ProtoData
    {
        public const int MaxLods = 8;

        public int lodCount;                 // 1 以上
        public bool hasLodGroup;
        public fixed float lodFactor[MaxLods];   // LOD i の境目の距離 = 大きさ × lodFactor[i](= 1 ÷ 画面の高さ)
        public fixed float fadeFactor[MaxLods];  // LOD i のフェードが始まる距離 = 大きさ × fadeFactor[i]
        public float maxDistSq;              // 描く距離の上限(2 乗)
        public float maxShadowDistSq;        // 影を落とす距離の上限(2 乗)
        public int minShadowLod;             // 影に使う、いちばん細かい LOD
        public int maxShadowCascades;        // 太陽の影を、近いほうから何段目まで落とすか(0 なら全部)
        public bool rangeDensity;            // 遠くで間引く対象か
        public bool smallMeshCulling;        // 画面で小さすぎるときに消す対象か
        public bool selfFading;              // マテリアルが距離で自分で消える(描く距離の端のディザは要らない)
    }

    /// <summary>
    /// 選別の単位(区画)。一つの種類の、一つの行列のまとまり(部品の位置が同じもの)の、まとまったインスタンス。
    /// </summary>
    internal unsafe struct ChunkData
    {
        public float4* spheres;     // インスタンスごとの、境界の球(xyz = 中心(ワールド)、w = 半径)
        public float4* lodRefs;     // インスタンスごとの、LOD の基準点(xyz、ワールド)と大きさ(w)
        public int count;
        public int instanceStart;   // 全体の通し番号の、最初の番号
        public int bucketStart;     // 数える箱の、最初の位置(この区画の箱の数 = LOD の数 × 128)
        public int protoIndex;
        public float3 boundsMin;
        public float3 boundsMax;
        public float maxDistSq;         // この区画の描く距離の上限(2 乗。Terrain の距離など)
        public float maxShadowDistSq;   // この区画の影の距離の上限(2 乗)
        public byte kind;               // 出どころ(FoliageSourceKind)。草・木の影の距離を、選別のときに決めるため
        public int drawStart;       // DrawItem の位置
        public int drawCount;
        public BatchID batchID;
    }

    /// <summary>一つの部品の、一つのサブメッシュを、どう描くか</summary>
    internal struct DrawItem
    {
        public BatchMeshID meshID;
        public BatchMaterialID materialID;
        public ushort submeshIndex;
        public byte lod;
        public byte layer;
        public ShadowCastingMode shadowCasting;
        public bool receiveShadows;
        public bool motion;          // 風などで頂点が動く(モーションベクトルのパスで描く)
        public uint renderingLayerMask;
    }

    /// <summary>一つの視点(カメラ・影)の、選別の条件</summary>
    internal struct ViewParams
    {
        public float3 cameraPosition;
        public float lodMetric;          // 実際の距離に掛けると、LOD を選ぶための距離になる(視野角と LOD Bias)。正射影では、その値そのものが距離
        public bool isOrtho;
        public bool shadowView;
        public bool directionalShadow;   // 太陽(平行光源)の影。段 = カスケード(近い順)
        public bool anySplitMode;
        public bool crossFade;
        public float randomizeTransition;
        public float minScreenSize;
        public DensitySettings density;
        public float detailShadowDistSq; // 草の影の距離(2 乗)。0 なら上限なし
        public float treeShadowDistSq;   // 木の影の距離(2 乗)。0 なら上限なし
        public int globalMinShadowLod;
        public int globalMaxShadowCascades;   // 0 なら上限なし
        public float motionDistSq;       // 0 ならモーションベクトルを描かない
        public int forceLod;             // 0 以上なら、その LOD だけを描く(確認用)
        public float edgeFadeBand;       // 描く距離の端で、ディザで薄くして消す幅(描く距離に対する割合)。0 ならパッと消える
        public HorizonParams horizon;    // 地形の陰の判定(カメラの視点だけ)
        public uint cullingLayerMask;
        public ushort allSplitsMask;
    }

    /// <summary>遠くの草の間引き方(距離で決める。選別のジョブと、問い合わせで同じものを使う)</summary>
    public struct DensitySettings
    {
        public float far;            // いちばん間引いたときに残す割合。1 なら間引かない
        public float start, end;     // 間引き始める距離 / いちばん間引く距離(m)
        public float falloff;
        public float fadeBand;

        public bool Enabled => far < 1f;

        /// <summary>
        /// ディザで薄くする幅。間引きが始まっていない(keep = 1)ところでは 0 にする
        /// (0 にしないと、乱数が 1 に近い草が、近くでも薄くなって透けて見える)。間引きが進むにつれて、Fade Band まで広がる
        /// </summary>
        public float FadeWidth(float keep)
        {
            if (fadeBand <= 0f) return 0f;
            return fadeBand * math.saturate((1f - keep) / fadeBand);
        }

        /// <summary>残す割合(0〜1)。distance = カメラからの距離(m)</summary>
        public float Keep(float distance)
        {
            float t = math.saturate((distance - start) / math.max(end - start, 0.001f));
            return math.lerp(1f, far, math.pow(t, math.max(falloff, 0.01f)));
        }
    }

    internal static class FoliageCull
    {
        /// <summary>1本ごとの乱数(根元の位置から作る。選別と問い合わせで同じ値になる)</summary>
        public static void InstanceRandom(float3 rootPosition, out float r1, out float r2)
        {
            uint h = math.hash(rootPosition);
            r1 = (h & 0xFFFF) * (1f / 65536f);
            r2 = (h >> 16) * (1f / 65536f);
        }

        public const int MaxSplitBits = 6;
        public const int MaskCount = 1 << MaxSplitBits;        // 64
        public const int BucketsPerLod = MaskCount * 2;         // フェードなし・ありの 2 つ
        public const uint NoLod = 15;
        public const float MinFade = 1f / 127f;

        // 1本ぶんの結果(uint 1つ):
        //   0-5 段のマスク / 6-9 LOD A / 10 A がフェード中 / 11-18 A のフェードの値 / 19-22 LOD B(15 = なし)/ 23-30 B のフェードの値
        public static uint Encode(int mask, int lodA, bool fadeA, uint packedA, uint lodB, uint packedB)
        {
            return (uint)mask | ((uint)lodA << 6) | ((fadeA ? 1u : 0u) << 10) | (packedA << 11) | (lodB << 19) | (packedB << 23);
        }

        // -1〜1 → 0〜254(127 が 0)。0 を避ける(GPU Resident Drawer と同じ)
        public static uint PackFade(float percent)
        {
            uint packed = (uint)((1.0f + percent) * 127.0f + 0.5f);
            return percent < 0f ? math.clamp(packed, 0u, 126u) : math.clamp(packed, 128u, 254u);
        }

        public static bool SphereVisible(NativeArray<Plane> planes, int offset, int count, float3 c, float r)
        {
            for (int p = 0; p < count; p++)
            {
                Plane pl = planes[offset + p];
                float3 n = pl.normal;
                if (math.dot(n, c) + pl.distance < -r) return false;
            }
            return true;
        }

        public static bool AabbVisible(NativeArray<Plane> planes, int offset, int count, float3 center, float3 extents)
        {
            for (int p = 0; p < count; p++)
            {
                Plane pl = planes[offset + p];
                float3 n = pl.normal;
                if (math.dot(n, center) + pl.distance + math.dot(math.abs(n), extents) < 0f) return false;
            }
            return true;
        }
    }

    /// <summary>
    /// 1段目: 区画ごとに(並列で)、草1本ずつ、見えるか・どの影の段か・どの LOD か・フェードの値を決めて、箱ごとに数える。
    /// </summary>
    [BurstCompile]
    internal unsafe struct CullChunksJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<ChunkData> chunks;
        [ReadOnly] public NativeArray<ProtoData> protos;
        [ReadOnly] public NativeArray<Plane> planes;
        [ReadOnly] public NativeArray<CullingSplit> splits;
        [ReadOnly] public NativeArray<float> horizonHeights;   // 地形の陰の判定に使う、地形の高さの地図(HorizonMap)
        public ViewParams view;

        [NativeDisableParallelForRestriction] public NativeArray<uint> entries;
        [NativeDisableParallelForRestriction] public NativeArray<int> counts;
        public NativeArray<int> occluded;   // 区画ごと: 地形の陰に隠れた(1)/ その区画の中で、陰に隠れた本数(木・置いた物)

        public void Execute(int c)
        {
            occluded[c] = 0;
            ChunkData ch = chunks[c];
            if (ch.count == 0) return;
            ProtoData p = protos[ch.protoIndex];

            float maxD2 = view.shadowView ? math.min(ch.maxShadowDistSq, p.maxShadowDistSq) : math.min(ch.maxDistSq, p.maxDistSq);
            if (view.shadowView)
            {
                float kindCap = ch.kind == (byte)FoliageSourceKind.Detail ? view.detailShadowDistSq
                              : ch.kind == (byte)FoliageSourceKind.Tree ? view.treeShadowDistSq : 0f;
                if (kindCap > 0f) maxD2 = math.min(maxD2, kindCap);
            }
            if (maxD2 <= 0f) return;

            float3 cam = view.cameraPosition;
            if (math.distancesq(math.clamp(cam, ch.boundsMin, ch.boundsMax), cam) > maxD2) return;

            float3 center = (ch.boundsMin + ch.boundsMax) * 0.5f;
            float3 extents = (ch.boundsMax - ch.boundsMin) * 0.5f;
            int splitCount = splits.Length;
            // 太陽の影: 近いほうから決めた段までだけ(遠い段の小さな影を省く)
            if (view.shadowView && view.directionalShadow)
            {
                int cap = p.maxShadowCascades > 0 ? p.maxShadowCascades : view.globalMaxShadowCascades;
                if (p.maxShadowCascades > 0 && view.globalMaxShadowCascades > 0) cap = math.min(p.maxShadowCascades, view.globalMaxShadowCascades);
                if (cap > 0) splitCount = math.min(splitCount, cap);
            }
            int chunkMask = 0;
            for (int s = 0; s < splitCount; s++)
            {
                CullingSplit sp = splits[s];
                if (FoliageCull.AabbVisible(planes, sp.cullingPlaneOffset, sp.cullingPlaneCount, center, extents))
                    chunkMask |= 1 << math.min(s, 31);
            }
            if (chunkMask == 0) return;

            // 地形の陰: 区画の上の面が、丘や尾根の向こうに全部隠れていれば、区画ごと描かない(カメラの視点だけ。影は、陰の物も地面に落ちるので描く)
            bool horizon = view.horizon.enabled && !view.shadowView && !view.isOrtho;
            int hiddenPoints = horizon ? Horizon.BoxHiddenPoints(horizonHeights, view.horizon, cam, ch.boundsMin, ch.boundsMax) : 0;
            if (hiddenPoints == 5)
            {
                occluded[c] = 1;
                return;
            }
            // 区画の一部だけが陰に隠れているときは、木・置いた物を 1本ずつも調べる(区画が大きいので)。草は区画ごとだけ
            bool perInstanceHorizon = hiddenPoints > 0 && ch.kind != (byte)FoliageSourceKind.Detail;
            int occludedInstances = 0;
            float maxD = maxD2 < float.MaxValue * 0.5f ? math.sqrt(maxD2) : 0f;

            int minShadowLod = math.min(math.max(p.minShadowLod, view.globalMinShadowLod), p.lodCount - 1);
            bool density = p.rangeDensity && view.density.Enabled;
            bool small = p.smallMeshCulling && view.minScreenSize > 0f;

            for (int i = 0; i < ch.count; i++)
            {
                int outIndex = ch.instanceStart + i;
                float4 sph = ch.spheres[i];
                if (math.distancesq(sph.xyz, cam) > maxD2) { entries[outIndex] = 0; continue; }

                int m = 0;
                for (int s = 0; s < splitCount; s++)
                {
                    if ((chunkMask & (1 << math.min(s, 31))) == 0) continue;
                    CullingSplit sp = splits[s];
                    if (FoliageCull.SphereVisible(planes, sp.cullingPlaneOffset, sp.cullingPlaneCount, sph.xyz, sph.w))
                    {
                        if (view.anySplitMode) { m = 1; break; }
                        m |= 1 << s;
                    }
                }
                if (m == 0) { entries[outIndex] = 0; continue; }

                // 木・置いた物: 包む球のてっぺんが、地形の陰に隠れていれば描かない
                if (perInstanceHorizon && Horizon.Occluded(horizonHeights, view.horizon, cam, sph.xyz + new float3(0f, sph.w, 0f)))
                {
                    entries[outIndex] = 0;
                    occludedInstances++;
                    continue;
                }

                float4 lr = ch.lodRefs[i];
                float realDist = math.distance(lr.xyz, cam);
                float size = lr.w;
                FoliageCull.InstanceRandom(lr.xyz, out float r1, out float r2);
                float vis = 1f;   // 間引き・小さい物のフェード(1 = フェードなし)

                // 遠くで間引く(距離とともに、残す割合が 1 → far に下がる)
                if (density)
                {
                    float keep = view.density.Keep(realDist);
                    if (r2 >= keep) { entries[outIndex] = 0; continue; }
                    float band = view.density.FadeWidth(keep);
                    if (band > 0f && r2 > keep - band) vis = math.min(vis, (keep - r2) / band);
                }

                // 描く距離の端: パッと消えず、ディザで薄くなって消える(切れ目が輪になって見えないように、1本ずつ少しずらす)
                if (maxD > 0f && view.edgeFadeBand > 0f && !p.selfFading)
                {
                    float band = maxD * view.edgeFadeBand;
                    float edge = math.saturate((maxD - math.distance(sph.xyz, cam) - band * 0.5f * r1) / math.max(band, 0.01f));
                    vis = math.min(vis, edge);
                    if (vis <= 0f) { entries[outIndex] = 0; continue; }
                }

                // LOD を選ぶための距離(切り替えの位置を、1本ずつ少しずらす)
                // (正射影のカメラは、距離に関係なく一定)
                float pd = view.isOrtho ? view.lodMetric : realDist * view.lodMetric * (1f + (r1 * 2f - 1f) * view.randomizeTransition);

                // 画面で小さすぎるものを消す(消える手前の 10% で、フェード)
                if (small)
                {
                    float maxSmall = size / view.minScreenSize;
                    if (pd > maxSmall) { entries[outIndex] = 0; continue; }
                    float fadeStart = size / (view.minScreenSize * 1.1f);
                    if (pd > fadeStart) vis = math.min(vis, (maxSmall - pd) / math.max(maxSmall - fadeStart, 0.0001f));
                }

                int lodA = 0;
                uint lodB = FoliageCull.NoLod;
                float fadeA = 1f;
                float crossX = 0f;
                if (p.hasLodGroup)
                {
                    int lod = -1;
                    for (int l = 0; l < p.lodCount; l++)
                        if (pd <= size * p.lodFactor[l]) { lod = l; break; }
                    if (lod < 0) { entries[outIndex] = 0; continue; }   // 最後の LOD より遠い
                    lodA = lod;

                    if (view.crossFade && !view.shadowView)
                    {
                        float boundary = size * p.lodFactor[lod];
                        float fadeStart = size * p.fadeFactor[lod];
                        if (fadeStart < boundary && pd > fadeStart)
                        {
                            crossX = (boundary - pd) / (boundary - fadeStart);
                            fadeA = crossX;
                            if (lod + 1 < p.lodCount) lodB = (uint)(lod + 1);
                        }
                    }
                }

                if (view.forceLod >= 0)
                {
                    lodA = math.min(view.forceLod, p.lodCount - 1);
                    lodB = FoliageCull.NoLod;
                    fadeA = 1f;
                }

                bool flagA;
                uint packedA = 0, packedB = 0;
                if (view.shadowView)
                {
                    // 影は、フェードせず、粗い LOD で描く。消えかけのものは、半分を境に描く・描かない
                    if (vis < 0.5f) { entries[outIndex] = 0; continue; }
                    lodA = math.max(lodA, minShadowLod);
                    lodB = FoliageCull.NoLod;
                    flagA = false;
                }
                else
                {
                    if (vis < 1f)
                    {
                        // 間引き・小さい物のフェード中は、LOD のクロスフェードはしない(出ていく側だけを薄くする)
                        fadeA = math.min(fadeA, 1f) * vis;
                        lodB = FoliageCull.NoLod;
                    }
                    if (fadeA < FoliageCull.MinFade)
                    {
                        if (lodB != FoliageCull.NoLod) { lodA = (int)lodB; lodB = FoliageCull.NoLod; fadeA = 1f; }
                        else { entries[outIndex] = 0; continue; }
                    }
                    flagA = fadeA < 0.999f;
                    if (flagA) packedA = FoliageCull.PackFade(fadeA);
                    if (lodB != FoliageCull.NoLod) packedB = FoliageCull.PackFade(-crossX);
                }

                entries[outIndex] = FoliageCull.Encode(m, lodA, flagA, packedA, lodB, packedB);
                counts[ch.bucketStart + (((lodA << 1) | (flagA ? 1 : 0)) << FoliageCull.MaxSplitBits) + m]++;
                if (lodB != FoliageCull.NoLod)
                    counts[ch.bucketStart + ((((int)lodB << 1) | 1) << FoliageCull.MaxSplitBits) + m]++;
            }
            if (occludedInstances > 0) occluded[c] = -occludedInstances;   // 負の値 = 陰に隠れた本数(確認用)
        }
    }

    /// <summary>
    /// 2段目: 数えた結果から、描く命令と、見えるインスタンスの番号の並びを作って、Unity に渡す。
    /// 番号の上位 8 ビットに、フェードの値を詰める(LOD のディザ)。
    /// </summary>
    [BurstCompile]
    internal unsafe struct EmitDrawCommandsJob : IJob
    {
        [ReadOnly] public NativeArray<ChunkData> chunks;
        [ReadOnly] public NativeArray<ProtoData> protos;
        [ReadOnly] public NativeArray<DrawItem> drawItems;
        [ReadOnly] public NativeArray<uint> entries;
        [ReadOnly] public NativeArray<int> counts;
        [ReadOnly] public NativeArray<int> occluded;
        public ViewParams view;

        public NativeArray<BatchCullingOutputDrawCommands> output;
        [NativeDisableContainerSafetyRestriction] public NativeArray<int> stats;   // 確認用(作られていなければ書かない)

        private bool ItemVisible(in DrawItem d)
        {
            if ((view.cullingLayerMask & (1u << d.layer)) == 0) return false;
            if (view.shadowView) return d.shadowCasting != ShadowCastingMode.Off;
            return d.shadowCasting != ShadowCastingMode.ShadowsOnly;
        }

        public void Execute()
        {
            int chunkCount = chunks.Length;
            int totalCommands = 0, totalRanges = 0, totalVisible = 0;

            for (int c = 0; c < chunkCount; c++)
            {
                ChunkData ch = chunks[c];
                int lodCount = protos[ch.protoIndex].lodCount;
                int buckets = lodCount * FoliageCull.BucketsPerLod;
                bool any = false;
                for (int b = 0; b < buckets; b++)
                {
                    int n = counts[ch.bucketStart + b];
                    if (n == 0) continue;
                    totalVisible += n;
                    any = true;
                }
                if (!any) continue;
                for (int d = 0; d < ch.drawCount; d++)
                {
                    DrawItem item = drawItems[ch.drawStart + d];
                    if (!ItemVisible(item)) continue;
                    int itemCommands = 0;
                    int lodBase = item.lod * FoliageCull.BucketsPerLod;
                    for (int b = 0; b < FoliageCull.BucketsPerLod; b++)
                        if (counts[ch.bucketStart + lodBase + b] > 0) itemCommands++;
                    if (itemCommands == 0) continue;
                    totalCommands += itemCommands;
                    totalRanges++;
                }
            }

            var result = new BatchCullingOutputDrawCommands();
            if (stats.IsCreated)
            {
                int occludedChunks = 0, occludedInstances = 0;
                for (int c = 0; c < chunkCount; c++)
                {
                    if (occluded[c] > 0) occludedChunks++;
                    else occludedInstances -= occluded[c];
                }
                stats[0] = totalVisible;
                stats[1] = totalCommands;
                stats[2] = occludedChunks;
                stats[3] = occludedInstances;
            }
            if (totalCommands == 0) { output[0] = result; return; }

            result.drawCommands = (BatchDrawCommand*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<BatchDrawCommand>() * totalCommands, UnsafeUtility.AlignOf<BatchDrawCommand>(), Allocator.TempJob);
            result.drawRanges = (BatchDrawRange*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<BatchDrawRange>() * totalRanges, UnsafeUtility.AlignOf<BatchDrawRange>(), Allocator.TempJob);
            result.visibleInstances = (int*)UnsafeUtility.Malloc(
                sizeof(int) * math.max(totalVisible, 1), UnsafeUtility.AlignOf<int>(), Allocator.TempJob);
            result.drawCommandCount = totalCommands;
            result.drawRangeCount = totalRanges;
            result.visibleInstanceCount = totalVisible;
            result.instanceSortingPositions = null;
            result.instanceSortingPositionFloatCount = 0;

            int* offsets = stackalloc int[ProtoData.MaxLods * FoliageCull.BucketsPerLod];
            int cmd = 0, range = 0, visible = 0;
            for (int c = 0; c < chunkCount; c++)
            {
                ChunkData ch = chunks[c];
                int lodCount = protos[ch.protoIndex].lodCount;
                int buckets = lodCount * FoliageCull.BucketsPerLod;

                // 箱ごとの、見える番号の並びの位置
                int chunkVisibleStart = visible;
                for (int b = 0; b < buckets; b++)
                {
                    offsets[b] = visible;
                    visible += counts[ch.bucketStart + b];
                }
                if (visible == chunkVisibleStart) continue;

                bool motionNear = !view.shadowView && view.motionDistSq > 0f &&
                    math.distancesq(math.clamp(view.cameraPosition, ch.boundsMin, ch.boundsMax), view.cameraPosition) < view.motionDistSq;

                for (int d = 0; d < ch.drawCount; d++)
                {
                    DrawItem item = drawItems[ch.drawStart + d];
                    if (!ItemVisible(item)) continue;
                    bool motion = motionNear && item.motion;
                    int rangeStart = cmd;
                    int lodBase = item.lod * FoliageCull.BucketsPerLod;
                    for (int b = 0; b < FoliageCull.BucketsPerLod; b++)
                    {
                        int n = counts[ch.bucketStart + lodBase + b];
                        if (n == 0) continue;
                        bool fade = (b >> FoliageCull.MaxSplitBits) != 0;
                        int mask = b & (FoliageCull.MaskCount - 1);
                        var flags = BatchDrawCommandFlags.LODCrossFadeValuePacked;
                        if (fade) flags |= BatchDrawCommandFlags.LODCrossFadeKeyword;
                        if (motion) flags |= BatchDrawCommandFlags.HasMotion;
                        result.drawCommands[cmd++] = new BatchDrawCommand
                        {
                            visibleOffset = (uint)offsets[lodBase + b],
                            visibleCount = (uint)n,
                            batchID = ch.batchID,
                            materialID = item.materialID,
                            meshID = item.meshID,
                            submeshIndex = item.submeshIndex,
                            splitVisibilityMask = view.anySplitMode ? view.allSplitsMask : (ushort)mask,
                            flags = flags,
                            sortingPosition = 0,
                        };
                    }
                    if (cmd == rangeStart) continue;
                    result.drawRanges[range++] = new BatchDrawRange
                    {
                        drawCommandsBegin = (uint)rangeStart,
                        drawCommandsCount = (uint)(cmd - rangeStart),
                        filterSettings = new BatchFilterSettings
                        {
                            renderingLayerMask = item.renderingLayerMask,
                            layer = item.layer,
                            motionMode = motion ? MotionVectorGenerationMode.Object : MotionVectorGenerationMode.Camera,
                            shadowCastingMode = item.shadowCasting,
                            receiveShadows = item.receiveShadows,
                            staticShadowCaster = false,
                            allDepthSorted = false,
                        },
                    };
                }

                // 見えるインスタンスの番号を書く(フェードの値を上位 8 ビットに)
                for (int i = 0; i < ch.count; i++)
                {
                    uint e = entries[ch.instanceStart + i];
                    int m = (int)(e & 63u);
                    if (m == 0) continue;
                    int lodA = (int)((e >> 6) & 15u);
                    int flagA = (int)((e >> 10) & 1u);
                    int bA = (((lodA << 1) | flagA) << FoliageCull.MaxSplitBits) + m;
                    int valueA = flagA != 0 ? (i | (((int)((e >> 11) & 255u) - 127) << 24)) : i;
                    result.visibleInstances[offsets[bA]++] = valueA;

                    uint lodB = (e >> 19) & 15u;
                    if (lodB != FoliageCull.NoLod)
                    {
                        int bB = ((((int)lodB << 1) | 1) << FoliageCull.MaxSplitBits) + m;
                        result.visibleInstances[offsets[bB]++] = i | (((int)((e >> 23) & 255u) - 127) << 24);
                    }
                }
            }

            output[0] = result;
        }
    }
}
