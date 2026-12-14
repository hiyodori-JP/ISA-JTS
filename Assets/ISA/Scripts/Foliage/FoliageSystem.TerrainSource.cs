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
    /// FoliageSystem の、Terrain の読み込み(草の種類・木・地形の高さ)と、変更の検出
    /// </summary>
    public partial class FoliageSystem
    {
        // ================================================================
        // Terrain
        // ================================================================

        private TerrainEntry CreateEntry(Terrain t)
        {
            TerrainData td = t.terrainData;
            var e = new TerrainEntry { terrain = t, data = td };

            DetailPrototype[] dps = td.detailPrototypes;
            e.detailPrototypes = new Prototype[dps.Length];
            e.alignToGround = new float[dps.Length];
            bool anyAlign = false;
            if (drawDetails)
            {
                for (int i = 0; i < dps.Length; i++)
                {
                    DetailPrototype dp = dps[i];
                    if (dp.usePrototypeMesh && dp.prototype != null)
                        e.detailPrototypes[i] = GetPrototype(dp.prototype, FoliageSourceKind.Detail);
                    else
                        Debug.LogWarning($"[Foliage] {t.name}: Detail {i} は、メッシュの草ではない(テクスチャの草)ので、描かない", this);
                    e.alignToGround[i] = detailAlignToGround >= 0f ? detailAlignToGround : dp.alignToGround;
                    anyAlign |= e.alignToGround[i] > 0f && e.detailPrototypes[i] != null;
                }
            }
            e.perPatch = Mathf.Max(1, td.detailResolutionPerPatch);
            e.patchCount = Mathf.Max(1, Mathf.CeilToInt((float)td.detailResolution / e.perPatch));
            e.patchSize = new Vector2(td.size.x / e.patchCount, td.size.z / e.patchCount);
            e.detailDistance = detailDistance > 0f ? detailDistance : t.detailObjectDistance;
            // 草のマテリアルが自分で消える距離より遠くの区画は、読み込まない(全部の草の種類が、距離で消えるときだけ)
            float materialCap = 0f;
            foreach (Prototype p in e.detailPrototypes)
            {
                if (p == null) continue;
                float c = MaterialDistanceCap(p);
                if (c >= float.MaxValue) { materialCap = float.MaxValue; break; }
                materialCap = Mathf.Max(materialCap, c);
            }
            if (materialCap > 0f && materialCap < e.detailDistance) e.detailDistance = materialCap;
            e.density = detailDensity >= 0f ? Mathf.Clamp01(detailDensity) : t.detailObjectDensity;
            e.settingsSignature = TerrainSignature(t);
            e.heightRes = td.heightmapResolution;
            e.heightScale = td.heightmapScale;

            // 草を傾けるときだけ、地形の高さを持つ
            if (anyAlign)
            {
                e.heights = new NativeArray<float>(e.heightRes * e.heightRes, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                CopyHeights(e, new RectInt(0, 0, e.heightRes, e.heightRes));
            }

            if (drawTrees) LoadTrees(e);
            e.treeHash = TreeHash(td);
            t.drawTreesAndFoliage = false;
            return e;
        }

        /// <summary>Terrain の設定のうち、変わったら全部を読み直すもの</summary>
        private static string TerrainSignature(Terrain t)
        {
            TerrainData td = t.terrainData;
            var sb = new StringBuilder();
            sb.Append(t.detailObjectDistance).Append('|').Append(t.detailObjectDensity).Append('|').Append(t.treeDistance).Append('|')
              .Append(td.detailResolution).Append('|').Append(td.detailResolutionPerPatch).Append('|').Append(td.size).Append('|').Append(t.GetPosition());
            foreach (DetailPrototype dp in td.detailPrototypes)
                sb.Append('|').Append(dp.prototype != null ? dp.prototype.GetInstanceID() : 0).Append(dp.usePrototypeMesh).Append(dp.alignToGround)
                  .Append(dp.minWidth).Append(dp.maxWidth).Append(dp.minHeight).Append(dp.maxHeight).Append(dp.density).Append(dp.noiseSpread);
            foreach (TreePrototype tp in td.treePrototypes)
                sb.Append("|T").Append(tp.prefab != null ? tp.prefab.GetInstanceID() : 0);
            return sb.ToString();
        }

        private static void CopyHeights(TerrainEntry e, RectInt r)
        {
            float[,] h = e.data.GetHeights(r.x, r.y, r.width, r.height);
            for (int z = 0; z < r.height; z++)
            {
                int row = (r.y + z) * e.heightRes + r.x;
                for (int x = 0; x < r.width; x++) e.heights[row + x] = h[z, x];
            }
        }

        private static int TreeHash(TerrainData td)
        {
            unchecked
            {
                int hash = td.treeInstanceCount;
                foreach (TreeInstance ti in td.treeInstances)
                    hash = hash * 31 + ti.position.GetHashCode() * 17 + ti.prototypeIndex + ti.rotation.GetHashCode() + ti.heightScale.GetHashCode();
                return hash;
            }
        }

        private void LoadTrees(TerrainEntry e)
        {
            TerrainData td = e.data;
            TreePrototype[] tps = td.treePrototypes;
            TreeInstance[] trees = td.treeInstances;
            if (tps.Length == 0 || trees.Length == 0) return;

            float dist = treeDistance > 0f ? treeDistance : e.terrain.treeDistance;
            float shadowDist = dist;   // 影の距離(Tree Shadow Distance)は、選別のときに決める(すぐ効くように)
            Vector3 origin = e.terrain.GetPosition();
            Vector3 size = td.size;

            var byProto = new Dictionary<int, List<Matrix4x4>>();
            foreach (TreeInstance ti in trees)
            {
                if (ti.prototypeIndex < 0 || ti.prototypeIndex >= tps.Length || tps[ti.prototypeIndex].prefab == null) continue;
                if (!byProto.TryGetValue(ti.prototypeIndex, out List<Matrix4x4> list)) byProto[ti.prototypeIndex] = list = new List<Matrix4x4>();
                Vector3 pos = origin + Vector3.Scale(ti.position, size);
                list.Add(Matrix4x4.TRS(pos, Quaternion.Euler(0f, ti.rotation * Mathf.Rad2Deg, 0f),
                    new Vector3(ti.widthScale, ti.heightScale, ti.widthScale)));
            }
            foreach (KeyValuePair<int, List<Matrix4x4>> kv in byProto)
            {
                Prototype proto = GetPrototype(tps[kv.Key].prefab, FoliageSourceKind.Tree);
                CreateCellChunks(proto, kv.Value, null, FoliageSourceKind.Tree, dist, shadowDist, e.treeChunks);
            }
        }

        // ---- Terrain の変更(塗る・地形を盛る)----

        private void OnHeightmapChanged(Terrain terrain, RectInt region, bool synched)
        {
            horizonRebuildAt = Time.realtimeSinceStartup + 0.5f;   // 地形の陰の地図も、少し待ってから作り直す
            foreach (TerrainEntry e in entries)
            {
                if (e.terrain != terrain) continue;
                if (e.hasHeightDirty)
                {
                    int x0 = Mathf.Min(e.heightDirty.xMin, region.xMin), z0 = Mathf.Min(e.heightDirty.yMin, region.yMin);
                    int x1 = Mathf.Max(e.heightDirty.xMax, region.xMax), z1 = Mathf.Max(e.heightDirty.yMax, region.yMax);
                    e.heightDirty = new RectInt(x0, z0, x1 - x0, z1 - z0);
                }
                else
                {
                    e.heightDirty = region;
                    e.hasHeightDirty = true;
                }
                e.checkChanges = true;
            }
        }

        /// <summary>変わったところだけを読み直す。設定が変わったときだけ、全部を読み直す</summary>
        private void CheckTerrainChanges()
        {
            foreach (TerrainEntry e in entries)
            {
                if (!e.checkChanges || e.terrain == null) continue;
                e.checkChanges = false;

                if (TerrainSignature(e.terrain) != e.settingsSignature)
                {
                    RequestReload(0f);
                    return;
                }

                // 地形の高さが変わった: 高さを写し直し、その範囲の草の区画と、木を読み直す
                if (e.hasHeightDirty)
                {
                    e.hasHeightDirty = false;
                    RectInt r = e.heightDirty;
                    if (e.heights.IsCreated)
                    {
                        CompletePendingBuilds();   // 組み立て中のジョブが、高さを読んでいる
                        var clamped = new RectInt(Mathf.Max(0, r.x), Mathf.Max(0, r.y), 0, 0);
                        clamped.width = Mathf.Min(e.heightRes, r.xMax) - clamped.x;
                        clamped.height = Mathf.Min(e.heightRes, r.yMax) - clamped.y;
                        if (clamped.width > 0 && clamped.height > 0) CopyHeights(e, clamped);
                    }
                    // 高さのマス → 草の区画
                    float sx = e.heightScale.x / e.patchSize.x, sz = e.heightScale.z / e.patchSize.y;
                    int px0 = Mathf.FloorToInt(r.xMin * sx) - 1, px1 = Mathf.FloorToInt(r.xMax * sx) + 1;
                    int pz0 = Mathf.FloorToInt(r.yMin * sz) - 1, pz1 = Mathf.FloorToInt(r.yMax * sz) + 1;
                    scratchKeys.Clear();
                    foreach (int key in e.patches.Keys)
                    {
                        int x = key % e.patchCount, z = key / e.patchCount;
                        if (x >= px0 && x <= px1 && z >= pz0 && z <= pz1) scratchKeys.Add(key);
                    }
                    foreach (int key in scratchKeys) ReloadPatch(e, key);
                    ReloadTrees(e);
                }

#if UNITY_EDITOR
                // 草を塗った: 読み込んでいる区画の中身を比べ、変わった区画だけを読み直す
                if (!Application.isPlaying)
                {
                    scratchKeys.Clear();
                    foreach (KeyValuePair<int, Patch> kv in e.patches)
                    {
                        if (kv.Value.hashes == null) continue;
                        int[] now = PatchHashes(e, kv.Key % e.patchCount, kv.Key / e.patchCount);
                        for (int l = 0; l < now.Length; l++)
                            if (now[l] != kv.Value.hashes[l]) { scratchKeys.Add(kv.Key); break; }
                    }
                    foreach (int key in scratchKeys) ReloadPatch(e, key);
                }
#endif
                // 木を植えた・消した
                int treeHash = TreeHash(e.data);
                if (treeHash != e.treeHash) ReloadTrees(e);
            }
        }

        private void ReloadTrees(TerrainEntry e)
        {
            cullingJobs.Complete();
            DestroyChunks(e.treeChunks);
            if (drawTrees) LoadTrees(e);
            e.treeHash = TreeHash(e.data);
            tableDirty = true;
        }

        private void ReloadPatch(TerrainEntry e, int key)
        {
            if (!e.patches.TryGetValue(key, out Patch old)) return;
            cullingJobs.Complete();
            if (old.pending != null) old.pending.cancelled = true;
            DestroyChunks(old.chunks);
            e.patches.Remove(key);
            StartPatchLoad(e, key, Time.realtimeSinceStartup);
        }
    }
}
