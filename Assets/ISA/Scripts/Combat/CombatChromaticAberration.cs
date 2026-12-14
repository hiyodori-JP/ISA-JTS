using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// サプレッション(弾がかすめた緊張)と、撃った瞬間の反動を、色収差(画面の端で色がずれる)で表す。
///  - サプレッション: レベル(0〜1)に合わせて、色収差が強くなる。レベルが下がると、ゆっくり消える
///  - 反動: 撃つたびに、一瞬だけ色収差が跳ね上がり、すぐ消える(連射では、続けて跳ねる)
///  - 両方が重なったときは、足し合わせる(上限は Max Intensity)
/// HDRP の色収差(Chromatic Aberration)を、実行時に自分で作った専用の Volume で動かす。メインのカメラだけに効く。
/// スコープのレンズの中の映像には、効かない(スコープのカメラは色収差を切ってあり、レンズはポストエフェクトのあとに描くため)。
/// プレイヤー(FpsPlayer と同じオブジェクト)に付ける。
/// </summary>
[RequireComponent(typeof(FpsPlayer))]
public class CombatChromaticAberration : MonoBehaviour
{
    [Header("=== サプレッション ===")]
    [Tooltip("サプレッションのレベルが 1 のときの、色収差の強さ(0〜1)。0 でサプレッションでは出ない")]
    [Range(0f, 1f)] public float suppressionIntensity = 0.6f;
    [Tooltip("レベルに対する効き方。1 で比例。2 にすると、弱いサプレッションではほとんど出ず、強いときだけ出る")]
    [Range(0.5f, 3f)] public float suppressionCurve = 1.5f;

    [Header("=== 反動(撃った瞬間)===")]
    [Tooltip("撃った瞬間の、色収差の強さ(0〜1)。0 で反動では出ない")]
    [Range(0f, 1f)] public float recoilIntensity = 0.25f;
    [Tooltip("撃った瞬間の色収差が、消えるまでの時間(秒)。短いほど一瞬")]
    [Range(0.02f, 0.5f)] public float recoilDecayTime = 0.1f;
    [Tooltip("構えている(ADS)ときの、反動の色収差の倍率。覗いているときは控えめにする")]
    [Range(0f, 1f)] public float recoilAdsScale = 0.5f;

    [Header("=== 全体 ===")]
    [Tooltip("色収差の強さの上限(0〜1)")]
    [Range(0f, 1f)] public float maxIntensity = 0.8f;
    [Tooltip("強さが変わるときの、なめらかさ(秒)。サプレッションの増減を、なめらかにする")]
    [Range(0f, 0.5f)] public float smoothTime = 0.08f;
    [Tooltip("色収差の細かさ(サンプル数)。少ないほど軽い")]
    [Range(3, 24)] public int maxSamples = 6;

    [Header("=== 内部設定 ===")]
    [Tooltip("色収差の Volume を置く、専用のレイヤー番号。ほかで使っていない番号にする(ViewmodelBlur は 30 と 29)")]
    [Range(8, 31)] public int volumeLayer = 28;

    [Header("=== 状態(確認用)===")]
    public float dbgIntensity;

    private FpsPlayer player;
    private WeaponSystem weapon;
    private Suppression suppression;
    private Volume volume;
    private ChromaticAberration ca;
    private HDAdditionalCameraData cameraData;
    private float intensity;

    void Start()
    {
        player = GetComponent<FpsPlayer>();
        weapon = GetComponent<WeaponSystem>();
        suppression = GetComponent<Suppression>();

        volume = new GameObject("CombatChromaticAberrationVolume").AddComponent<Volume>();
        volume.transform.SetParent(transform, false);
        volume.gameObject.layer = volumeLayer;
        volume.isGlobal = true;
        volume.priority = 100f;
        volume.weight = 1f;
        ca = volume.profile.Add<ChromaticAberration>(true);
        ca.intensity.Override(0f);
        ca.quality.levelAndOverride = (0, true);   // HDRP の Quality の値は使わず、ここで決めた細かさを使う
        ca.active = true;
    }

    void LateUpdate()
    {
        if (ca == null) return;

        // メインのカメラが、専用のレイヤーの Volume を読むようにする
        if (cameraData == null && player.PlayerCamera != null)
        {
            cameraData = player.PlayerCamera.GetComponent<HDAdditionalCameraData>();
            if (cameraData == null) cameraData = player.PlayerCamera.gameObject.AddComponent<HDAdditionalCameraData>();
            cameraData.volumeLayerMask = cameraData.volumeLayerMask.value | (1 << volumeLayer);
        }

        float target = 0f;
        if (suppression != null)
            target += Mathf.Pow(Mathf.Clamp01(suppression.Level), suppressionCurve) * suppressionIntensity;
        if (weapon != null && recoilIntensity > 0f)
        {
            float kick = Mathf.Exp(-Mathf.Max(weapon.TimeSinceLastShot, 0f) / Mathf.Max(recoilDecayTime, 0.001f));
            target += kick * recoilIntensity * Mathf.Lerp(1f, recoilAdsScale, Mathf.Clamp01(weapon.AimBlend));
        }
        target = Mathf.Min(target, maxIntensity);

        // 上がるときは、撃った瞬間に遅れないよう、すぐ追う。下がるときだけ、なめらかにする
        intensity = target > intensity || smoothTime <= 0f
            ? target
            : Mathf.Lerp(intensity, target, 1f - Mathf.Exp(-Time.deltaTime / smoothTime));
        if (intensity < 0.002f) intensity = 0f;   // 0 なら、HDRP は色収差の処理を飛ばす

        ca.intensity.value = intensity;
        ca.maxSamples = maxSamples;
        dbgIntensity = intensity;
    }

    void OnDestroy()
    {
        if (cameraData != null) cameraData.volumeLayerMask = cameraData.volumeLayerMask.value & ~(1 << volumeLayer);
        if (volume != null) Destroy(volume.gameObject);
    }
}
