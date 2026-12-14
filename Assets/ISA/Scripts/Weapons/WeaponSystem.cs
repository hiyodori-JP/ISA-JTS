using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 武器まわり全部: 装備・切り替え・射撃・リロード・弾薬・反動・スウェイ・ビューモデルの姿勢。
/// プレイヤーの状態は FpsPlayer から読み、スコープは PipScope に任せる。
/// </summary>
[RequireComponent(typeof(FpsPlayer))]
public partial class WeaponSystem : MonoBehaviour
{
    public enum WeaponState { Idle, Switching, Reloading, Attaching }

    [Header("=== 武器 ===")]
    public WeaponDef[] weapons;
    [Tooltip("武器モデルの親。Start でプレイヤー直下に配置し直す")]
    public Transform weaponHolder;
    public Vector3 holderLocalPosition = new Vector3(0f, 0.6f, 0f);

    [Header("=== 武器切り替え(数字キー) ===")]
    [Tooltip("キーを押してから持ち替わるまでの時間(秒)")]
    public float switchDelay = 0.25f;
    [Tooltip("持ち替えてから次に切り替えられるまでの時間(秒)")]
    public float switchCooldown = 0.5f;

    // ---------------- 外部公開 ----------------
    public WeaponDef CurrentWeaponData { get; private set; }
    public WeaponState State { get; private set; } = WeaponState.Idle;
    public FireMode CurrentFireMode { get; private set; }
    public int CurrentIndex { get; private set; }
    public Transform WeaponTransform { get; private set; }
    public int TotalAmmo
    {
        get
        {
            int total = HasChamberedRound ? 1 : 0;
            if (mags != null) foreach (var m in mags) total += m.currentAmmo;
            return total;
        }
    }

    public System.Action OnWeaponFired;

    /// <summary>UI用: 現在のマガジンを先頭に、残りは弾数の多い順に並べる。</summary>
    public List<Magazine> GetSortedMagazines()
    {
        var sorted = new List<Magazine>();
        if (mags == null || mags.Count == 0) return sorted;
        sorted.AddRange(mags);
        sorted.RemoveAt(magIndex);
        sorted.Sort((a, b) => b.currentAmmo.CompareTo(a.currentAmmo));
        sorted.Insert(0, mags[magIndex]);
        return sorted;
    }

    // ---------------- 内部 ----------------
    private class AmmoState
    {
        public WeaponInstance inst;      // 銃の中身(薬室・ボルト・差さっているマガジン)
        public List<Magazine> mags;      // 持っているマガジン(差さっているものも、抜いて手に持っているものも)
        public int index;                // 今のマガジンの番号
    }

    private FpsPlayer player;
    private PipScope scope;
    private AudioSource sfx;

    private GameObject model;
    private Transform firePoint;
    private Transform ejectionPort;
    private Transform leftGrip, rightGrip;   // 武器モデル内の握りの目印(任意)
    private Light muzzleLight;
    private float muzzleLightOffTime;
    private Collider[] ownColliders;
    private AmmoState[] ammoStates;
    private List<Magazine> mags;
    private int magIndex;
    private int modeIndex;

    private float nextFireTime;
    private int burstRemaining;
    private AudioSource mechSfx;      // 自分の銃の機関部の音(銃声の音量で鳴らす)
    private AudioSource adsSfx;       // 覗き込みの音(銃の位置から鳴らす)
    private float switchTimer;
    private int pendingIndex = -1;
    private float switchCooldownTimer;
    private bool wasAiming;

    // 反動
    private int shotCount;
    private int tracerRoundCounter;   // 撃った弾の数(何発かに 1 発の曳光弾を決める)
    private WeaponParts parts;        // 銃の部品(トリガー・ボルト・ボルトストップ)の動き
    private float lastShotTime = -10f;

    // 着地・姿勢変更の検出(揺れの中身は WeaponSystem.Motion.cs)
    private bool wasGrounded = true;
    private float lastAirVerticalSpeed;
    private FpsPlayer.PlayerState lastStance = FpsPlayer.PlayerState.Stand;
    private Vector3 autoPivot;                       // 銃モデルの一番後ろ(武器のローカル座標)
    private Vector3 lastPosePos, lastPoseRot, lastBaseRot;   // 直近の最終ポーズ(反動を含む)と、動きを足す前の基本の向き

    // 照準の目印(ADS位置の自動合わせ / ゼロイン用)
    private bool hasSight;
    // ADS の銃の前後の位置。最初は WeaponDef.adsForwardPositionOffset。PageUp / PageDown で実行中に変えられる
    private float adsForwardRuntime = -1f;
    private float adsForwardToastUntil;
    /// <summary>今の ADS の銃の前後の位置(m)。実行中の調整後の値</summary>
    public float AdsForwardOffset => adsForwardRuntime >= 0f ? adsForwardRuntime : (CurrentWeaponData != null ? CurrentWeaponData.adsForwardPositionOffset : 0.1f);
    private float adsSightHeight = 0.06f;            // 目印が無い武器で、ADS のときに測った、銃口から見たカメラの高さ
    private Vector3 sightLocal;                    // 目印の位置(武器モデルのローカル座標)
    private Transform sightMark;                   // 目印のオブジェクト(再生中に動かしても、毎フレーム読み直す)
    private float adsEyeToSight;                   // 構えたとき、頬付け前の目から照準の目印までの距離(m)

    // スウェイ / ポーズ
    /// <summary>ADS の出入りの進み具合(0 = 腰だめ, 1 = ADS)。視野(FOV)の変化も、これに合わせて、銃と同じ動きにする</summary>
    public float AimBlend => aimBlend;
    /// <summary>最後に撃ってからの時間(秒)。撃った瞬間の画面効果(色収差など)に使う</summary>
    public float TimeSinceLastShot => Time.time - lastShotTime;
    private float aimBlend;           // 0 = 腰だめ, 1 = ADS(0〜1 に収めた値。他の計算に使う)
    private float aimBlendRaw;        // 行き過ぎ(オーバーシュート)で 0〜1 の外に出る値。構えの位置の補間にだけ使う
    private float aimBlendVel;
    private float aimStage, aimStageVel;   // ならした目標(2段構えの1段目)

    // ADS の出入りの『着地のずれ』と『微調整』
    private Vector3 aimErrGoalPos, aimErrGoalRot;         // 切り替えの瞬間に決めた、着地のずれ
    private Vector3 aimErrCarryPos, aimErrCarryRot;       // 切り替えの瞬間に出ていた、前のずれ(新しい動きの間に、なめらかに消える)
    private float aimErrStartBlend;                        // 切り替えの瞬間の、構えの進み具合
    private Vector3 aimErrPos, aimErrRot, aimErrPosVel, aimErrRotVel;   // 実際に足しているずれ
    private bool lastAdsForError, aimErrIsIn;
    private float aimErrTime, aimErrScale, aimErrScaleVel, aimErrStage, aimErrStageVel;
    private float breathPhase;

    // ダッシュ直後
    private float lastSprintTime = -10f;

    /// <summary>武器の親がカメラ自身(またはカメラの親)か。そうなら武器は何もしなくてもカメラに追従する</summary>
    private bool HolderIsCamera
    {
        get
        {
            if (weaponHolder == null) return false;
            if (weaponHolder.GetComponent<Camera>() != null) return true;
            Camera cam = player != null ? player.PlayerCamera : null;
            return cam != null && cam.transform.IsChildOf(weaponHolder);
        }
    }

    /// <summary>
    /// 射撃の反動だけが原因で、レンズ(ワールド座標 lensWorldPosition)が動いた量を、ワールド座標のベクトルで返す。
    /// スコープの目のズレから、反動ぶんを差し引くのに使う。
    /// </summary>
    public Vector3 LensRecoilDisplacementWorld(Vector3 lensWorldPosition)
    {
        if (WeaponTransform == null || CurrentWeaponData == null || weaponHolder == null) return Vector3.zero;

        // レンズの位置を武器の根元から見た座標にして、武器の拡大率を掛け直す(ホルダーから見た大きさにする)
        Vector3 lensInWeapon = WeaponTransform.InverseTransformPoint(lensWorldPosition) * CurrentWeaponData.weaponScale;

        // 反動の回転を抜いたときの、回転の軸による位置の補正も取り除く
        Vector3 pivot = EffectivePivot * CurrentWeaponData.weaponScale;
        Vector3 pivotShift = Vector3.zero;
        if (pivot != Vector3.zero)
            pivotShift = Quaternion.Euler(lastPoseRot - recoil.rot) * pivot - Quaternion.Euler(lastPoseRot) * pivot;

        Vector3 withRecoil = lastPosePos + Quaternion.Euler(lastPoseRot) * lensInWeapon;
        Vector3 withoutRecoil = (lastPosePos - recoil.pos + pivotShift) + Quaternion.Euler(lastPoseRot - recoil.rot) * lensInWeapon;
        return weaponHolder.TransformVector(withRecoil - withoutRecoil);
    }

    /// <summary>疲労度 0(元気)〜1(スタミナ切れ)。この武器の fatigueCurve で決まる</summary>
    public float Fatigue => CurrentWeaponData == null ? 0f
        : Mathf.Pow(1f - player.StaminaRatio, Mathf.Max(CurrentWeaponData.fatigueCurve, 0.01f));
    /// <summary>呼吸スウェイの大きさに掛ける倍率(呼吸スウェイだけに適用)。スタミナが減るほど大きい</summary>
    private CombatCondition condition;
    /// <summary>腕の負傷・超瀕死・サプレッション・緊張による、呼吸ブレの倍率。1 = 影響なし</summary>
    private float BreathDebuff => condition != null ? condition.BreathSwayScale : 1f;
    // 負傷・サプレッションの倍率は、当たった瞬間・時間切れの瞬間に、一気に変わる。そのまま使うと、銃が一瞬でずれる(ガクッ)ので、なめらかに追う
    private float moveSwayDebuffSmooth = 1f;
    private float moveStanceSmooth = 1f;
    private float breathScaleSmooth = -1f;
    /// <summary>腕の負傷・超瀕死・サプレッションによる、歩き・マウスのブレの倍率。1 = 影響なし</summary>
    private float MoveSwayDebuff => moveSwayDebuffSmooth;

    public float SwayFatigueScale => CurrentWeaponData == null ? 1f : Mathf.Lerp(1f, CurrentWeaponData.fatigueSwayMultiplier, Fatigue);
    /// <summary>呼吸の速さの倍率。スタミナが減るほど速い</summary>
    public float BreathRateScale => (CurrentWeaponData == null ? 1f : Mathf.Lerp(1f, CurrentWeaponData.fatigueBreathRateMultiplier, Fatigue)) * (condition != null ? condition.BreathRateBoost : 1f);

    /// <summary>
    /// 手の握り位置(ワールド座標)。武器モデル内の Socket_Hand_Left / Socket_Hand_Right があればそれ、
    /// なければ武器データの leftHandGripOffset / rightHandGripOffset を、武器の姿勢から割り出す。
    /// </summary>
    public bool TryGetGrip(bool left, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (WeaponTransform == null || CurrentWeaponData == null) return false;

        Transform mark = left ? leftGrip : rightGrip;
        if (mark != null)
        {
            position = mark.position;
            rotation = mark.rotation;
            return true;
        }

        Vector3 offset = left ? CurrentWeaponData.leftHandGripOffset : CurrentWeaponData.rightHandGripOffset;
        position = WeaponTransform.TransformPoint(offset);
        rotation = WeaponTransform.rotation;
        return true;
    }

    // デバッグ表示用
    public int MagazineAmmo => InsertedMagazine != null ? InsertedMagazine.currentAmmo : 0;
    public int MagazineCount => mags != null ? mags.Count : 0;
    public int ShotCount => shotCount;
    public float SprintToFireRemaining =>
        CurrentWeaponData != null ? Mathf.Max(0f, CurrentWeaponData.sprintToFireDelay - (Time.time - lastSprintTime)) : 0f;
    // 揺れの人間らしさ(1歩・1呼吸ごとのばらつき)
    private int lastStepIndex = int.MinValue;
    private float stepVar = 1f, stepVarTarget = 1f, footBias, footBiasSmooth;
    private int lastBreathIndex = int.MinValue;
    private float breathAmpVar = 1f, breathAmpTarget = 1f, breathRateVar = 1f;
    private Vector3 prevLocalMoveVelocity;           // 加速度の計算用(体から見た前フレームの移動速度)
    private float prevLean;

    // ============================================================
    void Start()
    {
        player = GetComponent<FpsPlayer>();
        scope = GetComponent<PipScope>();
        condition = GetComponent<CombatCondition>();

        // 銃の操作音・ADS の音(耳元。位置なし)と、機関部の音。音の種類の音量は、SoundChannel が合わせる
        sfx = CreateEarSource("WeaponAudio", SoundCategory.Foley);
        mechSfx = CreateEarSource("GunMechanicalAudio", SoundCategory.Guns);
        adsSfx = CreateGunSource("AdsAudio");

        // 武器の親(weaponHolder)がカメラ自身なら、武器は最初からカメラの子として動く。
        // この場合、親の位置は FpsPlayer(カメラの高さ・リーン・揺れ)が決めるので、ここでは動かさない。
        if (weaponHolder != null && !HolderIsCamera)
        {
            weaponHolder.SetParent(transform);
            weaponHolder.localPosition = holderLocalPosition;
            weaponHolder.localRotation = Quaternion.identity;
            weaponHolder.localScale = Vector3.one;
        }

        ammoStates = new AmmoState[weapons.Length];
        for (int i = 0; i < weapons.Length; i++) ammoStates[i] = new AmmoState();
        InitAttachments();
        InitActions();
        if (weapons.Length > 0) Equip(0);
        if (GetComponent<InventoryScreen>() == null) gameObject.AddComponent<InventoryScreen>();   // インベントリの画面(Tab)
    }

    void OnDestroy()
    {
        OnDestroyAttachments();
    }

    void Update()
    {
#if UNITY_EDITOR
        SyncEffectiveData();   // 再生中に武器データを書き換えたら、アタッチメント込みの写しにも反映する
#endif
        if (CurrentWeaponData == null) return;
        var data = CurrentWeaponData;

        HandleSwitchInput();
        UpdateSwitchTimers();

        bool busy = State != WeaponState.Idle;
        if (!busy && FpsInput.ReloadPressed) StartReload();
        if (FpsInput.FireModePressed) CycleFireMode();
        UpdateActions();   // リロード・付け外しの進行(ダッシュで中断)
        if (Time.time - lastShotTime > data.recoilResetDelay) shotCount = 0;

        if (player.State == FpsPlayer.PlayerState.Sprint) lastSprintTime = Time.time;

        HandleShooting();
        if (parts != null) parts.SetAmmo(CurrentMag != null ? CurrentMag.currentAmmo : 0, CurrentMag != null ? CurrentMag.maxCapacity : data.magazineSize);   // フォロワーの高さ
        if (parts != null) parts.SetTrigger(FpsInput.FireHeld && State == WeaponState.Idle);   // トリガーを引いている
        HandleAimChange();

        if (muzzleLight != null && muzzleLight.enabled && Time.time >= muzzleLightOffTime)
            muzzleLight.enabled = false;
    }

    void LateUpdate()
    {
        FollowCamera();
        if (CurrentWeaponData == null || WeaponTransform == null) return;
        UpdatePose();
        FollowGunSources();
    }

    /// <summary>
    /// 武器全体をカメラに固定する。視点の上下、リーンの横移動と傾き、しゃがみの高さ、頭の揺れ、
    /// 着地の沈みが、すべて武器にも同じように伝わる。
    /// 直立・リーンなし・視線が水平のときは、これまでと同じ位置(holderLocalPosition)になる。
    /// </summary>
    private void FollowCamera()
    {
        Camera cam = player != null ? player.PlayerCamera : null;
        if (cam == null || weaponHolder == null) return;
        if (HolderIsCamera) return;   // すでにカメラの子(またはカメラ自身)なので、カメラの動きにそのまま追従する

        Vector3 camPos = cam.transform.localPosition;     // プレイヤーから見たカメラの位置
        Quaternion camRot = cam.transform.localRotation;  // 視点の上下・反動・リーンの傾き
        weaponHolder.localPosition = camPos + camRot * (holderLocalPosition - player.CameraRestPosition);
        weaponHolder.localRotation = camRot;
    }

    // ============================================================
    // 武器切り替え
    // ============================================================
    private void HandleSwitchInput()
    {
        if (pendingIndex >= 0 || switchCooldownTimer > 0f || weapons.Length == 0) return;

        int slot = FpsInput.WeaponSlotPressed;
        if (FpsInput.NextWeaponPressed) slot = (CurrentIndex + 1) % weapons.Length;
        if (slot < 0 || slot >= weapons.Length || slot == CurrentIndex) return;

        runner.Interrupt();   // リロード・付け外しの途中なら中断する(実行済みの手順の結果は残る)
        pendingIndex = slot;
        switchTimer = switchDelay;
        PlayHandling(CurrentWeaponData != null ? CurrentWeaponData.holsterSound : null);
        State = WeaponState.Switching;
        burstRemaining = 0;
        player.ForceStopAiming();
        player.AimLocked = true;
    }

    private void UpdateSwitchTimers()
    {
        if (pendingIndex >= 0)
        {
            switchTimer -= Time.deltaTime;
            if (switchTimer <= 0f)
            {
                int index = pendingIndex;
                pendingIndex = -1;
                Equip(index);
                PlayHandling(CurrentWeaponData != null ? CurrentWeaponData.drawSound : null);
                switchCooldownTimer = switchCooldown;
            }
        }
        else if (switchCooldownTimer > 0f)
        {
            switchCooldownTimer -= Time.deltaTime;
        }
    }

    private void Equip(int index)
    {
        if (index < 0 || index >= weapons.Length || weapons[index] == null) return;

        SaveAmmo();
        CurrentIndex = index;
        CurrentWeaponData = EffectiveData(index);   // 武器データの写し(アタッチメントの性能を掛けたもの)
        RefreshEffectiveData(index);
        if (CurrentWeaponData != null) GunshotAcoustics.Prewarm(CurrentWeaponData.fireSound, CurrentWeaponData.fireSoundFar);   // 残響の音を、撃つ前に作っておく(最初の 1 発で止まらないように)
        LoadAmmo();

        modeIndex = 0;
        CurrentFireMode = CurrentWeaponData.DefaultFireMode;
        State = WeaponState.Idle;
        burstRemaining = 0;
        shotCount = 0;
        recoil.Clear();
        jolt.Clear();
        sway.Clear();
        if (player != null)
        {
            // 持ち替えた瞬間に、着地や姿勢変更の揺れが出ないように、今の状態を覚え直す
            wasGrounded = player.IsGrounded;
            lastStance = player.State == FpsPlayer.PlayerState.Sprint ? FpsPlayer.PlayerState.Stand : player.State;
        }
        aimBlend = aimBlendRaw = aimBlendVel = aimStage = aimStageVel = headProgress = 0f;
        aimErrPos = aimErrRot = aimErrPosVel = aimErrRotVel = aimErrGoalPos = aimErrGoalRot = Vector3.zero;
        aimErrScale = aimErrStage = aimErrScaleVel = aimErrStageVel = 0f;
        lastAdsForError = false;   // 持ち替え時は ADS が解除される
        wasAiming = false;
        player.AimLocked = false;
        player.ForceStopAiming();

        BuildWeaponModel();
    }

    /// <summary>武器のモデルを作る(アタッチメントも付ける)。持ち替えたときと、アタッチメントを変えたときに呼ぶ</summary>
    private void BuildWeaponModel()
    {
        if (model != null) Destroy(model);
        model = Instantiate(CurrentWeaponData.weaponPrefab, weaponHolder);
        WeaponTransform = model.transform;
        // 見た目用のモデルに物理の当たり判定は不要。残すと、体(CharacterController)を押してカメラの位置が狂う
        foreach (Collider weaponCollider in model.GetComponentsInChildren<Collider>(true))
            weaponCollider.enabled = false;
        WeaponTransform.localScale = Vector3.one * CurrentWeaponData.weaponScale;
        WeaponTransform.localPosition = CurrentWeaponData.aimOffset.hipPosition;
        WeaponTransform.localRotation = Quaternion.Euler(CurrentWeaponData.aimOffset.hipRotationOffset);

        SpawnAttachments(model, loadouts != null ? loadouts[CurrentIndex] : null, attachmentInstances);
        firePoint = FindInAttachments("FirePoint");   // 銃口のアタッチメント(サプレッサーなど)に銃口の目印があれば、そちら
        if (firePoint == null) firePoint = FindDeep(WeaponTransform, "FirePoint");
        ejectionPort = FindDeep(WeaponTransform, "EjectionPort");
        leftGrip = FindDeep(WeaponTransform, SocketLeftHand) ?? FindDeep(WeaponTransform, "LeftHandGrip");   // 前の名前も探す
        rightGrip = FindDeep(WeaponTransform, SocketRightHand) ?? FindDeep(WeaponTransform, "RightHandGrip");
        // 銃の部品の動き(トリガー・ボルト・ボルトストップ)。弾が無ければ、ボルトは後ろで止まっている
        parts = model.GetComponent<WeaponParts>();
        if (parts == null) parts = model.AddComponent<WeaponParts>();
        parts.Bind(CurrentWeaponData, BoltLocked, !MagazineInserted);   // 持ち替えても、弾切れの状態・マガジンを抜いた状態は続く
        parts.SetFireMode(CurrentFireMode, true);
        ResolveSight();
        adsForwardRuntime = CurrentWeaponData.adsForwardPositionOffset;   // 持ち替えたら、設定値に戻る
        autoPivot = ComputeStockPivot();
        ownColliders = GetComponentsInChildren<Collider>(true);
        CreateMuzzleLight();
        if (scope != null) scope.Bind(model, CurrentWeaponData);
    }

    // デバッグ表示用: 照準の目印が何から決まったか
    public string SightSource { get; private set; } = "なし";
    public bool HasSight => hasSight;
    /// <summary>照準の目印(ADS で目の正面に合わせる点)のワールド位置。無ければ false</summary>
    public bool TryGetSightWorld(out Vector3 position)
    {
        position = Vector3.zero;
        if (!hasSight || sightMark == null) return false;
        position = sightMark.position;
        return true;
    }
    public Vector3 SightLocal => sightLocal;

    /// <summary>
    /// ADS の頬付けで、頭(カメラ)を動かす量(カメラから見た向き)。FpsPlayer が、次のフレームで、カメラをこの分だけ動かす。
    /// 構える動きが Ads Head Start を超えてから、銃のほうへ寄っていく
    /// </summary>
    public Vector3 AdsHeadTarget { get; private set; }
    /// <summary>調査用: 頬付け前の目から照準の目印までの距離(m)と、照準器の距離(m。照準器でなければ −1)</summary>
    public float DebugEyeToSight => adsEyeToSight;
    public float DebugSightEyeDistance { get; private set; } = -1f;
    private float headProgress;   // 頭を銃へ寄せる動きの進み具合(0〜1)。時間で一定の速さで進む
    /// <summary>頭が銃に寄っている割合(0 = 腰だめ、1 = 寄り切った)。ADS の腰曲げ(FpsPlayer)も、これで混ぜる</summary>
    public float AdsHeadWeight { get; private set; }

    private static Transform FindDeep(Transform root, string name)
    {
        if (string.Equals(root.name, name, System.StringComparison.OrdinalIgnoreCase)) return root;
        foreach (Transform child in root)
        {
            Transform found = FindDeep(child, name);
            if (found != null) return found;
        }
        return null;
    }
}
