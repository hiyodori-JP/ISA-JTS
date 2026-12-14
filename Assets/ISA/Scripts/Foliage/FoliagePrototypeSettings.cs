using UnityEngine;

namespace Foliage
{
    /// <summary>
    /// 種類(プレハブ)ごとの Foliage の設定。プレハブの一番上のオブジェクトに付ける(付けなければ、既定の動き)。
    /// Flora の Additional Renderer Settings にあたる。
    /// 距離は、Terrain や Volume の上限と比べて、小さいほうが使われる。0 は「上限なし」。
    /// </summary>
    [DisallowMultipleComponent]
    public class FoliagePrototypeSettings : MonoBehaviour
    {
        public enum Toggle { Auto, On, Off }

        [Tooltip("この種類を描く距離の上限(m)。0 なら上限なし")]
        [Min(0f)] public float maxRenderDistance = 0f;
        [Tooltip("この種類が影を落とす距離の上限(m)。0 なら上限なし")]
        [Min(0f)] public float maxShadowDistance = 0f;
        [Tooltip("影に使う、いちばん細かい LOD(0 なら LOD0 も使う)")]
        [Range(0, 7)] public int minShadowLod = 0;
        [Tooltip("太陽の影を、近いほうから何段目(カスケード)まで落とすか。0 なら Volume の設定に従う")]
        [Range(0, 8)] public int maxShadowCascades = 0;
        [Tooltip("遠くで間引く対象にするか。Auto: Terrain の草だけ対象")]
        public Toggle rangeDensity = Toggle.Auto;
        [Tooltip("画面で小さすぎるときに消す対象にするか。Auto: 対象")]
        public Toggle smallMeshCulling = Toggle.Auto;
        [Tooltip("風などで頂点が動くので、動きの情報(モーションベクトル)を描くか。Auto: Terrain の草だけ描く(マテリアルに MotionVectors のパスがあるとき)")]
        public Toggle motionVectors = Toggle.Auto;
    }
}
