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
    /// FoliageSystem の、置いたプレハブと、草の区画の読み込み・組み立て(裏のスレッド)・捨てる
    /// </summary>
    public partial class FoliageSystem
    {
        // ================================================================
        // 置いたプレハブ
        // ================================================================

        private void UpdateInstanceSources()
        {
            bool dirty = sourcesChanged;
            foreach (IFoliageInstanceSource s in sources) if (s.IsDirty) { dirty = true; break; }
            if (!dirty) return;
            sourcesChanged = false;

            cullingJobs.Complete();
            DestroyChunks(instanceChunks);

            var byProto = new Dictionary<Prototype, (List<Matrix4x4> roots, List<GameObject> owners)>();
            foreach (IFoliageInstanceSource s in sources)
            {
                s.ClearDirty();
                GameObject template = s.Template;
                if (!drawInstances || template == null) { s.SetAttached(false); continue; }
                Prototype proto = GetPrototype(template, FoliageSourceKind.Instance);
                if (proto.groups.Count == 0) { s.SetAttached(false); continue; }
                if (!byProto.TryGetValue(proto, out var lists)) byProto[proto] = lists = (new List<Matrix4x4>(), new List<GameObject>());
                s.CollectMatrices(lists.roots, lists.owners);
                s.SetAttached(true);
            }
            foreach (var kv in byProto)
                CreateCellChunks(kv.Key, kv.Value.roots, kv.Value.owners, FoliageSourceKind.Instance, float.MaxValue, float.MaxValue, instanceChunks);
            tableDirty = true;
        }

        /// <summary>木と置いたプレハブを、区画(Cell Size の四角)ごとにまとめて、Chunk にする(その場で組み立てを待つ)</summary>
        private void CreateCellChunks(Prototype proto, List<Matrix4x4> roots, List<GameObject> owners, FoliageSourceKind kind,
            float maxDist, float maxShadowDist, List<Chunk> output)
        {
            float cell = Mathf.Max(8f, cellSize);
            var cells = new Dictionary<long, (List<Matrix4x4> roots, List<GameObject> owners)>();
            for (int i = 0; i < roots.Count; i++)
            {
                Vector3 p = roots[i].GetColumn(3);
                long key = ((long)(Mathf.FloorToInt(p.x / cell) & 0xFFFFF) << 20) | (long)(Mathf.FloorToInt(p.z / cell) & 0xFFFFF);
                if (!cells.TryGetValue(key, out var lists)) cells[key] = lists = (new List<Matrix4x4>(), owners != null ? new List<GameObject>() : null);
                lists.roots.Add(roots[i]);
                lists.owners?.Add(owners[i]);
            }

            var pendings = new List<PendingChunk>();
            var rootArrays = new List<NativeArray<float4x4>>();
            JobHandle all = default;
            foreach (var lists in cells.Values)
            {
                var nroots = new NativeArray<float4x4>(lists.roots.Count, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
                for (int i = 0; i < lists.roots.Count; i++) nroots[i] = lists.roots[i];
                rootArrays.Add(nroots);
                int before = pendings.Count;
                all = JobHandle.CombineDependencies(all, ScheduleChunks(proto, nroots, kind, maxDist, maxShadowDist, default, pendings));
                if (lists.owners != null)
                    for (int k = before; k < pendings.Count; k++)
                        pendings[k].owners = lists.owners.GetRange(ChunkStart(pendings, k, before), pendings[k].count).ToArray();
            }
            all.Complete();
            foreach (PendingChunk pc in pendings) output.Add(FinishChunk(pc));
            foreach (NativeArray<float4x4> a in rootArrays) a.Dispose();
        }

        /// <summary>ScheduleChunks が作った k 番目の Chunk の、roots の中の最初の位置</summary>
        private static int ChunkStart(List<PendingChunk> pendings, int k, int first)
        {
            int groups = Mathf.Max(1, pendings[first].proto.groups.Count);
            return ((k - first) / groups) * MaxInstancesPerChunk;
        }

        // ================================================================
        // 草の区画の読み込み・捨てる
        // ================================================================

        /// <summary>カメラ以外に、草を読み込んでおく場所を足す(観戦カメラ、ボットの周りなど)。Dispose で消す</summary>
        public FoliageStreamingSphere CreateStreamingSphere(Vector3 position, float radius)
        {
            var s = new FoliageStreamingSphere { position = position, radius = radius, owner = this };
            streamingSpheres.Add(s);
            return s;
        }

        internal void RemoveStreamingSphere(FoliageStreamingSphere s) => streamingSpheres.Remove(s);

        private void CollectStreamingCenters()
        {
            scratchCenters.Clear();
            Camera cam = streamingCamera != null ? streamingCamera : Camera.main;
            if (cam != null) scratchCenters.Add((cam.transform.position, float.MaxValue));
            statsCameraId = cam != null ? cam.GetInstanceID() : 0;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                SceneView sv = SceneView.lastActiveSceneView;
                if (sv != null && sv.camera != null)
                {
                    scratchCenters.Add((sv.camera.transform.position, float.MaxValue));
                    statsCameraId = sv.camera.GetInstanceID();
                }
            }
#endif
            foreach (FoliageStreamingSphere s in streamingSpheres) scratchCenters.Add((s.position, s.radius));
        }

        /// <param name="budget">1フレームに読み始める区画の最大数</param>
        /// <param name="budgetMs">1フレームにメインの処理で使ってよい時間(少なくとも1区画は読む)</param>
        private void UpdateStreaming(int budget, float budgetMs)
        {
            CollectStreamingCenters();
            if (!drawDetails || scratchCenters.Count == 0) return;
            float now = Time.realtimeSinceStartup;

            foreach (TerrainEntry e in entries)
            {
                // まだ要る区画の時刻を進め、要らなくなってしばらくたった区画を捨てる
                scratchKeys.Clear();
                float keepDist = e.detailDistance + unloadMargin;
                foreach (KeyValuePair<int, Patch> kv in e.patches)
                {
                    if (NearestCenterDistance(e, kv.Key % e.patchCount, kv.Key / e.patchCount, keepDist) <= keepDist)
                        kv.Value.lastNeeded = now;
                    else if (now - kv.Value.lastNeeded > unloadDelay)
                        scratchKeys.Add(kv.Key);
                }
                if (scratchKeys.Count > 0)
                {
                    cullingJobs.Complete();
                    foreach (int key in scratchKeys)
                    {
                        Patch p = e.patches[key];
                        if (p.pending != null) p.pending.cancelled = true;
                        DestroyChunks(p.chunks);
                        e.patches.Remove(key);
                    }
                    tableDirty = true;
                }
            }

            // 近い区画から読み始める(組み立ては裏のスレッド。終わったら ProcessPendingBuilds で GPU に送る)
            scratchCandidates.Clear();
            for (int ei = 0; ei < entries.Count; ei++)
            {
                TerrainEntry e = entries[ei];
                Vector3 origin = e.terrain.GetPosition();
                foreach ((Vector3 pos, float radius) in scratchCenters)
                {
                    float r = Mathf.Min(radius, e.detailDistance);
                    Vector3 local = pos - origin;
                    int x0 = Mathf.Max(0, Mathf.FloorToInt((local.x - r) / e.patchSize.x));
                    int x1 = Mathf.Min(e.patchCount - 1, Mathf.FloorToInt((local.x + r) / e.patchSize.x));
                    int z0 = Mathf.Max(0, Mathf.FloorToInt((local.z - r) / e.patchSize.y));
                    int z1 = Mathf.Min(e.patchCount - 1, Mathf.FloorToInt((local.z + r) / e.patchSize.y));
                    for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int key = z * e.patchCount + x;
                        if (e.patches.ContainsKey(key)) continue;
                        float d = PatchDistance(e, x, z, pos);
                        if (d <= r) scratchCandidates.Add((ei * 1_000_000 + key, d));
                    }
                }
            }
            if (scratchCandidates.Count == 0) return;

            scratchCandidates.Sort((a, b) => a.dist.CompareTo(b.dist));
            streamingWatch.Restart();
            int started = 0;
            foreach ((int ckey, float _) in scratchCandidates)
            {
                if (started >= budget) break;
                if (started > 0 && streamingWatch.Elapsed.TotalMilliseconds > budgetMs) break;
                TerrainEntry e = entries[ckey / 1_000_000];
                int key = ckey % 1_000_000;
                if (e.patches.ContainsKey(key)) continue;   // 同じ区画が、別の中心から候補になったとき
                StartPatchLoad(e, key, now);
                started++;
            }
            JobHandle.ScheduleBatchedJobs();
        }

        private float NearestCenterDistance(TerrainEntry e, int x, int z, float limit)
        {
            float best = float.MaxValue;
            foreach ((Vector3 pos, float radius) in scratchCenters)
            {
                float d = PatchDistance(e, x, z, pos);
                if (radius < float.MaxValue) d += Mathf.Max(0f, limit - radius - unloadMargin);   // 球は、その半径までしか要らない
                best = Mathf.Min(best, d);
            }
            return best;
        }

        /// <summary>中心から区画(地面の四角)までの、水平の距離</summary>
        private static float PatchDistance(TerrainEntry e, int x, int z, Vector3 pos)
        {
            Vector3 o = e.terrain.GetPosition();
            float minX = o.x + x * e.patchSize.x, minZ = o.z + z * e.patchSize.y;
            float dx = Mathf.Max(0f, Mathf.Max(minX - pos.x, pos.x - (minX + e.patchSize.x)));
            float dz = Mathf.Max(0f, Mathf.Max(minZ - pos.z, pos.z - (minZ + e.patchSize.y)));
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>
        /// 区画を読み始める。草の位置(ComputeDetailInstanceTransforms、Unity の Terrain と同じ位置)だけをメインの処理で取り、
        /// 根元の行列(地面の傾き)・GPU 用の行列・選別の球は、裏のスレッドで組み立てる。
        /// </summary>
        private void StartPatchLoad(TerrainEntry e, int key, float now)
        {
            int x = key % e.patchCount, z = key / e.patchCount;
            var patch = new Patch { lastNeeded = now };
            e.patches[key] = patch;
#if UNITY_EDITOR
            if (!Application.isPlaying) patch.hashes = PatchHashes(e, x, z);
#endif
            var pb = new PendingBuild { entry = e, patch = patch };
            Vector3 origin = e.terrain.GetPosition();
            for (int layer = 0; layer < e.detailPrototypes.Length; layer++)
            {
                Prototype proto = e.detailPrototypes[layer];
                if (proto == null || proto.groups.Count == 0) continue;

                // 位置は Terrain の中の座標
                DetailInstanceTransform[] items = e.data.ComputeDetailInstanceTransforms(x, z, layer, e.density, out Bounds _);
                if (items == null || items.Length == 0) continue;

                var nItems = new NativeArray<DetailInstanceTransform>(items, Allocator.Persistent);
                var roots = new NativeArray<float4x4>(items.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                pb.items.Add(nItems);
                pb.roots.Add(roots);

                JobHandle rootsJob = new DetailRootsJob
                {
                    items = nItems,
                    origin = origin,
                    alignToGround = e.alignToGround[layer],
                    heights = e.heights.IsCreated ? e.heights : emptyHeights,
                    heightRes = e.heightRes,
                    heightScale = e.heightScale,
                    roots = roots,
                }.Schedule(items.Length, 256);
                pb.handle = JobHandle.CombineDependencies(pb.handle,
                    ScheduleChunks(proto, roots, FoliageSourceKind.Detail, e.detailDistance, e.detailDistance, rootsJob, pb.chunks));
            }
            patch.pending = pb;
            pendingBuilds.Add(pb);
        }

        /// <summary>組み立てが終わった区画を、GPU に送って描けるようにする(force なら、終わるまで待つ)</summary>
        private void ProcessPendingBuilds(bool force)
        {
            for (int i = 0; i < pendingBuilds.Count; i++)
            {
                PendingBuild pb = pendingBuilds[i];
                if (!force && !pb.handle.IsCompleted) continue;
                pb.handle.Complete();
                if (!pb.cancelled)
                {
                    foreach (PendingChunk pc in pb.chunks) pb.patch.chunks.Add(FinishChunk(pc));
                    tableDirty = true;
                }
                else
                {
                    foreach (PendingChunk pc in pb.chunks) DisposePending(pc);
                }
                if (pb.patch.pending == pb) pb.patch.pending = null;
                foreach (NativeArray<DetailInstanceTransform> a in pb.items) a.Dispose();
                foreach (NativeArray<float4x4> a in pb.roots) a.Dispose();
                pendingBuilds.RemoveAt(i);
                i--;
            }
        }

        /// <summary>組み立て中のジョブを、全部終わらせる(高さを書き換える前など)</summary>
        private void CompletePendingBuilds()
        {
            foreach (PendingBuild pb in pendingBuilds) pb.handle.Complete();
        }

        // ================================================================
        // 区画(GPU のバッファと BRG のバッチ)
        // ================================================================

        /// <summary>一つの種類の、たくさんのインスタンスの組み立てを、行列のまとまりごとに予約する</summary>
        private JobHandle ScheduleChunks(Prototype proto, NativeArray<float4x4> roots, FoliageSourceKind kind,
            float maxDist, float maxShadowDist, JobHandle dependency, List<PendingChunk> output)
        {
            JobHandle all = dependency;
            for (int start = 0; start < roots.Length; start += MaxInstancesPerChunk)
            {
                int count = Mathf.Min(MaxInstancesPerChunk, roots.Length - start);
                for (int g = 0; g < proto.groups.Count; g++)
                {
                    MatrixGroup group = proto.groups[g];
                    var pc = new PendingChunk
                    {
                        proto = proto,
                        group = group,
                        primary = g == 0,
                        kind = kind,
                        count = count,
                        maxDistance = maxDist,
                        maxShadowDistance = maxShadowDist,
                        upload = new NativeArray<float>(BuildChunkJob.HeaderFloats + count * BuildChunkJob.FloatsPerMatrix * 2, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                        spheres = new NativeArray<float4>(count, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                        lodRefs = new NativeArray<float4>(count, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                    };
                    for (int k = 0; k < BuildChunkJob.HeaderFloats; k++) pc.upload[k] = 0f;
                    JobHandle h = new BuildChunkJob
                    {
                        roots = roots,
                        start = start,
                        count = count,
                        groupLocal = group.local,
                        groupCenter = group.bounds.center,
                        groupRadius = group.bounds.extents.magnitude,
                        lodRefLocal = proto.lodRefLocal,
                        lodSize = proto.lodSize,
                        upload = pc.upload,
                        spheres = pc.spheres,
                        lodRefs = pc.lodRefs,
                    }.Schedule(count, 256, dependency);
                    all = JobHandle.CombineDependencies(all, h);
                    output.Add(pc);
                }
            }
            return all;
        }

        /// <summary>組み立てが終わったものを、GPU に送り、BRG のバッチにする</summary>
        private Chunk FinishChunk(PendingChunk pc)
        {
            var chunk = new Chunk
            {
                proto = pc.proto,
                group = pc.group,
                primaryGroup = pc.primary,
                kind = pc.kind,
                spheres = pc.spheres,
                lodRefs = pc.lodRefs,
                maxDistance = pc.maxDistance,
                maxShadowDistance = pc.maxShadowDistance,
                owners = pc.owners,
            };
            Vector3 bmin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 bmax = -bmin;
            for (int i = 0; i < pc.count; i++)
            {
                float4 s = pc.spheres[i];
                Vector3 c = new Vector3(s.x, s.y, s.z), r = new Vector3(s.w, s.w, s.w);
                bmin = Vector3.Min(bmin, c - r);
                bmax = Vector3.Max(bmax, c + r);
            }
            chunk.boundsMin = bmin;
            chunk.boundsMax = bmax;

            chunk.buffer = new GraphicsBuffer(GraphicsBuffer.Target.Raw, pc.upload.Length, 4);
            chunk.buffer.SetData(pc.upload);
            pc.upload.Dispose();

            // 前フレームの行列は、今の行列と同じ(動かないので)。同じ場所を指す
            uint o2wAddr = 0x80000000u | (uint)HeaderBytes;
            uint w2oAddr = 0x80000000u | (uint)(HeaderBytes + pc.count * PackedMatrixBytes);
            var metadata = new NativeArray<MetadataValue>(4, Allocator.Temp);
            metadata[0] = new MetadataValue { NameID = ObjectToWorldID, Value = o2wAddr };
            metadata[1] = new MetadataValue { NameID = WorldToObjectID, Value = w2oAddr };
            metadata[2] = new MetadataValue { NameID = PrevObjectToWorldID, Value = o2wAddr };
            metadata[3] = new MetadataValue { NameID = PrevWorldToObjectID, Value = w2oAddr };
            chunk.batchID = brg.AddBatch(metadata, chunk.buffer.bufferHandle);
            metadata.Dispose();
            return chunk;
        }

        private static void DisposePending(PendingChunk pc)
        {
            if (pc.upload.IsCreated) pc.upload.Dispose();
            if (pc.spheres.IsCreated) pc.spheres.Dispose();
            if (pc.lodRefs.IsCreated) pc.lodRefs.Dispose();
        }

        private void DestroyChunks(List<Chunk> list)
        {
            foreach (Chunk c in list)
            {
                if (brg != null) brg.RemoveBatch(c.batchID);
                c.buffer?.Dispose();
                if (c.spheres.IsCreated) c.spheres.Dispose();
                if (c.lodRefs.IsCreated) c.lodRefs.Dispose();
            }
            list.Clear();
            tableDirty = true;
        }
    }
}
