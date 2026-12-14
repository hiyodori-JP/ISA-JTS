using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// 構えて(ADS)いるとき、カメラの手前にあるものをぼかす(HDRP の被写界深度の「手前ボケ」)。
/// 実際の目は、照準器の先(遠く)に焦点が合うと、手前の銃はぼやけて見える。腰だめ(HIP)のときは、ぼかさない。
/// 二つのカメラに、別々の強さ・距離で掛ける(武器データの「13. 構えたときの手前のボケ」で、武器ごとに決める)。
///   ・目の映像(メインカメラ)  : 照準器の外側に見える、銃の本体など
///   ・スコープの映像(スコープカメラ): スコープの中に映る、手前のもの(フロントサイトなど)
/// スコープのレンズ(ScopeLens)は、ポストプロセスのあとに描くので、レンズ自体はぼけない(ScopeLensShader の Queue = Transparent+700)。
/// ぼけの強さは、構える動きを目標にして、決まった時間(フェードイン/アウト)をかけて、なめらかに変わる。急には変わらない。
/// ぼけの大きさは、ピクセルではなく「強さ(0〜1)」で決める。1 が HDRP の上限(画面の高さ 1080 のとき 8 ピクセル。解像度が違えば、比例して変わる)。
/// プレイヤー(FpsPlayer と同じオブジェクト)に付ける。実行時に、専用の Volume を二つ自分で作って使う。
/// </summary>
[RequireComponent(typeof(FpsPlayer))]
public class ViewmodelBlur : MonoBehaviour
{
    // HDRP の手前ボケの半径の上限(ピクセル。画面の高さ 1080 を基準にした値)
    private const float MaxRadius = 8f;

    [Header("=== 手前のボケ ===")]
    [Tooltip("オフにすると、どの武器でも、ぼかさない。強さ・距離・時間は、武器データ(WeaponDef)の「13. 構えたときの手前のボケ」で、武器ごとに決める")]
    public bool blurEnabled = true;
    [Tooltip("カメラのアンチエイリアスが TAA のとき、物理ベースのぼかし(HDRP の Physically Based)を使う。" +
             "簡易版のぼかしは、ぼけた部分のふちをピクセル単位で決めるので、ぼけが小さいと、銃が動くたびに 1 ピクセルずつピクピク飛ぶ。" +
             "物理ベースは、まわりのピクセルを混ぜてぼかし、TAA でならすので、なめらかに動く(少し重い)。TAA でないカメラでは、ざらつくので使わない")]
    public bool physicallyBasedWithTaa = true;

    [Header("=== 内部設定 ===")]
    [Tooltip("目の映像(メインカメラ)用のボケを置く、専用のレイヤー番号。ほかで使っていない番号にする")]
    [Range(8, 31)] public int mainVolumeLayer = 30;
    [Tooltip("スコープの映像(スコープカメラ)用のボケを置く、専用のレイヤー番号。上と違う番号にする")]
    [Range(8, 31)] public int scopeVolumeLayer = 29;

    [Header("=== 状態(確認用。再生中に見る。書き換えても無視される)===")]
    [Tooltip("武器データが読めているか")] public bool dbgHasWeaponData;
    [Tooltip("メインカメラが、専用のレイヤーを読む設定になっているか")] public bool dbgMainLinked;
    [Tooltip("スコープのカメラが、専用のレイヤーを読む設定になっているか(スコープのない武器、またはスコープ側の強さが 0 のときは、オフ)")] public bool dbgScopeLinked;
    [Tooltip("構える動き(0=腰だめ、1=構え切り)")] public float dbgAim;
    [Tooltip("ぼけの強さ(0〜1)。構えてしばらくすると 1 になるはず")] public float dbgStrength;
    [Tooltip("メインカメラに渡している、ぼけの大きさ(ピクセル)。0 なら、被写界深度の処理は止まっている")] public float dbgMainRadius;
    [Tooltip("スコープカメラに渡している、ぼけの大きさ(ピクセル)")] public float dbgScopeRadius;
    [Tooltip("メインカメラのぼかしが、物理ベースになっているか(メインカメラが TAA で、Physically Based With Taa がオンなら true)")] public bool dbgMainPhysicallyBased;

    /// <summary>一つのカメラ用のボケ。専用のレイヤーに置いた Volume と、その中の被写界深度</summary>
    private class BlurVolume
    {
        public Volume volume;
        public DepthOfField dof;

        public BlurVolume(Transform parent, string name, int layer)
        {
            volume = new GameObject(name).AddComponent<Volume>();
            volume.transform.SetParent(parent, false);
            volume.gameObject.layer = layer;
            volume.isGlobal = true;
            volume.priority = 100f;   // ほかの Volume より優先する
            volume.weight = 1f;

            dof = volume.profile.Add<DepthOfField>(true);
            dof.focusMode.Override(DepthOfFieldMode.Manual);
            dof.quality.levelAndOverride = (0, true);   // HDRP の Quality の値は使わず、ここで決めた値を使う
            dof.resolution = DepthOfFieldResolution.Full;   // 半分の解像度で処理すると、1ピクセル以下の小さいぼけが、段階的にならず、急に出る
            dof.farMaxBlur = 0f;                         // 遠くはぼかさない(処理もしない)
            dof.nearMaxBlur = 0f;                        // 構えるまでは 0(被写界深度の処理自体を止める)
            dof.nearFocusStart.Override(0f);
            dof.nearFocusEnd.Override(0.01f);
            dof.farFocusStart.Override(5000f);
            dof.farFocusEnd.Override(10000f);
            dof.active = true;   // 入り切りしない(入り切りの瞬間に、画面が少し変わって見えるのを防ぐ)
        }

        /// <summary>半径(ピクセル)・最大のぼけになる距離・ぼけが消える距離・品質・物理ベースか を、HDRP に渡す。半径 0 なら、処理が止まる</summary>
        public void Apply(float radius, float full, float end, int samples, bool physicallyBased)
        {
            if (dof.physicallyBased != physicallyBased) dof.physicallyBased = physicallyBased;
            end = Mathf.Max(end, 0.02f);
            dof.nearFocusStart.value = Mathf.Clamp(full, 0f, end - 0.01f);
            dof.nearFocusEnd.value = end;
            dof.nearMaxBlur = radius > 0.0005f ? Mathf.Max(radius, 0.01f) : 0f;
            dof.nearSampleCount = samples;
        }
    }

    private FpsPlayer player;
    private WeaponSystem weapon;
    private PipScope pipScope;
    private BlurVolume mainBlur;
    private BlurVolume scopeBlur;
    private HDAdditionalCameraData mainCameraData;
    private Camera scopeCam;                          // スコープのカメラ(武器を持ち替えると変わる)
    private HDAdditionalCameraData scopeCameraData;
    private float strength;   // 0〜1。目標に向かって、決まった速さまでしか動かない

    void Start()
    {
        player = GetComponent<FpsPlayer>();
        weapon = GetComponent<WeaponSystem>();
        pipScope = GetComponent<PipScope>();

        mainBlur = new BlurVolume(transform, "ViewmodelBlurVolume_Main", mainVolumeLayer);
        scopeBlur = new BlurVolume(transform, "ViewmodelBlurVolume_Scope", scopeVolumeLayer);
    }

    void LateUpdate()
    {
        if (mainBlur == null) return;

        if (mainCameraData == null && player.PlayerCamera != null)
            mainCameraData = GetOrAddCameraData(player.PlayerCamera);

        // スコープのカメラは、武器を持ち替えると別のものになる
        Camera sc = pipScope != null ? pipScope.ScopeCamera : null;
        if (sc != scopeCam)
        {
            SetLinked(scopeCameraData, scopeVolumeLayer, false);
            scopeCam = sc;
            scopeCameraData = sc != null ? GetOrAddCameraData(sc) : null;
        }

        WeaponDef data = weapon != null ? weapon.CurrentWeaponData : null;

        // 目標: 構えていれば 1、そうでなければ 0(腰だめでは 0)。強さは、決まった速さでしか動かないので、急には変わらない
        float aim = weapon != null ? weapon.AimBlend : 0f;
        bool on = blurEnabled && data != null && data.adsBlur && aim > Mathf.Max(data.adsBlurStartAim, 0.001f);
        float target = on ? 1f : 0f;
        float fadeIn = data != null ? data.adsBlurFadeInTime : 0.6f;
        float fadeOut = data != null ? data.adsBlurFadeOutTime : 0.25f;
        float time = target > strength ? fadeIn : fadeOut;
        strength = Mathf.MoveTowards(strength, target, Time.deltaTime / Mathf.Max(time, 0.01f));

        // 強さが 0 のカメラは、専用のレイヤーを読まない(処理も走らない)
        bool mainOn = data != null && data.adsBlurMainStrength > 0f;
        bool scopeOn = data != null && data.adsBlurScopeStrength > 0f;
        SetLinked(mainCameraData, mainVolumeLayer, mainOn);
        SetLinked(scopeCameraData, scopeVolumeLayer, scopeOn);

        dbgHasWeaponData = data != null;
        dbgMainLinked = IsLinked(mainCameraData, mainVolumeLayer);
        dbgScopeLinked = IsLinked(scopeCameraData, scopeVolumeLayer);
        dbgAim = aim;
        dbgStrength = strength;
        if (data == null) return;

        // どこまでぼかすか(距離)は、いつも同じ。フェードは、ぼけの「大きさ(半径)」を 0 から目標まで、直線で動かして作る。
        // (半径が小さいうちは、ほとんど見えないので、始まりをなだらかにする曲線は掛けない)
        float mainRadius = strength * MaxRadius * data.adsBlurMainStrength;
        float scopeRadius = strength * MaxRadius * data.adsBlurScopeStrength;
        mainBlur.Apply(mainRadius, data.adsBlurMainFullDistance, data.adsBlurMainEndDistance, data.adsBlurSampleCount, UsePhysicallyBased(mainCameraData));
        scopeBlur.Apply(scopeRadius, data.adsBlurScopeFullDistance, data.adsBlurScopeEndDistance, data.adsBlurSampleCount, UsePhysicallyBased(scopeCameraData));
        dbgMainRadius = mainBlur.dof.nearMaxBlur;
        dbgScopeRadius = scopeBlur.dof.nearMaxBlur;
        dbgMainPhysicallyBased = mainBlur.dof.physicallyBased;
    }

    /// <summary>そのカメラで、物理ベースのぼかしを使うか(TAA のカメラだけ。物理ベースは、TAA でざらつきをならす前提)</summary>
    private bool UsePhysicallyBased(HDAdditionalCameraData cd)
    {
        return physicallyBasedWithTaa && cd != null && cd.antialiasing == HDAdditionalCameraData.AntialiasingMode.TemporalAntialiasing;
    }

    private static HDAdditionalCameraData GetOrAddCameraData(Camera cam)
    {
        // 追加データが無いカメラは、HDRP が初期値で扱うので、レイヤーの設定を持てない。無ければ足す
        var cd = cam.GetComponent<HDAdditionalCameraData>();
        return cd != null ? cd : cam.gameObject.AddComponent<HDAdditionalCameraData>();
    }

    private static bool IsLinked(HDAdditionalCameraData cd, int layer)
    {
        return cd != null && (cd.volumeLayerMask.value & (1 << layer)) != 0;
    }

    /// <summary>そのカメラが、専用のレイヤーの Volume を読むか、読まないかを切り替える</summary>
    private static void SetLinked(HDAdditionalCameraData cd, int layer, bool linked)
    {
        if (cd == null || IsLinked(cd, layer) == linked) return;
        int bit = 1 << layer;
        cd.volumeLayerMask = linked ? (cd.volumeLayerMask.value | bit) : (cd.volumeLayerMask.value & ~bit);
    }

    void OnDestroy()
    {
        SetLinked(mainCameraData, mainVolumeLayer, false);
        SetLinked(scopeCameraData, scopeVolumeLayer, false);
        if (mainBlur != null) Destroy(mainBlur.volume.gameObject);
        if (scopeBlur != null) Destroy(scopeBlur.volume.gameObject);
    }
}
