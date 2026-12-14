using UnityEngine;

/// <summary>
/// ボットの設定をまとめたデータアセット(ISA/Data の BotData)。Create → FPS → Bot Data でも作れる(メニュー Tools / FPS / Bot でも、無ければ自動で作る)。
/// ボットの BotSettings の Def 欄に入れると、ここの値が、再生の開始時と、ここを編集したときに、
/// BotBrain / BotPerception / BotFear / BotWeapon の、同じ名前・同じ型の項目へ、まとめてコピーされる(PlayerDef と同じ仕組み)。
/// 敵の兵種ごと(新兵・精鋭・狙撃手など)に、別のデータを作って入れ替えられる。
///
/// 7 つの能力(射撃精度・照準・索敵・度胸・戦術・機動・規律。それぞれ 1〜10)から決まる値は、
/// Use Skill Level がオンなら、BotSkillData の表と能力の値が、これらの値を上書きする(約 40 個のパラメータ)。細かく決めたいときは、オフにする。
///
/// この中の項目の名前・型は、各コンポーネントの同名の項目と、必ず一致させる(名前で、対応づける)。項目を足したときは、同じ名前で、両方に足す。
/// 参照(武器・データ)は、空のときは、コピーしない(コンポーネント側の値が残る)。
/// </summary>
[CreateAssetMenu(fileName = "BotData", menuName = "FPS/Bot Data")]
public class BotDef : ScriptableObject
{
    /// <summary>編集のたびに増える。BotSettings が、変わったことに気づくために使う</summary>
    [System.NonSerialized] public int version;
    void OnValidate() { version++; }

    // ============================================================
    // BotBrain
    // ============================================================
    [Header("=== 能力(それぞれ 1 = 弱い 〜 10 = 強い。これだけで、大体の強さが決まる) ===")]
    [Tooltip("射撃精度: 狙いのばらつき・手の震え・動きながらの精度・ADS の効き")]
    [Basic]
    [Range(1, 10)] public int marksmanship = 5;
    [Tooltip("照準: 狙いが定まる速さ・体を回す速さ・動く敵の先読み・撃つ前に狙いを合わせる厳しさ")]
    [Basic]
    [Range(1, 10)] public int handling = 5;
    [Tooltip("索敵: 反応時間・見える距離・視野・近くの気づき・音の聞き取り・見失った敵の記憶")]
    [Basic]
    [Range(1, 10)] public int awareness = 5;
    [Tooltip("度胸: 怖がりにくさ・落ち着く速さ・被弾でのひるみ・緊張/おびえ/パニックの境目")]
    [Basic]
    [Range(1, 10)] public int composure = 5;
    [Tooltip("戦術: 横へ動く頻度・しゃがむ/伏せる距離・探す粘り・慎重さ・撃たれたあとの身の低さ")]
    [Basic]
    [Range(1, 10)] public int tactics = 5;
    [Tooltip("機動: 足の速さ・加速・姿勢を変える速さ")]
    [Basic]
    [Range(1, 10)] public int mobility = 5;
    [Tooltip("規律: 連射の長さと間・リロードの早さ・手当ての早さ・狙いが定まるまで撃たない")]
    [Basic]
    [Range(1, 10)] public int discipline = 5;
    [Tooltip("能力の表(BotSkillData)")]
    public BotSkillDef skillDef;
    [Tooltip("オフにすると、能力を使わず、下の値(戦闘・警戒・目・耳・恐怖)を、そのまま使う")]
    [Basic]
    public bool useSkillLevel = true;
    [Tooltip("遠い敵には、狙いの定まりがこの割合に届くまで撃たない(0 = すぐ撃つ)。能力(規律)で決まる")]
    [Range(0f, 1f)] public float holdFireUntilSettled = 0.35f;

    [Header("=== 武器 ===")]
    [Tooltip("使う武器のデータ(空なら、ボットの武器のまま)")]
    [Basic]
    public WeaponDef weapon;
    public bool showModel = true;
    [Tooltip("マガジンの弾数の上限")]
    public int magazineCap = 30;
    [Tooltip("予備のマガジンの数。-1 なら、武器データの startingMagazines")]
    public int spareMagazines = -1;
    public float fallbackHeight = 1.35f;
    public float fallbackForward = 0.6f;
    public Vector3 fallbackHoldPosition = new Vector3(0.12f, 1.3f, 0.25f);

    [Header("=== プレイヤーと同じ動き ===")]
    public PlayerDef playerDef;
    public bool usePlayerValues = true;
    public float crouchMinRange = 30f;
    public float proneMinRange = 90f;
    public float hitCrouchTime = 5f;
    public float stanceChangeTime = 0.7f;

    [Header("=== 移動 ===")]
    public float walkSpeed = 2.8f;
    public float runSpeed = 5f;
    public float crouchSpeed = 1f;
    public float proneSpeed = 0.4f;
    public float adsMoveFactor = 0.4f;
    public float strafeFactor = 0.8f;
    public float backwardFactor = 0.6f;
    [Tooltip("体を回す速さ(度/秒)")]
    public float turnSpeed = 240f;
    [Tooltip("待機中に歩き回る範囲(m。0 ならその場で待つ)")]
    public float patrolRadius = 15f;
    public Vector2 patrolWait = new Vector2(2f, 6f);

    [Header("=== 戦闘 ===")]
    public float maxEngageRange = 60f;
    public float minEngageRange = 12f;
    public Vector2 strafeInterval = new Vector2(2f, 5f);
    public float strafeDistance = 3f;
    public float fireAngle = 12f;
    public float aimSettleTime = 1.2f;
    public float spreadUnsettled = 4f;
    public float spreadSettled = 0.6f;
    public float adsMinRange = 15f;
    [Range(0.1f, 1f)] public float adsSpreadMultiplier = 0.5f;
    public float spreadPerSpeed = 0.25f;
    [Range(0f, 1f)] public float leadFactor = 0.7f;
    public Vector2Int burstSize = new Vector2Int(2, 5);
    public Vector2 burstPause = new Vector2(0.3f, 1.0f);
    [Range(0f, 1f)] public float reloadBelow = 0.3f;

    [Header("=== 警戒 ===")]
    public float lookAroundTime = 3f;
    public float arriveDistance = 1.5f;
    public float searchTime = 12f;
    public float cautiousRange = 10f;

    [Header("=== 人間らしさ ===")]
    [Basic]
    [Range(0f, 0.5f)] public float personality = 0.2f;
    public float flinchTime = 0.35f;
    public float aimWander = 1.5f;
    [Range(0f, 1f)] public float suppressedCrouchLevel = 0.4f;
    public int bandages = 3;
    public float bandageTime = 7f;
    public float treatAfterUnseen = 4f;
    public Vector2 glanceInterval = new Vector2(4f, 9f);

    [Header("=== 恐怖による行動(BotBrain) ===")]
    public float retreatDistance = 35f;
    public float retreatCooldown = 20f;
    public float stubbornSkill = 1.15f;
    public float blindFireWindow = 8f;
    public float blindFireSpread = 3f;

    [Header("=== 足音 ===")]
    public float footstepRadius = 12f;
    public float strideInterval = 0.55f;

    // ============================================================
    // BotPerception
    // ============================================================
    [Header("=== 目 ===")]
    public float viewDistance = 200f;
    [Range(10f, 360f)] public float fieldOfView = 120f;
    public float closeNoticeRadius = 5f;
    [Tooltip("敵が見え始めてから、気づくまでの時間(秒)。Use Skill Level がオンなら、強さで上書きされる")]
    public float reactionTime = 0.5f;
    public float loseSightTime = 0.4f;
    public float checkInterval = 0.1f;

    [Header("=== 目: 視野・気づき(BotPerception) ===")]
    [Range(5f, 90f)] public float foveaAngle = 30f;
    [Range(0f, 1f)] public float peripheralSensitivity = 0.25f;
    public float refDistance = 40f;
    public float motionBonus = 0.25f;
    public float muzzleFlashBonus = 1.5f;
    [Range(0f, 1f)] public float tunnelVision = 0.5f;
    [Range(0f, 1f)] public float alertBonus = 0.4f;
    public float awarenessDecay = 0.3f;
    [Range(0.1f, 0.9f)] public float suspicionThreshold = 0.35f;
    public bool grassConcealment = true;
    public float grassHideStrength = 0.06f;

    [Header("=== 耳・記憶 ===")]
    public float hearingError = 0.1f;
    public float hearingAngleBase = 3f;
    [Range(0f, 1f)] public float footstepNoticeChance = 0.5f;
    public float memoryTime = 20f;
    public float predictMax = 15f;

    // ============================================================
    // BotFear
    // ============================================================
    [Header("=== 恐怖: 度胸 ===")]
    [Tooltip("基本の度胸。Use Skill Level がオンなら、強さで上書きされる")]
    public float baseBravery = 1f;
    [Range(0f, 0.6f)] public float braveryVariation = 0.3f;

    [Header("=== 恐怖: 上がる量 ===")]
    public Vector2 nearMissGain = new Vector2(0.03f, 0.14f);
    public float hitGain = 0.25f;
    public float hitGainPerSeverity = 0.1f;
    public float allyDownGain = 0.3f;
    public float allyDownRange = 40f;
    public float gunshotGain = 0.03f;
    public float gunshotRange = 40f;
    public float outnumberedGain = 0.02f;
    public float countRange = 40f;

    [Header("=== 恐怖: 下がる量 ===")]
    public float calmPerSecond = 0.06f;
    public float allyCalmBonus = 0.4f;
    public float allyCalmRange = 15f;
    public float woundedFloor = 0.5f;

    [Header("=== 恐怖: 段階の境目・効果の強さ ===")]
    public float nervousAt = 0.3f;
    public float scaredAt = 0.6f;
    public float panicAt = 0.85f;
    public float spreadBoost = 1.2f;
    public float reactionBoost = 0.5f;
    public float tremorBoost = 2f;

    /// <summary>プロジェクトのボット設定データ(ISA/Data)。無ければ、初めの値の仮のデータ(警告を出す)</summary>
    public static BotDef Find() => DataAssets.Find<BotDef>("ボットの設定データ(BotData)");
}
