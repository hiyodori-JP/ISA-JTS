using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Foliage
{
    /// <summary>
    /// FoliageSystem の、地面(Terrain)の描き方と、地形の陰の地図の部分。
    ///  - 地面の形の細かさ(Pixel Error)を、カメラごとに決める(スコープのカメラは粗く)
    ///  - 遠くの地面を、焼き込んだ 1 枚の絵(ベースマップ)で描く距離
    ///  - 地面の模様の境目を、高さで混ぜる(Terrain のマテリアルを複製して、高さで混ぜる設定にする。元のマテリアルは変えない)
    /// 元の値は覚えておき、止めたとき・シーンを保存するときに戻す。
    /// </summary>
    public partial class FoliageSystem
    {
        /// <summary>Terrain 一つの、元の描き方と、こちらで作ったマテリアル</summary>
        private sealed class TerrainLook
        {
            public Terrain terrain;
            public float pixelError;
            public float basemapDistance;
            public Material material;        // 元の Material Template(null なら HDRP の既定のマテリアル)
            public Material blendMaterial;   // 高さで混ぜる設定にした複製
        }

        private readonly List<TerrainLook> terrainLooks = new List<TerrainLook>();
        private static readonly int EnableHeightBlendID = Shader.PropertyToID("_EnableHeightBlend");
        private static readonly int HeightTransitionID = Shader.PropertyToID("_HeightTransition");
        private const string HeightBlendKeyword = "_TERRAIN_BLEND_HEIGHT";
        [Tooltip("高さで混ぜる設定の Terrain のマテリアル。元のマテリアルが無いときの複製元になり、ビルドに、高さで混ぜるシェーダーも残る。空なら、エディタでは ISA/Materials の FoliageTerrainHeightBlend を使う")]
        public Material heightBlendMaterial;
#if UNITY_EDITOR
        private const string HeightBlendAssetPath = "Assets/ISA/Materials/FoliageTerrainHeightBlend.mat";
#endif

        /// <summary>地形の陰の地図を作り直す(選別のジョブが終わっているときに呼ぶ)</summary>
        private void RebuildHorizon()
        {
            horizonRebuildAt = -1f;
            horizonMap?.Dispose();
            horizonMap = null;
            var list = new List<Terrain>();
            foreach (TerrainEntry e in entries) if (e.terrain != null) list.Add(e.terrain);
            if (list.Count == 0) return;
            horizonMap = HorizonMap.Build(list, occlusionCellSize, occlusionMargin);
        }

        /// <summary>毎フレーム(Tick): 地面の描き方を、ここの設定にする(変わったところだけ)</summary>
        private void UpdateTerrainRendering()
        {
            if (!manageTerrainRendering)
            {
                RestoreTerrainRendering();
                return;
            }
            foreach (TerrainEntry e in entries)
            {
                if (e.terrain == null || FindLook(e.terrain) != null) continue;
                terrainLooks.Add(new TerrainLook
                {
                    terrain = e.terrain,
                    pixelError = e.terrain.heightmapPixelError,
                    basemapDistance = e.terrain.basemapDistance,
                    material = e.terrain.materialTemplate,
                });
            }

            float pixelError = Mathf.Clamp(terrainPixelError, 1f, 200f);
            foreach (TerrainLook look in terrainLooks)
            {
                Terrain t = look.terrain;
                if (t == null) continue;
                // 形の細かさは、カメラごとに OnBeginCameraRendering で決める。ここでは、基準の値(シーンビューなど、設定の無いカメラ)
                if (!Mathf.Approximately(t.heightmapPixelError, pixelError)) t.heightmapPixelError = pixelError;
                float basemap = terrainBasemapDistance > 0f ? terrainBasemapDistance : look.basemapDistance;
                if (!Mathf.Approximately(t.basemapDistance, basemap)) t.basemapDistance = basemap;

                if (terrainHeightBlend)
                {
                    if (look.blendMaterial == null) look.blendMaterial = MakeHeightBlendMaterial(look.material);
                    if (look.blendMaterial != null)
                    {
                        if (!Mathf.Approximately(look.blendMaterial.GetFloat(HeightTransitionID), terrainHeightTransition))
                            look.blendMaterial.SetFloat(HeightTransitionID, terrainHeightTransition);
                        if (t.materialTemplate != look.blendMaterial) t.materialTemplate = look.blendMaterial;
                    }
                }
                else if (look.blendMaterial != null && t.materialTemplate == look.blendMaterial)
                {
                    t.materialTemplate = look.material;
                }
            }
        }

        private TerrainLook FindLook(Terrain t)
        {
            foreach (TerrainLook look in terrainLooks) if (look.terrain == t) return look;
            return null;
        }

        /// <summary>
        /// 高さで混ぜる設定のマテリアルを作る(元のマテリアルの複製。元が無ければ、heightBlendMaterial の複製)。
        /// 元のシェーダーが、高さで混ぜることに対応していなければ null
        /// </summary>
        private Material MakeHeightBlendMaterial(Material original)
        {
            Material fallback = heightBlendMaterial;
#if UNITY_EDITOR
            if (fallback == null) fallback = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(HeightBlendAssetPath);
#endif
            Material source = original != null ? original : fallback;
            if (source == null || !source.HasProperty(EnableHeightBlendID)) return null;
            var m = new Material(source)
            {
                name = source.name + " (Foliage Height Blend)",
                hideFlags = HideFlags.DontSave,
            };
            m.SetFloat(EnableHeightBlendID, 1f);
            m.EnableKeyword(HeightBlendKeyword);
            return m;
        }

        /// <summary>地面の描き方を、元の値に戻す</summary>
        private void RestoreTerrainRendering()
        {
            foreach (TerrainLook look in terrainLooks)
            {
                Terrain t = look.terrain;
                if (t != null)
                {
                    t.heightmapPixelError = look.pixelError;
                    t.basemapDistance = look.basemapDistance;
                    if (look.blendMaterial != null && t.materialTemplate == look.blendMaterial) t.materialTemplate = look.material;
                }
                if (look.blendMaterial != null)
                {
                    if (Application.isPlaying) Destroy(look.blendMaterial);
                    else DestroyImmediate(look.blendMaterial);
                }
            }
            terrainLooks.Clear();
        }

        /// <summary>
        /// カメラが描く直前(選別の前): そのカメラの、地面の形の細かさにする。
        /// スコープのカメラなど、FoliageCameraSettings の Terrain Pixel Error Scale が 1 でないカメラは、その倍率を掛ける
        /// </summary>
        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (!manageTerrainRendering || terrainLooks.Count == 0 || cam == null) return;
            float scale = 1f;
            if (FoliageCameraSettings.registry.TryGetValue(cam.GetInstanceID(), out FoliageCameraSettings settings) && settings != null)
                scale = settings.terrainPixelErrorScale;
            float pixelError = Mathf.Clamp(terrainPixelError * scale, 1f, 200f);
            foreach (TerrainLook look in terrainLooks)
                if (look.terrain != null && !Mathf.Approximately(look.terrain.heightmapPixelError, pixelError))
                    look.terrain.heightmapPixelError = pixelError;
        }
    }
}
