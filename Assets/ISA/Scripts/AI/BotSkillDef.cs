using UnityEngine;

/// <summary>
/// ボットの能力の表(ISA/Data の BotSkillData)。ボットの強さは、7 つの能力を、それぞれ 1〜10 で決める
/// (BotBrain / BotData の、Marksmanship など)。能力ごとに、いくつかのパラメータが決まる。
///
///   射撃精度 Marksmanship … 狙いのばらつき・手の震え・動きながらの精度・ADS の効き
///   照準     Handling     … 狙いが定まる速さ・体を回す速さ・先読み・撃つ前に狙いを合わせる厳しさ
///   索敵     Awareness    … 反応時間・見える距離・視野(中心・周辺)・動きへの敏感さ・注意の集中・疑い始め・近くの気づき・音の聞き取り・記憶
///   度胸     Composure    … 怖がりにくさ・落ち着く速さ・被弾でのひるみ・緊張/おびえ/パニックの境目
///   戦術     Tactics      … 横へ動く頻度・しゃがむ/伏せる距離・探す粘り・慎重さ
///   機動     Mobility     … 足の速さ・加速・姿勢を変える速さ
///   規律     Discipline   … 連射の長さと間・リロードの早さ・手当ての早さ・狙いが定まるまで撃たない
///
/// 能力の目安:
///   1 = 素人・新兵(銃を持ったばかり)   5 = 標準的に訓練された軍人(基礎訓練を終え、実戦を何度か経験した歩兵)
///   10 = 超一流(特殊部隊の中でも、最上位の射手・兵)
///
/// 各パラメータは、3 つの値(x, y, z)= 「能力 1 のとき」「能力 5 のとき(標準の軍人)」「能力 10 のとき」。
/// 1〜5 の間は x と y の間を、5〜10 の間は y と z の間を、なめらかにつなぐ。
/// 値が正の「時間・ばらつき」などは、掛け算でつなぐ(同じ割合ずつ変わる)。それ以外は、足し算でつなぐ。
/// 能力の 1 刻みの効き方は、Curve で変えられる。ボットごとの個体差(BotBrain の Personality)は、この上に、さらに掛かる。
/// </summary>
[CreateAssetMenu(menuName = "FPS/Bot Skill Data", fileName = "BotSkillData")]
public class BotSkillDef : ScriptableObject
{
    [Tooltip("能力の効き方(1 = 直線。大きいほど、各区間の後半で、急に変わる)。5 の値は、変わらない")]
    [Range(0.3f, 3f)] public float curve = 1f;

    [Header("=== 射撃精度 Marksmanship (能力 1 / 5 / 10) ===")]
    [Tooltip("狙いが定まったときの、弾のばらつき(度)。標準の軍人 = 立って 100m で、胴体に、おおむね当たる")]
    public Vector3 aimSpread = new Vector3(2.5f, 0.5f, 0.12f);
    [Tooltip("狙いが定まる前のばらつきは、定まったあとの、この倍")]
    public Vector3 unsettledSpreadRatio = new Vector3(8f, 6f, 4f);
    [Tooltip("体の向きが、敵に対して、ふらつく大きさ(度)")]
    public Vector3 aimWander = new Vector3(3f, 1f, 0.4f);
    [Tooltip("動いているとき、ばらつきに足す倍率(速さ 1m/s あたり)")]
    public Vector3 spreadPerSpeed = new Vector3(0.5f, 0.3f, 0.12f);
    [Tooltip("ADS で撃つときの、ばらつきの倍率(小さいほど、ADS が効く)")]
    public Vector3 adsSpreadMultiplier = new Vector3(0.8f, 0.55f, 0.4f);

    [Header("=== 照準 Handling ===")]
    [Tooltip("敵を見てから、狙いが定まるまでの時間(秒)")]
    public Vector3 aimSettleTime = new Vector3(3f, 0.9f, 0.4f);
    [Tooltip("体を回す速さ(度/秒)")]
    public Vector3 turnSpeed = new Vector3(150f, 280f, 420f);
    [Tooltip("動く敵の、先を撃つ割合(0 = 読まない、1 = 完全に先読み)")]
    public Vector3 leadFactor = new Vector3(0.1f, 0.6f, 1f);
    [Tooltip("体が、この角度(度)以内に敵のほうを向いたら、撃つ(小さいほど、しっかり合わせてから撃つ)")]
    public Vector3 fireAngle = new Vector3(20f, 10f, 5f);

    [Header("=== 索敵 Awareness ===")]
    [Tooltip("反応時間(秒): 40m 先の、立って止まっている敵を、視線の中心で見たとき、気づくまでの時間")]
    public Vector3 reactionTime = new Vector3(1.2f, 0.45f, 0.2f);
    [Tooltip("見える距離(m)")]
    public Vector3 viewDistance = new Vector3(80f, 200f, 250f);
    [Tooltip("視野の角度(度)")]
    public Vector3 fieldOfView = new Vector3(90f, 120f, 140f);
    [Tooltip("後ろにいても気づく近さ(m)")]
    public Vector3 closeNoticeRadius = new Vector3(2f, 5f, 8f);
    [Tooltip("聞いた音の場所のずれ(音までの距離に対する割合)")]
    public Vector3 hearingError = new Vector3(0.3f, 0.12f, 0.03f);
    [Tooltip("足音に気づく確率")]
    public Vector3 footstepNoticeChance = new Vector3(0.2f, 0.5f, 0.9f);
    [Tooltip("見失った敵の場所を覚えている時間(秒)")]
    public Vector3 memoryTime = new Vector3(8f, 18f, 30f);
    [Tooltip("中心視野の角度(度)。広いほど、広い範囲を、しっかり見られる")]
    public Vector3 foveaAngle = new Vector3(20f, 30f, 40f);
    [Tooltip("周辺視野の感度(中心を 1 として)")]
    public Vector3 peripheralSensitivity = new Vector3(0.1f, 0.25f, 0.45f);
    [Tooltip("動いている敵への、感度の増え方")]
    public Vector3 motionBonus = new Vector3(0.15f, 0.25f, 0.4f);
    [Tooltip("すでに戦っているとき、ほかの敵への注意の薄れ方(小さいほど、視野が広いまま)")]
    public Vector3 tunnelVision = new Vector3(0.8f, 0.5f, 0.2f);
    [Tooltip("警戒しているときの、感度の増え方")]
    public Vector3 alertBonus = new Vector3(0.2f, 0.4f, 0.6f);
    [Tooltip("見えなくなったとき、気づきが下がる速さ(1/秒。小さいほど、見失っても、覚えている)")]
    public Vector3 awarenessDecay = new Vector3(0.5f, 0.3f, 0.15f);
    [Tooltip("「何かいる」と疑い始める、気づきの値(小さいほど、早く疑う)")]
    public Vector3 suspicionThreshold = new Vector3(0.5f, 0.35f, 0.2f);
    [Tooltip("音の方向のずれの基本(度)")]
    public Vector3 hearingAngleBase = new Vector3(8f, 3f, 1f);
    [Tooltip("見失った敵が進んだ先を予想する距離の上限(m)")]
    public Vector3 predictMax = new Vector3(5f, 15f, 25f);

    [Header("=== 度胸 Composure ===")]
    [Tooltip("度胸(1 が標準の軍人。大きいほど、怖がりにくい)")]
    public Vector3 bravery = new Vector3(0.5f, 1f, 1.7f);
    [Tooltip("落ち着く速さ(1/秒)")]
    public Vector3 calmPerSecond = new Vector3(0.03f, 0.07f, 0.12f);
    [Tooltip("撃たれたときの、ひるむ時間(秒)")]
    public Vector3 flinchTime = new Vector3(0.6f, 0.3f, 0.15f);
    [Tooltip("恐怖が、この値を超えると、緊張 / おびえ / パニック")]
    public Vector3 nervousAt = new Vector3(0.2f, 0.3f, 0.4f);
    public Vector3 scaredAt = new Vector3(0.45f, 0.6f, 0.75f);
    public Vector3 panicAt = new Vector3(0.7f, 0.85f, 0.98f);

    [Header("=== 戦術 Tactics ===")]
    [Tooltip("ときどき横へ動く間隔の、短いほう(秒)。長いほうは、この 2.2 倍")]
    public Vector3 strafeEvery = new Vector3(8f, 3f, 1.5f);
    [Tooltip("この距離(m)より遠い敵には、しゃがむ")]
    public Vector3 crouchMinRange = new Vector3(60f, 35f, 20f);
    [Tooltip("この距離(m)より遠い敵には、伏せる")]
    public Vector3 proneMinRange = new Vector3(200f, 100f, 60f);
    [Tooltip("敵を見失ってから、探し続ける時間(秒)")]
    public Vector3 searchTime = new Vector3(6f, 12f, 18f);
    [Tooltip("調べる場所に、この距離(m)まで近づいたら、しゃがんで慎重に進む")]
    public Vector3 cautiousRange = new Vector3(4f, 9f, 14f);
    [Tooltip("調べる場所に着いてから、あたりを見回す時間(秒)")]
    public Vector3 lookAroundTime = new Vector3(1.5f, 3f, 4f);
    [Tooltip("撃たれてから、しゃがんだままでいる時間(秒)")]
    public Vector3 hitCrouchTime = new Vector3(2f, 5f, 7f);

    [Header("=== 機動 Mobility ===")]
    [Tooltip("足の速さの倍率(プレイヤーと同じ速さに対して)")]
    public Vector3 speedMultiplier = new Vector3(0.9f, 1f, 1.1f);
    [Tooltip("加速の倍率")]
    public Vector3 accelMultiplier = new Vector3(0.8f, 1f, 1.3f);
    [Tooltip("姿勢を変えるのにかかる時間(秒)")]
    public Vector3 stanceChangeTime = new Vector3(1f, 0.6f, 0.4f);

    [Header("=== 規律 Discipline ===")]
    [Tooltip("1 回の連射の発数(少ないほう・多いほう)。標準の軍人 = 2〜4 発の短い連射")]
    public Vector3 burstMin = new Vector3(4f, 2f, 2f);
    public Vector3 burstMax = new Vector3(9f, 4f, 3f);
    [Tooltip("連射のあいだの休みの、短いほう(秒)。長いほうは、この 2.5 倍")]
    public Vector3 burstPauseMin = new Vector3(0.15f, 0.3f, 0.4f);
    [Tooltip("弾の残りが、マガジンのこの割合を切ったら、敵がいないときにリロードする")]
    public Vector3 reloadBelow = new Vector3(0.1f, 0.3f, 0.5f);
    [Tooltip("包帯を巻く時間(秒)")]
    public Vector3 bandageTime = new Vector3(10f, 7f, 5f);
    [Tooltip("敵を見失ってから、包帯を巻き始めるまでの時間(秒)")]
    public Vector3 treatAfterUnseen = new Vector3(8f, 4f, 2f);
    [Tooltip("遠い敵には、狙いの定まりが、この割合に届くまで撃たない(0 = すぐ撃つ)")]
    public Vector3 holdFireUntilSettled = new Vector3(0f, 0.35f, 0.5f);

    /// <summary>7 つの能力(それぞれ 1〜10)</summary>
    public struct Abilities
    {
        public float marksmanship, handling, awareness, composure, tactics, mobility, discipline;
        public static Abilities All(float level) => new Abilities
        {
            marksmanship = level, handling = level, awareness = level, composure = level,
            tactics = level, mobility = level, discipline = level,
        };
    }

    /// <summary>能力から決まった、パラメータの値</summary>
    public struct Values
    {
        // 射撃精度
        public float aimSpread, aimSpreadUnsettled, aimWander, spreadPerSpeed, adsSpreadMultiplier;
        // 照準
        public float aimSettleTime, turnSpeed, leadFactor, fireAngle;
        // 索敵
        public float reactionTime, viewDistance, fieldOfView, closeNoticeRadius, hearingError, footstepNoticeChance, memoryTime;
        public float foveaAngle, peripheralSensitivity, motionBonus, tunnelVision, alertBonus, awarenessDecay, suspicionThreshold, hearingAngleBase, predictMax;
        // 度胸
        public float bravery, calmPerSecond, flinchTime, nervousAt, scaredAt, panicAt;
        // 戦術
        public Vector2 strafeInterval;
        public float crouchMinRange, proneMinRange, searchTime, cautiousRange, lookAroundTime, hitCrouchTime;
        // 機動
        public float speedMultiplier, accelMultiplier, stanceChangeTime;
        // 規律
        public Vector2Int burstSize;
        public Vector2 burstPause;
        public float reloadBelow, bandageTime, treatAfterUnseen, holdFireUntilSettled;
    }

    /// <summary>7 つの能力から、パラメータを求める</summary>
    public Values Evaluate(Abilities a)
    {
        float m = a.marksmanship, h = a.handling, w = a.awareness, c = a.composure,
              t = a.tactics, o = a.mobility, d = a.discipline;
        var v = new Values();

        v.aimSpread = G(aimSpread, m);
        v.aimSpreadUnsettled = v.aimSpread * L(unsettledSpreadRatio, m);
        v.aimWander = G(aimWander, m);
        v.spreadPerSpeed = L(spreadPerSpeed, m);
        v.adsSpreadMultiplier = Mathf.Clamp(L(adsSpreadMultiplier, m), 0.1f, 1f);

        v.aimSettleTime = G(aimSettleTime, h);
        v.turnSpeed = L(turnSpeed, h);
        v.leadFactor = Mathf.Clamp01(L(leadFactor, h));
        v.fireAngle = L(fireAngle, h);

        v.reactionTime = G(reactionTime, w);
        v.viewDistance = L(viewDistance, w);
        v.fieldOfView = Mathf.Clamp(L(fieldOfView, w), 10f, 360f);
        v.closeNoticeRadius = L(closeNoticeRadius, w);
        v.hearingError = G(hearingError, w);
        v.footstepNoticeChance = Mathf.Clamp01(L(footstepNoticeChance, w));
        v.memoryTime = L(memoryTime, w);
        v.foveaAngle = L(foveaAngle, w);
        v.peripheralSensitivity = Mathf.Clamp01(L(peripheralSensitivity, w));
        v.motionBonus = L(motionBonus, w);
        v.tunnelVision = Mathf.Clamp01(L(tunnelVision, w));
        v.alertBonus = Mathf.Clamp01(L(alertBonus, w));
        v.awarenessDecay = L(awarenessDecay, w);
        v.suspicionThreshold = Mathf.Clamp(L(suspicionThreshold, w), 0.1f, 0.9f);
        v.hearingAngleBase = L(hearingAngleBase, w);
        v.predictMax = L(predictMax, w);

        v.bravery = L(bravery, c);
        v.calmPerSecond = L(calmPerSecond, c);
        v.flinchTime = L(flinchTime, c);
        v.nervousAt = L(nervousAt, c);
        v.scaredAt = Mathf.Max(L(scaredAt, c), v.nervousAt + 0.05f);
        v.panicAt = Mathf.Max(L(panicAt, c), v.scaredAt + 0.05f);

        float every = G(strafeEvery, t);
        v.strafeInterval = new Vector2(every, every * 2.2f);
        v.crouchMinRange = L(crouchMinRange, t);
        v.proneMinRange = Mathf.Max(L(proneMinRange, t), v.crouchMinRange + 5f);
        v.searchTime = L(searchTime, t);
        v.cautiousRange = L(cautiousRange, t);
        v.lookAroundTime = L(lookAroundTime, t);
        v.hitCrouchTime = L(hitCrouchTime, t);

        v.speedMultiplier = L(speedMultiplier, o);
        v.accelMultiplier = L(accelMultiplier, o);
        v.stanceChangeTime = L(stanceChangeTime, o);

        int bMin = Mathf.Max(1, Mathf.RoundToInt(L(burstMin, d)));
        int bMax = Mathf.Max(bMin, Mathf.RoundToInt(L(burstMax, d)));
        v.burstSize = new Vector2Int(bMin, bMax);
        float pause = G(burstPauseMin, d);
        v.burstPause = new Vector2(pause, pause * 2.5f);
        v.reloadBelow = Mathf.Clamp01(L(reloadBelow, d));
        v.bandageTime = L(bandageTime, d);
        v.treatAfterUnseen = L(treatAfterUnseen, d);
        v.holdFireUntilSettled = Mathf.Clamp01(L(holdFireUntilSettled, d));
        return v;
    }

    // 能力(1〜10)を、2 つの区間(1〜5 と 5〜10)のどちらかの中の、0〜1 にして、効き方(Curve)を掛ける
    private float Seg(float level, out bool upper)
    {
        level = Mathf.Clamp(level, 1f, 10f);
        upper = level > 5f;
        float f = upper ? (level - 5f) / 5f : (level - 1f) / 4f;
        return Mathf.Pow(f, Mathf.Max(curve, 0.01f));
    }

    // 足し算でつなぐ(1 → 5 → 10)
    private float L(Vector3 r, float level)
    {
        float f = Seg(level, out bool upper);
        return upper ? Mathf.Lerp(r.y, r.z, f) : Mathf.Lerp(r.x, r.y, f);
    }

    // 掛け算でつなぐ(同じ割合ずつ変わる)。0 以下の値のときは、足し算
    private float G(Vector3 r, float level)
    {
        float f = Seg(level, out bool upper);
        float a = upper ? r.y : r.x, b = upper ? r.z : r.y;
        if (a <= 0f || b <= 0f) return Mathf.Lerp(a, b, f);
        return a * Mathf.Pow(b / a, f);
    }

    /// <summary>プロジェクトのボット強さデータ(ISA/Data)。無ければ、初めの値の仮のデータ(警告を出す)</summary>
    public static BotSkillDef Find() => DataAssets.Find<BotSkillDef>("ボットの強さのデータ(BotSkillData)");
}
