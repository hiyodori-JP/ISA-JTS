using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// ボットの頭脳(状態機械)。BotPerception が見聞きしたことを読んで、動いて、撃つ。
///   Idle        … 持ち場の近くを歩き回る。ときどき立ち止まって、あたりを見る
///   Investigate … 聞こえた音のした場所へ、確かめに行く。近づいたら、しゃがんで慎重に進む
///   Combat      … 敵が見えている。狙って、撃つ。遠ければ走って近づき、構え(ADS)、姿勢を低くし、ときどき横へ動く
///   Search      … 敵を見失った。最後に見た場所へ向かい、あたりを見回す
///   Treat       … 出血している。敵が見えないときに、止まって、包帯を巻く(敵が見えたら、中断)
///   Down        … 死亡・気絶(ラグドールになっている)。何もしない
/// 人間らしさ: ボットごとに、反応・狙い・足の速さが少しずつ違う / 撃たれると、ひるむ / 弾がかすめると、身を低くして、警戒する /
/// 脚の骨折・大量出血で、遅くなる / 向きが合うまで、歩き出さない / 狙いが、ふらつく / 倒した敵の場所へは、行かない。
/// 遮蔽物の利用・分隊行動・蘇生は、まだ無い。
/// 移動は NavMeshAgent(向きは、ここで回す)。撃つのは BotWeapon。アニメーションは BotAnimation が、ここの状態を読む。
/// </summary>
[RequireComponent(typeof(NavMeshAgent))]
[RequireComponent(typeof(Team))]
[RequireComponent(typeof(BotPerception))]
[RequireComponent(typeof(BotWeapon))]
public partial class BotBrain : MonoBehaviour
{
    public enum State { Idle, Investigate, Combat, Search, Treat, Retreat, Down }

    [Header("=== 能力(それぞれ 1 = 弱い 〜 10 = 強い) ===")]
    [Tooltip("射撃精度: 狙いのばらつき・手の震え・動きながらの精度・ADS の効き")]
    [Range(1, 10)] public int marksmanship = 5;
    [Tooltip("照準: 狙いが定まる速さ・体を回す速さ・動く敵の先読み・撃つ前に狙いを合わせる厳しさ")]
    [Range(1, 10)] public int handling = 5;
    [Tooltip("索敵: 反応時間・見える距離・視野・近くの気づき・音の聞き取り・見失った敵の記憶")]
    [Range(1, 10)] public int awareness = 5;
    [Tooltip("度胸: 怖がりにくさ・落ち着く速さ・被弾でのひるみ・緊張/おびえ/パニックの境目")]
    [Range(1, 10)] public int composure = 5;
    [Tooltip("戦術: 横へ動く頻度・しゃがむ/伏せる距離・探す粘り・慎重さ・撃たれたあとの身の低さ")]
    [Range(1, 10)] public int tactics = 5;
    [Tooltip("機動: 足の速さ・加速・姿勢を変える速さ")]
    [Range(1, 10)] public int mobility = 5;
    [Tooltip("規律: 連射の長さと間・リロードの早さ・手当ての早さ・狙いが定まるまで撃たない")]
    [Range(1, 10)] public int discipline = 5;
    [Tooltip("能力の表(BotSkillData)。空なら、エディタでは自動で探す")]
    public BotSkillDef skillDef;
    [Tooltip("オフにすると、能力を使わず、下の戦闘・警戒の値と BotPerception・BotFear の値を、そのまま使う")]
    public bool useSkillLevel = true;
    [Tooltip("遠い敵には、狙いの定まりがこの割合に届くまで撃たない(0 = すぐ撃つ)。能力(規律)で決まる")]
    [Range(0f, 1f)] public float holdFireUntilSettled = 0.35f;

    [Header("=== プレイヤーと同じ動き ===")]
    [Tooltip("プレイヤーの設定(PlayerData)。速さ・加速・構え中の遅さ・横/後ろ向きの遅さを、プレイヤーと同じにする。空なら、エディタでは自動で探す")]
    public PlayerDef playerDef;
    [Tooltip("プレイヤーの値を使う(オフなら、下の速さを、そのまま使う)")]
    public bool usePlayerValues = true;
    [Tooltip("しゃがむ・伏せる、になる距離(m)。それより遠い敵には、低い姿勢で撃つ")]
    public float crouchMinRange = 30f;
    public float proneMinRange = 90f;
    [Tooltip("撃たれてから、この時間(秒)は、しゃがんだままでいる")]
    public float hitCrouchTime = 5f;
    [Tooltip("姿勢を変えるのにかかる時間(秒)。その間は撃てない")]
    public float stanceChangeTime = 0.7f;

    [Header("=== 移動 ===")]
    public float walkSpeed = 2.8f;
    public float runSpeed = 5f;
    public float crouchSpeed = 1f;
    public float proneSpeed = 0.4f;
    [Tooltip("構えている(ADS)間の、速さの倍率(プレイヤーの値を使うときは、上書きされる)")]
    public float adsMoveFactor = 0.4f;
    [Tooltip("横向き・後ろ向きに動くときの、速さの倍率")]
    public float strafeFactor = 0.8f;
    public float backwardFactor = 0.6f;
    [Tooltip("体を回す速さ(度/秒)")]
    public float turnSpeed = 240f;
    [Tooltip("待機中に歩き回る範囲(m。出発した場所が中心。0 ならその場で待つ)")]
    public float patrolRadius = 15f;
    public Vector2 patrolWait = new Vector2(2f, 6f);

    [Header("=== 戦闘 ===")]
    [Tooltip("この距離(m)より遠いと、近づく")]
    public float maxEngageRange = 60f;
    [Tooltip("この距離(m)より近いと、止まって撃つ(近づかない)")]
    public float minEngageRange = 12f;
    [Tooltip("ときどき横へ動く間隔(秒)。0 なら動かない")]
    public Vector2 strafeInterval = new Vector2(2f, 5f);
    public float strafeDistance = 3f;
    [Tooltip("体が、この角度(度)以内に敵のほうを向いたら、撃つ")]
    public float fireAngle = 12f;
    [Tooltip("敵を見てから、狙いが定まるまでの時間(秒)")]
    public float aimSettleTime = 1.2f;
    [Tooltip("狙いのばらつき(度)。定まるまで → 定まったあと")]
    public float spreadUnsettled = 4f;
    public float spreadSettled = 0.6f;
    [Tooltip("この距離(m)以上離れた敵には、銃を構えて(ADS)撃つ。それより近ければ、腰だめ")]
    public float adsMinRange = 15f;
    [Tooltip("ADS で撃つときの、ばらつきの倍率")]
    [Range(0.1f, 1f)] public float adsSpreadMultiplier = 0.5f;
    [Tooltip("自分が走っているとき、ばらつきに足す倍率(速さ 1m/s あたり)")]
    public float spreadPerSpeed = 0.25f;
    [Tooltip("動く敵の、先を撃つ割合(1 = 完全に先読み)")]
    [Range(0f, 1f)] public float leadFactor = 0.7f;
    [Tooltip("1 回の連射の発数")]
    public Vector2Int burstSize = new Vector2Int(2, 5);
    [Tooltip("連射のあいだの休み(秒)")]
    public Vector2 burstPause = new Vector2(0.3f, 1.0f);
    [Tooltip("敵がいなくて、弾の残りがこの割合(マガジンの)を切ったら、リロードする")]
    [Range(0f, 1f)] public float reloadBelow = 0.3f;

    [Header("=== 警戒 ===")]
    [Tooltip("音のした場所に着いてから、あたりを見回す時間(秒)")]
    public float lookAroundTime = 3f;
    [Tooltip("調べる場所に着いたとみなす距離(m)")]
    public float arriveDistance = 1.5f;
    [Tooltip("敵を見失ってから、探し続ける時間(秒)")]
    public float searchTime = 12f;
    [Tooltip("調べる場所まで、この距離(m)以内に近づいたら、しゃがんで慎重に進む")]
    public float cautiousRange = 10f;

    [Header("=== 人間らしさ ===")]
    [Tooltip("ボットごとの、個性のばらつき(0.2 = 反応・狙い・足の速さが、±20% の範囲でばらばら)")]
    [Range(0f, 0.5f)] public float personality = 0.2f;
    [Tooltip("撃たれたときに、ひるむ時間(秒)。その間は、撃てず、ほとんど動けない")]
    public float flinchTime = 0.35f;
    [Tooltip("体の向きを、敵へ合わせるときの、ふらつき(度)。ゆっくり揺れる")]
    public float aimWander = 1.5f;
    [Tooltip("弾がかすめたとき(サプレッションのレベル)、身を低くする境目(0〜1)")]
    [Range(0f, 1f)] public float suppressedCrouchLevel = 0.4f;
    [Tooltip("持っている包帯の数。出血していて、敵が見えないとき、止まって巻く")]
    public int bandages = 3;
    [Tooltip("包帯を巻く時間(秒)")]
    public float bandageTime = 7f;
    [Tooltip("敵を見失ってから、包帯を巻き始めるまでに、待つ時間(秒)")]
    public float treatAfterUnseen = 4f;
    [Tooltip("待機中に、立ち止まって、あたりを見る間隔(秒)")]
    public Vector2 glanceInterval = new Vector2(4f, 9f);

    [Header("=== 恐怖(BotFear があるとき) ===")]
    [Tooltip("パニックのとき、逃げる距離(m)。脅威(敵・音・かすめた弾の来た向き)と、反対の向きへ")]
    public float retreatDistance = 35f;
    [Tooltip("逃げたあと、この時間(秒)は、また逃げない")]
    public float retreatCooldown = 20f;
    [Tooltip("個性(Skill)がこの値より高いボットは、パニックでも逃げずに踏みとどまる")]
    public float stubbornSkill = 1.15f;
    [Tooltip("敵が見えなくても、怖いとき、最後に見た場所へ、あてずっぽうに撃ち続ける時間(最後に見てから、秒)")]
    public float blindFireWindow = 8f;
    [Tooltip("怖いとき、あてずっぽうに撃つ、ばらつきの倍率")]
    public float blindFireSpread = 3f;

    [Header("=== 足音 ===")]
    [Tooltip("歩いているときの足音が聞こえる半径(m)。走っているときは 2 倍")]
    public float footstepRadius = 12f;
    public float strideInterval = 0.55f;

    // ---- アニメーション・デバッグ用の状態 ----
    public State Current { get; private set; } = State.Idle;
    /// <summary>平面上の移動の速さ(m/s)</summary>
    public float PlanarSpeed { get; private set; }
    /// <summary>体から見た、移動の向き(x = 右、z = 前。速さ m/s)</summary>
    public Vector3 LocalVelocity { get; private set; }
    /// <summary>敵に銃を向けている</summary>
    public bool IsAiming => AdsBlend > 0.5f;
    /// <summary>構えの進み具合(0 = 腰だめ、1 = ADS)</summary>
    public float AdsBlend { get; private set; }
    /// <summary>0 = 立ち、1 = しゃがみ、2 = 伏せ</summary>
    public int Stance { get; private set; }
    public bool IsDead => Current == State.Down;
    /// <summary>走っている(ダッシュ)</summary>
    public bool IsSprinting { get; private set; }
    /// <summary>包帯を巻いている</summary>
    public bool IsTreating => Current == State.Treat;
    /// <summary>ひるんでいる</summary>
    public bool IsFlinching => Time.time < flinchUntil;
    /// <summary>このボットの個性(1 が標準。大きいほど、反応が速く、狙いが良く、足が速い)</summary>
    public float Skill { get; private set; } = 1f;
    /// <summary>恐怖のレベル(0〜1。BotFear が無ければ 0)</summary>
    public float FearLevel => fear != null ? fear.Level : 0f;
    public bool IsRetreating => Current == State.Retreat;
    /// <summary>敵が見えないのに、あてずっぽうに撃っている</summary>
    public bool IsBlindFiring { get; private set; }
    /// <summary>「何かいる」と疑って、立ち止まって見ている(まだ敵と確信していない)</summary>
    public bool IsSuspicious { get; private set; }

    private BotFear fear;
    private float retreatReadyTime;

    private float targetSpeed;          // 状態が決めた、基本の速さ(姿勢・向き・構えの補正の前)
    private float lastSprintTime = -99f;
    private float stanceChangeUntil;
    private float lastHitTime = -99f;
    private float flinchUntil;
    private float speedScale = 1f;
    private float personalSpeed = 1f;       // 個体差による、足の速さの倍率
    private float baseAcceleration = 8f;    // 加速の基本(能力の「機動」を掛ける前)
    private bool holdCrouch;            // このフレーム、しゃがんだままでいたい(慎重に進む・身を低くする)
    private Team team;
    private float healUntil;
    private float nextGlance;
    private float glanceUntil;
    private float glanceYaw;
    private float noiseSeed;
    private Team lastTarget;
    private float freezeUntil;          // 敵を見つけて、すくんでいる間(恐怖)

    private NavMeshAgent agent;
    private BotPerception perception;
    private BotWeapon weapon;
    private Health health;
    private Suppression suppression;

    private Vector3 home;
    private float nextPatrolTime;
    private float stateEnter;
    private float lookAroundUntil = -1f;
    private float nextStrafe;
    private float aimSettle;          // 0〜1。敵が見えている間に上がる
    private int burstLeft;
    private float burstResumeTime;
    private float nextStride;

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        perception = GetComponent<BotPerception>();
        weapon = GetComponent<BotWeapon>();
        health = GetComponent<Health>();
        suppression = GetComponent<Suppression>();
        team = GetComponent<Team>();
        fear = GetComponent<BotFear>();
        agent.updateRotation = false;   // 向きは、ここで回す
        agent.autoBraking = true;
        ApplyPlayerValues();
        home = transform.position;
        noiseSeed = Random.value * 100f;
        nextGlance = Time.time + Random.Range(glanceInterval.x, glanceInterval.y);
        if (health != null) health.logHits = false;   // ボットが多いと、被弾のログがうるさい

        // 個性: 1 を中心に、ばらつかせる。反応・狙いの定まり・足の速さに効く
        Skill = 1f + Random.Range(-personality, personality);
        personalSpeed = 1f + Random.Range(-personality, personality) * 0.3f;
        speedScale = personalSpeed;
        ApplyAbilities();
    }

    /// <summary>7 つの能力を、すべて同じ値(1〜10)にする(まとめて強さを決めたいとき)</summary>
    public void SetSkillLevel(int level)
    {
        int l = Mathf.Clamp(level, 1, 10);
        marksmanship = handling = awareness = composure = tactics = mobility = discipline = l;
        ApplyAbilities();
    }

    /// <summary>
    /// 7 つの能力(1〜10)から、パラメータを決めて、このボットと、BotPerception・BotFear に入れる(BotSkillData の表)。
    /// 個体差(Skill)は、その上に掛かる。能力を変えたら、呼ぶ
    /// </summary>
    public void ApplyAbilities()
    {
        if (!useSkillLevel) return;
#if UNITY_EDITOR
        if (skillDef == null && UnityEditor.AssetDatabase.FindAssets("t:BotSkillDef").Length > 0) skillDef = BotSkillDef.Find();
#endif
        if (skillDef == null) skillDef = BotSkillDef.Find();
        var a = new BotSkillDef.Abilities
        {
            marksmanship = marksmanship, handling = handling, awareness = awareness, composure = composure,
            tactics = tactics, mobility = mobility, discipline = discipline,
        };
        BotSkillDef.Values v = skillDef.Evaluate(a);

        // 射撃精度
        spreadSettled = v.aimSpread;
        spreadUnsettled = v.aimSpreadUnsettled;
        aimWander = v.aimWander;
        spreadPerSpeed = v.spreadPerSpeed;
        adsSpreadMultiplier = v.adsSpreadMultiplier;
        // 照準(個体差で、少し上下する)
        aimSettleTime = v.aimSettleTime / Skill;
        turnSpeed = v.turnSpeed;
        leadFactor = v.leadFactor;
        fireAngle = v.fireAngle;
        // 索敵
        perception.reactionTime = v.reactionTime / Skill;
        perception.viewDistance = v.viewDistance;
        perception.fieldOfView = v.fieldOfView;
        perception.closeNoticeRadius = v.closeNoticeRadius;
        perception.hearingError = v.hearingError;
        perception.footstepNoticeChance = v.footstepNoticeChance;
        perception.memoryTime = v.memoryTime;
        perception.foveaAngle = v.foveaAngle;
        perception.peripheralSensitivity = v.peripheralSensitivity;
        perception.motionBonus = v.motionBonus;
        perception.tunnelVision = v.tunnelVision;
        perception.alertBonus = v.alertBonus;
        perception.awarenessDecay = v.awarenessDecay;
        perception.suspicionThreshold = v.suspicionThreshold;
        perception.hearingAngleBase = v.hearingAngleBase;
        perception.predictMax = v.predictMax;
        // 度胸
        flinchTime = v.flinchTime;
        if (fear != null)
        {
            fear.baseBravery = v.bravery;
            fear.calmPerSecond = v.calmPerSecond;
            fear.nervousAt = v.nervousAt;
            fear.scaredAt = v.scaredAt;
            fear.panicAt = v.panicAt;
        }
        // 戦術
        strafeInterval = v.strafeInterval;
        crouchMinRange = v.crouchMinRange;
        proneMinRange = v.proneMinRange;
        searchTime = v.searchTime;
        cautiousRange = v.cautiousRange;
        lookAroundTime = v.lookAroundTime;
        hitCrouchTime = v.hitCrouchTime;
        // 機動
        speedScale = personalSpeed * v.speedMultiplier;
        stanceChangeTime = v.stanceChangeTime;
        if (agent != null) agent.acceleration = baseAcceleration * v.accelMultiplier;
        // 規律
        burstSize = v.burstSize;
        burstPause = v.burstPause;
        reloadBelow = v.reloadBelow;
        bandageTime = v.bandageTime;
        treatAfterUnseen = v.treatAfterUnseen;
        holdFireUntilSettled = v.holdFireUntilSettled;
    }

    void OnEnable()
    {
        ISA.Core.WorldSpace.OriginShifted += OnOriginShifted;
        if (health == null) return;
        health.Died += OnDown;
        health.ConsciousnessChanged += OnConsciousness;
        health.Damaged += OnDamaged;
    }

    private void OnOriginShifted(Vector3 d) { home += d; }

    void OnDisable()
    {
        ISA.Core.WorldSpace.OriginShifted -= OnOriginShifted;
        if (health == null) return;
        health.Died -= OnDown;
        health.ConsciousnessChanged -= OnConsciousness;
        health.Damaged -= OnDamaged;
    }

    /// <summary>プレイヤーの設定から、速さ・加速などを写す</summary>
    private void ApplyPlayerValues()
    {
#if UNITY_EDITOR
        if (playerDef == null) playerDef = UnityEditor.AssetDatabase.LoadAssetAtPath<PlayerDef>("Assets/ISA/Data/PlayerData.asset");
#endif
        if (!usePlayerValues || playerDef == null) return;
        walkSpeed = playerDef.walkSpeed;
        runSpeed = playerDef.sprintSpeed;
        crouchSpeed = playerDef.crouchSpeed;
        proneSpeed = playerDef.proneSpeed;
        adsMoveFactor = playerDef.adsMoveSpeedMultiplier;
        strafeFactor = playerDef.strafeSpeedMultiplier;
        backwardFactor = playerDef.backwardSpeedMultiplier;
        baseAcceleration = playerDef.acceleration;
        agent.acceleration = baseAcceleration;
    }

    private void OnConsciousness(bool unconscious) { if (unconscious) OnDown(); }

    private void OnDown()
    {
        Current = State.Down;
        if (agent != null && agent.enabled) { if (agent.isOnNavMesh) agent.ResetPath(); agent.enabled = false; }
    }

    private void OnDamaged(float amount, BodyPart? part, float pain)
    {
        if (Current == State.Down) return;
        lastHitTime = Time.time;
        flinchUntil = Time.time + flinchTime * Random.Range(0.7f, 1.3f);   // 撃たれると、ひるむ
        aimSettle *= 0.4f;                                                   // 狙いが、乱れる
        perception.NotifyHit();
    }

    void Update()
    {
        if (Current == State.Down) return;
        if (health != null && (!health.IsAlive || health.IsUnconscious)) { OnDown(); return; }
        if (!agent.isOnNavMesh) return;   // NavMesh の上に、まだいない(焼いていない・置いた場所が外れている)

        holdCrouch = false;
        Think();
        if (Current != State.Combat)
        {
            if (AdsBlend > 0f) AdsBlend = Mathf.MoveTowards(AdsBlend, 0f, Time.deltaTime / 0.2f);   // 戦闘が終わったら、銃を下ろす
            // 慎重に進む・手当て・身を低くしている間は、しゃがむ。それ以外は、立つ
            if (holdCrouch || Current == State.Treat) { if (Stance == 0 && Time.time >= stanceChangeUntil) SetStance(1); }
            else if (Stance != 0 && Time.time >= stanceChangeUntil) SetStance(0);
        }
        UpdateBodyHeight();
        UpdateRotation();
        ApplySpeed();
        UpdateMotionInfo();
        EmitFootsteps();
    }
}
