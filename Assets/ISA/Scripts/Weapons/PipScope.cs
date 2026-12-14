using Foliage;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// PIPスコープ。武器モデル内の ScopeCamera の映像を RenderTexture に描き、ScopeLens(Quad)に貼る。
/// 視差・ケラレ・アイレリーフ・筒の奥行きは、目(プレイヤーカメラ)とレンズの相対位置から毎フレーム計算する。
/// </summary>
[DefaultExecutionOrder(100)]   // 武器ポーズ(WeaponSystem.LateUpdate)の後に動かす
public class PipScope : MonoBehaviour
{
    // スコープの映像を描く RenderTexture は、実行時に自分で作る。
    // 解像度は、レンズが画面に映る大きさ(ピクセル)に合わせて自動で決める(武器データの scopeResolutionScale / scopeMaxResolution)。

    [Header("=== スコープ外マスク(UI・任意) ===")]
    public GameObject scopeOverlay;

    [Header("=== 調査用 ===")]
    [Tooltip("ONなら、ADS中の目のズレ・傾きなどを 0.2 秒ごとに Editor.log に出す(最大120行)")]
    public bool traceLog = true;
    private float nextTraceTime;
    private int traceCount;

    public bool IsActive { get; private set; }
    /// <summary>スコープの映像を撮るカメラ(武器モデルの ScopeCamera)。武器を持っていない間は null</summary>
    public Camera ScopeCamera => scopeCamera;

    // デバッグ表示用
    public float TargetDistance => targetDistance;
    /// <summary>目のレンズ基準の位置(x,y = 横ズレ m / z = 目とレンズの距離 m)</summary>
    public Vector3 EyeOffset { get; private set; }
    public Vector2 ReticleShift { get; private set; }
    public float TiltDegrees { get; private set; }

    private FpsPlayer player;
    private WeaponSystem weaponSystem;
    private Camera scopeCamera;
    private Renderer lensRenderer;
    private Material lensMaterial;
    private WeaponDef data;
    private RenderTexture scopeTexture;      // 今使っている、スコープの映像の RenderTexture
    private float nextResolutionCheck;

    private float activeTime;
    private float reliefBase;   // 目とレンズの、ちょうどよい距離(m)= 照準器のアイレリーフ + 照準の目印からレンズまで
    private float currentScopeTanHalf = 0.1f;
    private float targetDistance = 1000f;
    private float invTargetDistance = 0.001f;
    private readonly RaycastHit[] hitBuffer = new RaycastHit[8];

    // ============================================================
    void Start()
    {
        player = GetComponent<FpsPlayer>();
        weaponSystem = GetComponent<WeaponSystem>();
    }

    void OnDestroy()
    {
        ReleaseScopeTexture();
    }

    // ============================================================
    // スコープの映像の解像度(レンズが画面に映る大きさに合わせる)
    // ============================================================

    /// <summary>レンズ(Quad)が、目のカメラの画面に映る幅(ピクセル)</summary>
    private float LensScreenWidth(Camera eyeCamera)
    {
        Transform lens = lensRenderer.transform;
        float halfWidth = Mathf.Max(lens.lossyScale.x, 1e-4f) * 0.5f;
        Vector3 a = eyeCamera.WorldToScreenPoint(lens.position);
        Vector3 b = eyeCamera.WorldToScreenPoint(lens.position + eyeCamera.transform.right * halfWidth);
        if (a.z <= 0f || b.z <= 0f) return 0f;   // カメラの後ろ
        return Vector2.Distance(a, b) * 2f;
    }

    /// <summary>
    /// 今の見え方に合う解像度(正方形の一辺)。映像は余白(オーバースキャン)ぶん広く描いて中央だけ使うので、その分も足す。
    /// </summary>
    private int DesiredScopeResolution(Camera eyeCamera)
    {
        float width = eyeCamera != null && lensRenderer != null ? LensScreenWidth(eyeCamera) : 0f;
        if (width <= 0f) width = 512f;
        float px = width * Mathf.Max(data.scopeOverscan, 1f) * Mathf.Max(data.scopeResolutionScale, 0.1f);
        int size = Mathf.CeilToInt(px / 64f) * 64;   // 64 の倍数にそろえる
        return Mathf.Clamp(size, 128, Mathf.Max(128, data.scopeMaxResolution));
    }

    /// <summary>
    /// 解像度が今と大きく違えば、RenderTexture を作り直す(作り直しは、少し重いので、差が大きいときだけ)。
    /// force なら、いつも合わせる。
    /// </summary>
    private void UpdateScopeResolution(Camera eyeCamera, bool force)
    {
        int desired = DesiredScopeResolution(eyeCamera);
        if (!force && scopeTexture != null)
        {
            int current = scopeTexture.width;
            if (desired <= current * 1.15f && desired >= current * 0.7f) return;
        }
        if (scopeTexture != null && scopeTexture.width == desired) return;

        ReleaseScopeTexture();
        scopeTexture = new RenderTexture(desired, desired, 16, RenderTextureFormat.ARGB32) { name = "PipScopeRT" };
        scopeTexture.Create();
        if (scopeCamera != null && IsActive) scopeCamera.targetTexture = scopeTexture;
        if (lensMaterial != null && IsActive) lensMaterial.SetTexture("_MainTex", scopeTexture);
    }

    private void ReleaseScopeTexture()
    {
        if (scopeTexture == null) return;
        if (scopeCamera != null && scopeCamera.targetTexture == scopeTexture) scopeCamera.targetTexture = null;
        scopeTexture.Release();
        Destroy(scopeTexture);
        scopeTexture = null;
    }

    // ============================================================
    // 武器との結びつけ
    // ============================================================
    /// <summary>武器を持ち替えたときに呼ぶ。モデル内の ScopeCamera / ScopeLens を探す。</summary>
    public void Bind(GameObject weaponModel, WeaponDef weaponData)
    {
        SetScoped(false);

        data = weaponData;
        scopeCamera = null; lensRenderer = null; lensMaterial = null;
        if (weaponModel == null) return;

        Transform cam = Find(weaponModel.transform, "ScopeCamera");
        Transform lens = Find(weaponModel.transform, "ScopeLens");
        if (cam != null) scopeCamera = cam.GetComponent<Camera>();
        if (lens != null) lensRenderer = lens.GetComponent<Renderer>();
        if (lensRenderer != null) lensMaterial = lensRenderer.material;   // インスタンス化して共有マテリアルを汚さない

        if (scopeCamera != null) { scopeCamera.enabled = false; scopeCamera.targetTexture = null; ApplyScopeQuality(scopeCamera, weaponData); }
        // 照準器のアイレリーフは、照準の目印(SightPoint)から測る。レンズの位置との差を足して、目とレンズの距離にする
        Transform sight = lens != null && lens.parent != null ? Find(lens.parent, "SightPoint") : null;
        float sightToLens = sight != null ? Vector3.Dot(sight.position - lens.position, -lens.forward) : 0f;
        reliefBase = Mathf.Max(weaponData.eyeRelief + sightToLens, 0.005f);
        if (lensMaterial != null && lensMaterial.HasProperty("_MainTex")) lensMaterial.SetTexture("_MainTex", null);
        if (lensMaterial != null && lensMaterial.HasProperty("_ReticleColor")) reticleColor = lensMaterial.GetColor("_ReticleColor");   // 線のレティクルの色(元の値を覚えておく)
        SetReticleVisible(false);   // 覗いていないときは、レンズにレティクルを出さない
    }

    /// <summary>
    /// スコープのカメラを軽くする。スコープの映像は、世界をもう一度、別のカメラで描くので、フレームレートに効く。
    /// 描く距離を縮め、影と重い効果を切り、アンチエイリアスを軽くし、LOD を調整する(武器データで選ぶ)。
    /// ぼかし(被写界深度)・露出・トーンマップ・ブルームは、見た目に効くので切らない。
    /// </summary>
    private static void ApplyScopeQuality(Camera cam, WeaponDef d)
    {
        if (cam == null || d == null) return;
        cam.farClipPlane = Mathf.Max(d.scopeFarClip, cam.nearClipPlane + 1f);

        var hd = cam.GetComponent<HDAdditionalCameraData>();
        if (hd == null) hd = cam.gameObject.AddComponent<HDAdditionalCameraData>();
        hd.customRenderingSettings = true;

        // 切る項目は、上書きの印を付けて、このカメラだけに効かせる
        void Set(FrameSettingsField field, bool enabled)
        {
            hd.renderingPathCustomFrameSettings.SetEnabled(field, enabled);
            hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
        }

        if (!d.scopeShadows) Set(FrameSettingsField.ShadowMaps, false);
        if (d.scopeLightEffects)
        {
            Set(FrameSettingsField.SSAO, false);
            Set(FrameSettingsField.SSR, false);
            Set(FrameSettingsField.TransparentSSR, false);
            Set(FrameSettingsField.SSGI, false);
            Set(FrameSettingsField.ContactShadows, false);
            Set(FrameSettingsField.Volumetrics, false);
            Set(FrameSettingsField.VolumetricClouds, false);
            Set(FrameSettingsField.MotionBlur, false);
            Set(FrameSettingsField.SubsurfaceScattering, false);
            Set(FrameSettingsField.Decals, false);                 // 弾痕はデカールではなく、ふつうのメッシュなので、消えない
            Set(FrameSettingsField.Refraction, false);
            Set(FrameSettingsField.Distortion, false);
            Set(FrameSettingsField.LowResTransparent, false);
            Set(FrameSettingsField.TransparentPrepass, false);
            Set(FrameSettingsField.TransparentPostpass, false);
            Set(FrameSettingsField.ScreenSpaceShadows, false);
            Set(FrameSettingsField.LensFlareDataDriven, false);
            Set(FrameSettingsField.ChromaticAberration, false);
            Set(FrameSettingsField.FilmGrain, false);
            Set(FrameSettingsField.LensDistortion, false);
            Set(FrameSettingsField.Vignette, false);               // スコープのケラレは、レンズのシェーダーで描く
            Set(FrameSettingsField.PaniniProjection, false);
        }

        // アンチエイリアス: TAA は、前のフレームの映像と、動きの情報(モーションベクトル)の描画が要る。FXAA にすると、両方いらない
        if (d.scopeNoAntialiasing || d.scopeFastAntialiasing)
        {
            hd.antialiasing = d.scopeNoAntialiasing ? HDAdditionalCameraData.AntialiasingMode.None
                                                    : HDAdditionalCameraData.AntialiasingMode.FastApproximateAntialiasing;
            Set(FrameSettingsField.MotionVectors, false);
            Set(FrameSettingsField.ObjectMotionVectors, false);
            Set(FrameSettingsField.TransparentsWriteMotionVector, false);
        }

        // LOD: このカメラだけ、Quality の LOD Bias に倍率を掛ける(Unity の LOD)。Foliage の草・木にも同じ倍率
        hd.renderingPathCustomFrameSettings.lodBiasMode = LODBiasMode.ScaleQualitySettings;
        hd.renderingPathCustomFrameSettings.lodBias = d.scopeLodBias;
        hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.LODBiasMode] = true;
        hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.LODBias] = true;
        var foliage = cam.GetComponent<FoliageCameraSettings>();
        if (foliage == null) foliage = cam.gameObject.AddComponent<FoliageCameraSettings>();
        foliage.lodBiasScale = d.scopeLodBias;
        foliage.terrainPixelErrorScale = d.scopeTerrainPixelErrorScale;   // 地面の形も、スコープでは少し粗くして軽く
    }

    private static Transform Find(Transform root, string name)
    {
        if (string.Equals(root.name, name, System.StringComparison.OrdinalIgnoreCase)) return root;
        foreach (Transform child in root)
        {
            Transform found = Find(child, name);
            if (found != null) return found;
        }
        return null;
    }

    // ============================================================
    // ON / OFF
    // ============================================================
    public void SetScoped(bool on)
    {
        if (on == IsActive) return;
        if (on && (data == null || scopeCamera == null || lensMaterial == null))
        {
            Debug.LogWarning("PipScope: ScopeCamera または ScopeLens が武器モデルに見つかりません。");
            return;
        }

        IsActive = on;
        if (scopeOverlay != null) scopeOverlay.SetActive(on);
        if (scopeCamera == null || lensMaterial == null) return;

        if (on)
        {
            activeTime = 0f;
            targetDistance = 1000f;
            invTargetDistance = 0.001f;

            // 余白(オーバースキャン)ぶん広く描き、表示側は中央だけ使うので見かけの倍率は変わらない
            Camera eyeCamera = FpsPlayer.ViewCameraOf(player);
            UpdateScopeResolution(eyeCamera, scopeTexture == null);
            nextResolutionCheck = Time.time + 0.25f;
            scopeCamera.targetTexture = scopeTexture;
            ApplyScopeFov(reliefBase);
            scopeCamera.enabled = true;

            lensMaterial.SetTexture("_MainTex", scopeTexture);
            PushStaticParameters();
            SetReticleVisible(true);
        }
        else
        {
            scopeCamera.enabled = false;
            scopeCamera.targetTexture = null;
            lensMaterial.SetTexture("_MainTex", null);
            SetReticleVisible(false);
        }
    }

    private Color reticleColor = Color.red;   // 線のレティクルの色(マテリアルの元の値)

    /// <summary>
    /// レンズに、レティクルを出すか。覗いていないときは、映像を消す(黒いレンズ)だけでなく、レティクルも消す
    /// (消さないと、持ち替えた直後は線の十字、覗いたあとはレティクルの画像が、黒いレンズの上に残って見える)
    /// </summary>
    private void SetReticleVisible(bool visible)
    {
        if (lensMaterial == null) return;
        if (visible)
        {
            lensMaterial.SetFloat("_UseReticleTex", data != null && data.reticleTexture != null ? 1f : 0f);
            lensMaterial.SetColor("_ReticleColor", reticleColor);
        }
        else
        {
            lensMaterial.SetFloat("_UseReticleTex", 0f);   // 画像のレティクルを使わず、
            Color c = reticleColor; c.a = 0f;
            lensMaterial.SetColor("_ReticleColor", c);     // 線のレティクルも、透明にする
        }
    }

    /// <summary>
    /// 肉眼で見た大きさの scopeMagnification 倍に見える視野角(度)。
    /// レンズの縁が、基準の距離から見て何度に見えるか ÷ 倍率 で決まるので、プレイヤーのFOV設定には左右されない。
    /// 倍率が 0 以下なら pipScopeFOV を使う。
    /// </summary>
    private float ScopeFovDegrees(float refDistance)
    {
        if (data.scopeMagnification <= 0f || lensRenderer == null) return data.pipScopeFOV;
        float halfWidth = Mathf.Max(lensRenderer.transform.lossyScale.x, 1e-4f) * 0.5f;
        float tanHalf = halfWidth / Mathf.Max(refDistance, 0.02f) / data.scopeMagnification;
        return 2f * Mathf.Atan(tanHalf) * Mathf.Rad2Deg;
    }

    /// <summary>基準の距離でのスコープ視野(tan 半角)。レティクルの大きさの基準。</summary>
    private float ReferenceTanHalf()
    {
        float d = reliefBase;
        return Mathf.Max(Mathf.Tan(ScopeFovDegrees(d) * 0.5f * Mathf.Deg2Rad), 1e-3f);
    }

    private void ApplyScopeFov(float refDistance)
    {
        // 余白(オーバースキャン)ぶん広く描き、表示側は中央だけ使うので見かけの倍率は変わらない
        float overscan = Mathf.Max(data.scopeOverscan, 1f);
        float fov = ScopeFovDegrees(refDistance);
        currentScopeTanHalf = Mathf.Max(Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad), 1e-3f);
        scopeCamera.fieldOfView = 2f * Mathf.Atan(currentScopeTanHalf * overscan) * Mathf.Rad2Deg;
    }

    /// <summary>武器データから決まる、毎フレーム変わらない値をシェーダーへ渡す。</summary>
    private void PushStaticParameters()
    {
        var m = lensMaterial;
        m.SetFloat("_MaskRadius", Mathf.Clamp(data.maskRadius, 0.1f, 0.5f));
        m.SetFloat("_Overscan", Mathf.Max(data.scopeOverscan, 1f));
        m.SetFloat("_Brightness", data.scopeBrightness);
        m.SetFloat("_EdgeDarkness", data.scopeEdgeDarkness);
        m.SetFloat("_EdgeStart", data.scopeEdgeDarkStart);
        m.SetFloat("_VignetteSoftness", data.scopeVignetteSoftness);
        m.SetFloat("_VignetteStrength", data.scopeVignetteStrength);
        m.SetColor("_TubeColor", data.scopeTubeColor);
        m.SetColor("_VignetteColor", data.scopeVignetteColor);

        bool hasTex = data.reticleTexture != null;
        m.SetFloat("_UseReticleTex", hasTex ? 1f : 0f);
        m.SetTexture("_ReticleTex", data.reticleTexture);
        m.SetFloat("_ReticleScale", data.reticleScale > 0f ? data.reticleScale : 1f);
        m.SetFloat("_ReticleBrightness", data.reticleBrightness);
    }

    // ============================================================
    // 毎フレーム: 目とレンズの相対位置 → 視差 / ケラレ / アイレリーフ / 筒の奥行き
    // ============================================================
    void LateUpdate()
    {
        Camera eyeCamera = FpsPlayer.ViewCameraOf(player);
        if (!IsActive || lensMaterial == null || scopeCamera == null || eyeCamera == null) return;

        Transform lens = lensRenderer.transform;
        Vector3 rel = eyeCamera.transform.position - lens.position;
        // レンズ(Quad)の軸に分解: x,y = 横ズレ(m)、z = 目とレンズの距離(m)。ワールド実寸なのでスケールに依存しない
        Vector3 eye = new Vector3(Vector3.Dot(rel, lens.right), Vector3.Dot(rel, lens.up), Vector3.Dot(rel, -lens.forward));

        // 反動でレンズが動いたぶんは、目のズレから差し引く(連射でケラレが出すぎないように)。
        // scopeRecoilEyeInfluence=1 なら反動もそのまま影響し、0 なら完全に無視する。
        if (weaponSystem != null)
        {
            Vector3 recoilDisp = weaponSystem.LensRecoilDisplacementWorld(lens.position);   // レンズが反動で動いた量(ワールド)
            Vector3 eyeFromRecoil = new Vector3(                                             // レンズが動くと、目は逆向きにズレて見える
                Vector3.Dot(-recoilDisp, lens.right), Vector3.Dot(-recoilDisp, lens.up), Vector3.Dot(-recoilDisp, -lens.forward));
            eye -= eyeFromRecoil * (1f - data.scopeRecoilEyeInfluence);
        }
        // 目を合わせる基準は、レンズの中心ではなく、照準の目印(ADS で目の正面に置く点)。
        // 目印とレンズの中心が少しずれていても、構え終わったときの目のズレが 0 になる(最初からケラレが出ない)
        if (weaponSystem != null && weaponSystem.TryGetSightWorld(out Vector3 sightWorld))
        {
            Vector3 markRel = sightWorld - lens.position;
            eye.x -= Vector3.Dot(markRel, lens.right);
            eye.y -= Vector3.Dot(markRel, lens.up);
        }
        EyeOffset = eye;

        activeTime += Time.deltaTime;

        // 構える途中でレンズの見かけの大きさが変わるので、ときどき解像度を見直す
        if (Time.time >= nextResolutionCheck)
        {
            nextResolutionCheck = Time.time + 0.25f;
            UpdateScopeResolution(eyeCamera, false);
        }

        Vector2 lat = new Vector2(eye.x, eye.y);
        float reliefError = eye.z - reliefBase;

        float lensWidth = Mathf.Max(lens.lossyScale.x, 1e-4f);

        // ---- 視差(任意): gain が0なら無効 = レティクルは映像に固定。上げると「ターゲット距離とパララックス調整距離の差」に応じてずれる ----
        UpdateTargetDistance();
        // 今の目の距離で視野角を決める。目が近いほどレンズが大きく見えるので、視野角も広げて、倍率を一定に保つ
        // (目を寄せると、同じ倍率のまま、見える範囲が広がる)
        ApplyScopeFov(eye.z);
        float tanHalf = currentScopeTanHalf;
        float angular = 1f / Mathf.Max(data.scopeParallaxFreeDistance, 0.1f) - invTargetDistance;
        // アイボックスの外では映像自体が欠けて見えなくなるので、視差に使う目のズレはアイボックスまでに制限する
        // (斜めから見たときに、レティクルが何センチ分もずれて張り付くのを防ぐ)
        Vector2 latForParallax = Vector2.ClampMagnitude(lat, Mathf.Max(data.scopeEyeBox, 1e-4f));
        Vector2 parallaxShift = latForParallax * angular * data.scopeParallaxGain / (2f * tanHalf);
        parallaxShift = Vector2.ClampMagnitude(parallaxShift, Mathf.Max(data.scopeParallaxMax, 0f));
        Vector2 reticleShift = parallaxShift;

        // ---- 筒の奥行き: 視線の傾きに応じて、奥の円(映像とレティクルは一緒に動く)がずれる ----
        Vector2 viewTan = Vector2.ClampMagnitude(lat / Mathf.Max(eye.z, 0.02f), 1f);
        Vector2 tubeShift = viewTan * (data.scopeTubeDepth / lensWidth);
        reticleShift = Vector2.ClampMagnitude(reticleShift, 0.5f);
        reticleShift += new Vector2(data.reticleOffsetX, data.reticleOffsetY);   // 手動オフセット(UV。制限の対象外)

        // ---- アイボックス: 目が横にズレた側へ明るい円が動き、反対の縁が三日月状に暗くなる ----
        float eyeBox = Mathf.Max(data.scopeEyeBox, 1e-4f);

        Vector2 eyeN = Vector2.ClampMagnitude(lat / eyeBox, 1f);
        float mask = Mathf.Clamp(data.maskRadius, 0.1f, 0.5f);

        // ---- アイレリーフ: 近すぎ/遠すぎで見える円が縮む ----
        float err = Mathf.Clamp01(Mathf.Abs(reliefError) / Mathf.Max(data.scopeEyeReliefTolerance, 1e-4f));

        lensMaterial.SetVector("_ReticleShift", reticleShift);
        ReticleShift = reticleShift;
        lensMaterial.SetVector("_TubeShift", tubeShift);
        // レティクルは映像に対して一定の大きさ: 基準距離での視野 ÷ 今の視野
        lensMaterial.SetFloat("_ReticleZoom", ReferenceTanHalf() / currentScopeTanHalf);
        lensMaterial.SetVector("_ImageShift", tubeShift * data.scopeImageShiftGain);   // 映像(とレティクル)のずれ。奥の円とは別に向きを変えられる

        float tiltDeg = Mathf.Atan(viewTan.magnitude) * Mathf.Rad2Deg;   // 視線がレンズの軸から傾いた角度(デバッグ表示用)
        TiltDegrees = tiltDeg;

        if (traceLog && traceCount < 120 && Time.time >= nextTraceTime)
        {
            nextTraceTime = Time.time + 0.2f;
            traceCount++;
            Debug.Log($"[PipScope追跡] t={activeTime:F2}s 目のズレ 横={eye.x * 1000f:F1}mm 縦={eye.y * 1000f:F1}mm " +
                      $"目とレンズ={eye.z * 100f:F1}cm | 基準(レリーフ)={reliefBase * 100f:F1}cm | " +
                      $"傾き={tiltDeg:F1}° | 筒のずれ UV=({tubeShift.x:F2},{tubeShift.y:F2}) | アイボックス={data.scopeEyeBox * 1000f:F0}mm");
        }
        // 目が寄った側の縁が暗くなる(明るい円は、反対方向へ動く)。反対側には筒の内側が見える
        lensMaterial.SetVector("_VigShift", -eyeN * mask * 0.5f * data.scopeVignetteShiftGain);
        lensMaterial.SetFloat("_VigScale", Mathf.Lerp(1f, data.scopeEyeReliefMinScale, err));
    }

    /// <summary>スコープカメラの正面にある物までの距離(自分自身は除外)。急変しないよう平滑化。</summary>
    private void UpdateTargetDistance()
    {
        float dist = 1000f;
        int n = Physics.RaycastNonAlloc(scopeCamera.transform.position, scopeCamera.transform.forward,
            hitBuffer, 1000f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = hitBuffer[i].collider;
            if (c.transform.IsChildOf(transform)) continue;                                   // 自分
            if (c.GetComponentInParent<Projectile>() != null || c.GetComponentInParent<ShellCasing>() != null) continue;   // 弾・薬莢
            if (hitBuffer[i].distance < dist) dist = hitBuffer[i].distance;
        }
        targetDistance = dist;
        // 距離そのものではなく「1/距離」をなめらかにする。壁と空の境目をまたいでも、レティクルがぴくっと跳ねない
        invTargetDistance = Mathf.Lerp(invTargetDistance, 1f / Mathf.Max(dist, 0.1f), 1f - Mathf.Exp(-3f * Time.deltaTime));
    }
}
