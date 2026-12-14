using System.Collections.Generic;
using UnityEngine;

namespace Foliage
{
    /// <summary>
    /// カメラごとの Foliage の設定。カメラに付ける(付けなければ、ふつうに描く)。
    /// 例: スコープのカメラは、LOD Bias Scale を下げて軽くする。
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Camera))]
    public class FoliageCameraSettings : MonoBehaviour
    {
        [Tooltip("オンにすると、このカメラには Foliage の草・木・置いた物を描かない(Terrain の地面は描く)")]
        public bool disableRendering = false;
        [Tooltip("このカメラだけの LOD Bias の倍率。1 より小さいと粗い LOD を早く使う(軽い)。大きいと細かい(きれい・重い)")]
        [Min(0.01f)] public float lodBiasScale = 1f;
        [Tooltip("このカメラだけの、地面の形の細かさ(FoliageSystem の Terrain Pixel Error)の倍率。1 より大きいと粗い(軽い)。" +
                 "スコープのカメラは、世界をもう一度描くので、少し粗くすると軽い(拡大しているので、形のずれは目立ちにくい)")]
        [Min(0.1f)] public float terrainPixelErrorScale = 1f;

        internal static readonly Dictionary<int, FoliageCameraSettings> registry = new Dictionary<int, FoliageCameraSettings>();
        private int cameraId;

        void OnEnable()
        {
            cameraId = GetComponent<Camera>().GetInstanceID();
            registry[cameraId] = this;
        }

        void OnDisable()
        {
            if (registry.TryGetValue(cameraId, out FoliageCameraSettings s) && s == this) registry.Remove(cameraId);
        }
    }
}
