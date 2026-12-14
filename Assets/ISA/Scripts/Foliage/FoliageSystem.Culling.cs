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
    /// FoliageSystem の、選別(ジョブが読む一覧を作る、カメラ・影ごとの選別)
    /// </summary>
    public partial class FoliageSystem
    {
        /// <summary>ジョブが読む一覧を作り直す</summary>
        private unsafe void RebuildTables()
        {
            cullingJobs.Complete();
            DisposeTables();
            tableDirty = false;

            tableChunks.Clear();
            int patches = 0;
            foreach (TerrainEntry e in entries)
            {
                tableChunks.AddRange(e.treeChunks);
                foreach (Patch p in e.patches.Values) tableChunks.AddRange(p.chunks);
                patches += e.patches.Count;
            }
            tableChunks.AddRange(instanceChunks);

            protoTable = new NativeArray<ProtoData>(Mathf.Max(1, prototypeList.Count), Allocator.Persistent);
            for (int i = 0; i < prototypeList.Count; i++) protoTable[i] = MakeProtoData(prototypeList[i]);

            int drawCount = 0;
            foreach (Chunk c in tableChunks) drawCount += c.group.items.Count;
            chunkTable = new NativeArray<ChunkData>(tableChunks.Count, Allocator.Persistent);
            drawItemTable = new NativeArray<DrawItem>(Mathf.Max(1, drawCount), Allocator.Persistent);

            int instanceStart = 0, drawStart = 0, bucketStart = 0;
            Bounds world = default;
            bool hasWorld = false;
            for (int i = 0; i < tableChunks.Count; i++)
            {
                Chunk c = tableChunks[i];
                List<DrawItem> items = c.group.items;
                for (int d = 0; d < items.Count; d++) drawItemTable[drawStart + d] = items[d];
                chunkTable[i] = new ChunkData
                {
                    spheres = (float4*)c.spheres.GetUnsafeReadOnlyPtr(),
                    lodRefs = (float4*)c.lodRefs.GetUnsafeReadOnlyPtr(),
                    count = c.spheres.Length,
                    instanceStart = instanceStart,
                    bucketStart = bucketStart,
                    protoIndex = c.proto.index,
                    boundsMin = c.boundsMin,
                    boundsMax = c.boundsMax,
                    maxDistSq = c.maxDistance >= float.MaxValue ? float.MaxValue : c.maxDistance * c.maxDistance,
                    maxShadowDistSq = c.maxShadowDistance >= float.MaxValue ? float.MaxValue : c.maxShadowDistance * c.maxShadowDistance,
                    kind = (byte)c.kind,
                    drawStart = drawStart,
                    drawCount = items.Count,
                    batchID = c.batchID,
                };
                instanceStart += c.spheres.Length;
                drawStart += items.Count;
                bucketStart += Mathf.Max(1, c.proto.lodCount) * FoliageCull.BucketsPerLod;

                var b = new Bounds((c.boundsMin + c.boundsMax) * 0.5f, c.boundsMax - c.boundsMin);
                if (hasWorld) world.Encapsulate(b); else { world = b; hasWorld = true; }
            }
            totalInstances = instanceStart;
            totalBuckets = bucketStart;
            if (hasWorld) brg.SetGlobalBounds(world);

            dbgLoadedPatches = patches;
            dbgChunks = tableChunks.Count;
            dbgInstances = totalInstances;
            dbgPrototypes = prototypeList.Count;
        }

        private void DisposeTables()
        {
            if (chunkTable.IsCreated) chunkTable.Dispose();
            if (protoTable.IsCreated) protoTable.Dispose();
            if (drawItemTable.IsCreated) drawItemTable.Dispose();
            tableChunks.Clear();
            totalInstances = 0;
            totalBuckets = 0;
        }

        // ================================================================
        // 選別(Unity が、カメラ・影ごとに呼ぶ)
        // ================================================================

        private JobHandle OnPerformCulling(BatchRendererGroup group, BatchCullingContext ctx, BatchCullingOutput output, IntPtr userContext)
        {
            using ProfilerMarker.AutoScope _ = CullingMarker.Auto();
            if (!chunkTable.IsCreated || chunkTable.Length == 0 || totalInstances == 0) return default;
#if UNITY_EDITOR
            if (ctx.viewType == BatchCullingViewType.Picking || ctx.viewType == BatchCullingViewType.SelectionOutline)
            {
                EmitEditorPicking(ctx, output);
                return default;
            }
#endif
            if (ctx.viewType != BatchCullingViewType.Camera && ctx.viewType != BatchCullingViewType.Light) return default;

            int cameraId = ctx.viewType == BatchCullingViewType.Camera ? ctx.viewID.GetInstanceID() : 0;
            FoliageCameraSettings cameraSettings = null;
            if (cameraId != 0 && FoliageCameraSettings.registry.TryGetValue(cameraId, out cameraSettings) && cameraSettings.disableRendering)
                return default;

            float bias = QualitySettings.lodBias * lodBias * (cameraSettings != null ? cameraSettings.lodBiasScale : 1f);
            LODParameters lp = ctx.lodParameters;
            float fovMetric = lp.isOrthographic ? 2f * lp.orthoSize : 2f * Mathf.Tan(Mathf.Deg2Rad * lp.fieldOfView * 0.5f);
            float metric = fovMetric / Mathf.Max(bias, 0.0001f);

            int splitCount = ctx.cullingSplits.Length;
            var view = new ViewParams
            {
                cameraPosition = lp.cameraPosition,
                lodMetric = metric,
                isOrtho = lp.isOrthographic,
                shadowView = ctx.viewType == BatchCullingViewType.Light,
                directionalShadow = ctx.viewType == BatchCullingViewType.Light && ctx.projectionType == BatchCullingProjectionType.Orthographic,
                anySplitMode = splitCount > FoliageCull.MaxSplitBits,
                crossFade = crossFade,
                randomizeTransition = randomizeLodTransition,
                minScreenSize = minScreenSize,
                density = Density,
                detailShadowDistSq = detailShadowDistance > 0f ? detailShadowDistance * detailShadowDistance : 0f,
                treeShadowDistSq = treeShadowDistance > 0f ? treeShadowDistance * treeShadowDistance : 0f,
                globalMinShadowLod = minShadowLod,
                globalMaxShadowCascades = maxShadowCascades,
                motionDistSq = motionVectorDistance * motionVectorDistance,
                forceLod = forceLod,
                edgeFadeBand = distanceFadeBand,
                cullingLayerMask = ctx.cullingLayerMask,
                allSplitsMask = (ushort)(splitCount >= 16 ? 0xFFFF : (1 << splitCount) - 1),
            };
            var entriesArray = new NativeArray<uint>(totalInstances, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var counts = new NativeArray<int>(totalBuckets, Allocator.TempJob);
            bool writeStats = cameraId != 0 && cameraId == statsCameraId;
            var stats = writeStats ? statsArray : new NativeArray<int>(4, Allocator.TempJob);
            var occludedArray = new NativeArray<int>(chunkTable.Length, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            bool useHorizon = terrainOcclusion && horizonMap != null && horizonMap.IsCreated;
            if (useHorizon)
            {
                view.horizon = horizonMap.param;
                view.horizon.margin = occlusionMargin;
            }

            JobHandle cull = new CullChunksJob
            {
                chunks = chunkTable,
                protos = protoTable,
                planes = ctx.cullingPlanes,
                splits = ctx.cullingSplits,
                horizonHeights = useHorizon ? horizonMap.heights : emptyHeights,
                view = view,
                entries = entriesArray,
                counts = counts,
                occluded = occludedArray,
            }.Schedule(chunkTable.Length, 1);

            JobHandle emit = new EmitDrawCommandsJob
            {
                chunks = chunkTable,
                protos = protoTable,
                drawItems = drawItemTable,
                entries = entriesArray,
                counts = counts,
                occluded = occludedArray,
                view = view,
                output = output.drawCommands,
                stats = stats,
            }.Schedule(cull);

            entriesArray.Dispose(emit);
            counts.Dispose(emit);
            occludedArray.Dispose(emit);
            if (!writeStats) stats.Dispose(emit);
            cullingJobs = JobHandle.CombineDependencies(cullingJobs, emit);
            return emit;
        }
    }
}
