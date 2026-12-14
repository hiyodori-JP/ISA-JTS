using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>出血の傷の種類</summary>
public enum WoundKind
{
    /// <summary>軽い出血(静脈・細い血管)。包帯で止まる。時間でも止まる</summary>
    Light,
    /// <summary>重い出血(胴体の深い傷)。包帯で外の出血は止まるが、体の中の出血は少し残る</summary>
    Heavy,
    /// <summary>動脈の出血(首・腕・脚)。とても速く失血する。腕・脚は止血帯で止まる。包帯では弱まるだけ</summary>
    Arterial,
}

/// <summary>
/// 体の状態。HP ではなく、血液の量で決まる(リアル寄り)。キャラクターのルートに付ける(敵にも、プレイヤーにも使う)。
///  ・即死は頭だけ。ほかの部位は、傷(出血)・骨折・痛みになる
///  ・血液(最初 100)は、出血で減る。減るほど体が動かなくなる:
///      15% 失う … 心拍が上がる / 30%(Shock Ratio)… ショック(走れない・遅い・ぶれる・視界が暗い)
///      40%(Unconscious Ratio)… 意識を失う / 60%(Death Ratio)… 死亡
///    失った血は、輸血でしか戻らない
///  ・傷: 当たった部位で、種類と出血の速さが決まる(軽い / 重い)。軽い傷は、時間で止まることがある。
///    重い弾・落下・防具ごしの衝撃では、体の中の出血(手当てでは止まらない)も起きる
///  ・骨折: 腕・脚に当たると、確率で折れる。走れない・遅い・ぶれる(脚)、大きくぶれる(腕)。添え木で軽くなる。痛みが続く
///  ・痛み: 当たるたびに増え、ゆっくり引く(骨折・止血帯があると、引ききらない)。ぶれ・心拍が増える。鎮痛剤で抑える
///  ・手当て(医療アイテム。BandageUser が、使う時間をかけて、ここを呼ぶ):
///      包帯 … 1 つで、軽い出血を 1 つ止める。重い出血は 3 つで止まる(巻くごとに弱まる)。同じ部位に、出血はいくつでも重なる
///      止血帯 … 腕・脚の出血を、半分の速さにする(その腕・脚は、ぶれる・遅くなる。痛い)
///      添え木 … 骨折を固定する / 鎮痛剤 … 少しあとから、しばらく痛みを抑える / 輸血 … 血液を、時間をかけて戻す
///  ・貫通しなかった弾(防具・ヘルメットで止まった。TakeHit の penetrated = false): 弾のエネルギーの一部が、防具ごしに体へ伝わる(鈍的外傷)。
///    出血はしない。痛み・よろめき・肋骨の骨折(胸)・骨折(腕・脚)・脳しんとうで気絶(頭)、
///    重い弾なら、胴でも気絶と、体の中の出血。頭でも、貫通しなければ即死しない
///  ・落下(TakeFall。落ちた高さ): 高いほど、脚の骨折・痛み・体の中の出血・気絶(頭を打つ)・死亡が起きやすい。
///    2m までは何も起きない。4〜7m で脚が折れやすく、15m で半分が死亡、25m ではほぼ確実に死亡
///  ・傷の重さ(弾薬のレベル AmmoLevel × 部位の倍率。1 = 5.56mm の胴体)が大きいほど、体が大きく壊れる(.50 口径などは、出血だけでは済まない):
///      すぐの失血が増える(重さの 2 乗)・傷の出血が速い・骨折しやすい・意識を失いやすい(体を貫く衝撃)。
///      胸に、とても重い弾が当たると、心臓・大きな血管が壊れ、手当てできない大出血になる(数十秒で死亡)
/// 弾は、当たったコライダーの HitZone(部位と、傷の重さの倍率)と、弾薬のレベルから決まる傷の重さを、TakeHit で渡す。
/// </summary>
public class Health : MonoBehaviour, IDamageable
{
    [Header("=== 設定のデータ ===")]
    [Tooltip("体のデータ(ISA/Data の BodyData)。血液・出血・骨折・痛み・落下・けがの影響。空なら、エディタでは自動で探す。ゲームを書き出すときは入れる")]
    public BodyDef body;
    [Tooltip("医療データ(ISA/Data の MedicalData)。手当ての効き目。空なら、エディタでは自動で探す。ゲームを書き出すときは入れる")]
    public MedicalDef medical;
    /// <summary>今の体の設定</summary>
    public BodyDef Body => body != null ? body : (body = BodyDef.Find());
    /// <summary>今の医療の設定</summary>
    public MedicalDef Medical => medical != null ? medical : (medical = MedicalDef.Find());
    private BodyDef B => Body;
    private MedicalDef M => Medical;

    [Header("=== 死亡・意識 ===")]
    [Tooltip("死亡したとき、ラグドールにする(RagdollSwitch が付いていれば)")]
    public bool ragdollOnDeath = true;
    [Tooltip("プレイヤー以外が意識を失ったとき、ラグドールにする")]
    public bool ragdollOnUnconscious = true;
    [Tooltip("死亡のとき、撃たれた向きへ加える勢い(ラグドールの骨へ)")]
    public float deathImpulse = 6f;

    [Header("=== 調査用 ===")]
    [Tooltip("ONなら、当たるたびに、部位・傷・残りの血液を、コンソールに出す")]
    public bool logHits = true;

    // ---------------- 外へ出す値 ----------------
    /// <summary>今の血液の量(最初 100)</summary>
    public float Current { get; private set; }
    /// <summary>最初の血液の量</summary>
    public float MaxBlood => B.bloodVolume;
    /// <summary>血液の割合(1 = 失っていない)</summary>
    public float Ratio => B.bloodVolume <= 0f ? 0f : Mathf.Clamp01(Current / B.bloodVolume);
    public bool IsAlive { get; private set; } = true;
    /// <summary>意識が無い(血液が Unconscious Ratio 以下)</summary>
    public bool IsUnconscious { get; private set; }
    /// <summary>ショック(血液が Shock Ratio 以下)。走れない・遅い・ぶれる</summary>
    public bool IsCritical => IsAlive && Ratio <= B.shockRatio;
    /// <summary>今の出血の合計(1 秒あたり)</summary>
    public float BleedRate { get; private set; }
    public bool IsBleeding => BleedRate > 0f;

    /// <summary>
    /// 失血レベル(本人が、体の感じで大体わかる程度)。0 = ほぼ失っていない、1 = 少し(〜15%)、2 = 多い(〜ショック)、
    /// 3 = とても多い(ショック〜意識を失う手前)、4 = 意識を失うほど
    /// </summary>
    public int BloodLossLevel => Ratio >= 0.98f ? 0 : Ratio > 0.85f ? 1 : Ratio > B.shockRatio ? 2 : Ratio > B.unconsciousRatio ? 3 : 4;

    /// <summary>外から見える出血があるか(体の中の出血は含まない)</summary>
    public bool IsBleedingExternally
    {
        get
        {
            foreach (Wound w in wounds) if (!w.internalBleed && w.rate > 0f) return true;
            return false;
        }
    }
    public int WoundCount => wounds.Count;
    /// <summary>痛み(0〜1。鎮痛剤の前)</summary>
    public float Pain { get; private set; }
    /// <summary>感じている痛み(0〜1。鎮痛剤で抑えた後)</summary>
    public float EffectivePain => Pain * (1f - PainkillerEffect * M.painkillerStrength);
    /// <summary>鎮痛剤の効き(0〜1)</summary>
    public float PainkillerEffect
    {
        get
        {
            if (painkillerTakenAt < 0f) return 0f;
            float t = Time.time - painkillerTakenAt;
            if (t < M.painkillerOnset) return Mathf.Clamp01(t / Mathf.Max(M.painkillerOnset, 0.01f)) * 0.3f;   // 効き始めは、少しずつ
            float left = M.painkillerOnset + M.painkillerDuration - t;
            return left <= 0f ? 0f : Mathf.Clamp01(left / 30f);   // 終わりの 30 秒で、切れていく
        }
    }
    /// <summary>鎮痛剤が切れるまでの残り時間(秒。飲んでいなければ 0)</summary>
    public float PainkillerTimeLeft => painkillerTakenAt < 0f ? 0f : Mathf.Max(0f, painkillerTakenAt + M.painkillerOnset + M.painkillerDuration - Time.time);
    /// <summary>輸血の残り</summary>
    public float TransfusionRemaining { get; private set; }

    /// <summary>ダメージを受けた(ダメージの大きさ、部位、残りの血液)</summary>
    public event Action<float, BodyPart?, float> Damaged;
    /// <summary>ショックになった(1 回だけ)</summary>
    public event Action BecameCritical;
    /// <summary>意識を失った(true)・戻った(false)</summary>
    public event Action<bool> ConsciousnessChanged;
    /// <summary>死亡した</summary>
    public event Action Died;
    /// <summary>出血の状態が変わった。引数は、今の出血の合計(1 秒あたり)</summary>
    public event Action<float> BleedChanged;

    // ---------------- 傷・骨折・止血帯 ----------------
    private class Wound
    {
        public BodyRegion region;
        public WoundKind kind;
        public float baseRate;      // 手当て前の出血(1 秒あたり)
        public float rate;          // 今の出血(1 秒あたり。包帯の数と止血帯で、RecalculateBleed が決める)
        public float timeLeft;      // 軽い傷が自然に止まるまで(それ以外は無限)
        public int bandages;        // 巻いた包帯の数
        public int needed;          // 止まるまでに要る包帯の数
        public bool internalBleed;  // 体の中の出血(包帯・止血帯では止まらない)
        public string source;       // 体の中の出血の場所(画面用: 心臓・大きな血管・肺・臓器)
    }
    private readonly List<Wound> wounds = new List<Wound>();

    public const int RegionCount = 7;
    private readonly float[] regionDamage = new float[RegionCount];
    private readonly int[] regionHits = new int[RegionCount];
    private readonly bool[] fractured = new bool[RegionCount];
    private readonly bool[] splinted = new bool[RegionCount];
    private readonly bool[] tourniquet = new bool[RegionCount];

    private float painkillerTakenAt = -1f;
    private float knockoutUntil = -1f;   // 気絶(頭を打つなど)が覚めるまで
    private float noWakeUntil = -1f;     // 起こせない気絶(脳しんとうなど)が覚めるまで
    private float knockedAt = -1f;       // 気絶した時刻
    /// <summary>背骨を撃たれて、動けない(戻らない)</summary>
    public bool SpinalInjury { get; private set; }
    private float transfusionRate;
    private bool shockNotified;
    private RagdollSwitch ragdoll;
    private bool isPlayer;

    void Awake()
    {
        Current = B.bloodVolume;
        ragdoll = GetComponent<RagdollSwitch>();
        if (ragdoll == null) ragdoll = GetComponentInChildren<RagdollSwitch>();
        isPlayer = GetComponent<FpsPlayer>() != null;
        if (isPlayer && GetComponent<BloodLossScreen>() == null) gameObject.AddComponent<BloodLossScreen>();
        if (isPlayer && GetComponent<WakeUser>() == null) gameObject.AddComponent<WakeUser>();
        if (isPlayer && GetComponent<ItemPicker>() == null) gameObject.AddComponent<ItemPicker>();
        if (isPlayer && GetComponent<Team>() == null) gameObject.AddComponent<Team>().id = TeamId.Blue;   // ボットが、敵として探せるように
    }

    void Update()
    {
        if (!IsAlive) return;
        float dt = Time.deltaTime;

        // 軽い傷は、時間で止まる
        bool changed = false;
        for (int i = wounds.Count - 1; i >= 0; i--)
        {
            Wound w = wounds[i];
            if (w.kind != WoundKind.Light || w.internalBleed) continue;
            w.timeLeft -= dt;
            if (w.timeLeft <= 0f) { wounds.RemoveAt(i); changed = true; }
        }
        if (changed) RecalculateBleed();

        // 出血と輸血
        Current -= BleedRate * dt;
        if (TransfusionRemaining > 0f)
        {
            float add = Mathf.Min(TransfusionRemaining, transfusionRate * dt);
            TransfusionRemaining -= add;
            Current += add;
        }
        Current = Mathf.Min(Current, B.bloodVolume);

        // 痛み: ゆっくり引く(骨折・止血帯があると、下限より下がらない)
        Pain = Mathf.Max(Mathf.MoveTowards(Pain, 0f, B.painDecay * dt), PainFloor());

        CheckThresholds(transform.position, Vector3.zero);
    }

    private void CheckThresholds(Vector3 point, Vector3 direction)
    {
        if (!IsAlive) return;
        if (Ratio <= B.deathRatio)
        {
            if (logHits) Debug.Log($"[Health] {name} 失血で死亡");
            Die(point, direction);
            return;
        }
        bool unconscious = Ratio <= B.unconsciousRatio || Time.time < knockoutUntil || SpinalInjury;
        if (unconscious != IsUnconscious)
        {
            IsUnconscious = unconscious;
            if (logHits) Debug.Log($"[Health] {name} {(unconscious ? "意識を失った" : "意識が戻った")}(血液 {Current:0.0}/{B.bloodVolume:0})");
            if (isPlayer) FpsInput.Unconscious = unconscious;
            else if (unconscious && ragdollOnUnconscious && ragdoll != null) ragdoll.SetRagdoll(true);
            ConsciousnessChanged?.Invoke(unconscious);
        }
        if (IsCritical && !shockNotified) { shockNotified = true; BecameCritical?.Invoke(); }
        else if (!IsCritical) shockNotified = false;
    }

    // ================================================================
    // 被弾
    // ================================================================

    /// <summary>部位つきの被弾。頭は即死。ほかは、傷(出血)・骨折・痛みになる</summary>
    /// <param name="penetrated">弾が体まで届いたか。false なら、防具・ヘルメットで止まった(防具ごしの衝撃だけ)</param>
    public void TakeHit(float hitSeverity, HitZone zone, Vector3 point, Vector3 direction, bool penetrated = true)
    {
        if (!IsAlive) return;
        BodyPart part = zone != null ? zone.part : BodyPart.Chest;
        float multiplier = zone != null ? zone.damageMultiplier : 1f;
        float severity = Mathf.Clamp(hitSeverity * multiplier, 0.05f, 15f);   // 傷の重さ(5.56mm の胴体 = 1。弾薬のレベルと部位の倍率で決まる)
        float amount = severity * 45f;   // 緊張・被弾の演出に渡す大きさ(5.56mm の胴体 = 45)
        BodyRegion region = RegionOf(part, zone != null ? zone.transform : null);
        regionHits[(int)region]++;
        if (!penetrated)
        {
            BluntHit(part, region, hitSeverity, amount, point, direction);
            return;
        }
        regionDamage[(int)region] += amount;

        if (part == BodyPart.Head)
        {
            if (logHits) Debug.Log($"[Health] {name} 頭に被弾 → 即死");
            Damaged?.Invoke(amount, part, 0f);
            Die(point, direction);
            return;
        }

        // 壊れた組織からの失血(強い弾ほど、べき乗で増える)。1 発では死なない(即死は頭だけ)
        Current -= Mathf.Min(B.impactBloodLoss * severity * Mathf.Pow(Mathf.Max(severity, 1f), B.impactSeverityPower - 1f), B.impactBloodLossMax);
        Pain = Mathf.Clamp01(Pain + B.painPerHit * severity);
        string result = RollWound(part, region, severity);

        // 重い弾: 胸の心臓・大きな血管が壊れる(手当てできない大出血)、胴・首は衝撃で意識を失う
        bool torso = region == BodyRegion.Thorax || region == BodyRegion.Stomach || part == BodyPart.Neck;
        if (region == BodyRegion.Thorax && UnityEngine.Random.value < Mathf.InverseLerp(B.fatalTraumaStart, B.fatalTraumaCertain, severity))
        {
            wounds.Add(new Wound { region = region, kind = WoundKind.Heavy, baseRate = B.fatalTraumaBleedRate, timeLeft = float.MaxValue, internalBleed = true, source = "心臓・大きな血管" });
            RecalculateBleed();
            result += " 致命的な損傷";
        }
        if (torso && UnityEngine.Random.value < Mathf.InverseLerp(B.traumaKnockoutStart, B.traumaKnockoutCertain, severity))
        {
            Knockout(TorsoShockTime(severity), M.wakeFromShock);
            result += " 衝撃で意識を失った";
        }
        result += RollVitalHit(part, region, severity);
        bool shattered = IsLimb(region) && severity >= B.limbShatterSeverity;   // 重い弾は、骨を砕く
        if (IsLimb(region) && !fractured[(int)region] && (shattered || UnityEngine.Random.value < FractureChance(part) * B.fractureChanceScale * Mathf.Min(severity, 1.5f)))
        {
            fractured[(int)region] = true;
            splinted[(int)region] = false;
            result += " 骨折";
        }
        if (logHits) Debug.Log($"[Health] {name} {part}({region}){result}  血液 {Current:0.0}/{B.bloodVolume:0}  出血 1 分に {BleedRate * 60f:0.0}");

        Damaged?.Invoke(amount, part, Current);
        CheckThresholds(point, direction);
    }

    /// <summary>
    /// 貫通しなかった弾(防具・ヘルメットで止まった)。弾のエネルギーの一部(Blunt Transfer)が、体へ伝わる。
    /// 出血はしない。痛み・よろめき・骨折(胸は肋骨)・気絶(頭は脳しんとう)、重い弾なら体の中の出血。頭でも即死しない
    /// </summary>
    private void BluntHit(BodyPart part, BodyRegion region, float hitSeverity, float amount, Vector3 point, Vector3 direction)
    {
        // 防具ごしでは、部位の倍率(手足は弱い)は使わず、弾のエネルギーの一部がそのまま伝わる
        float blunt = Mathf.Max(hitSeverity, 0f) * AmmoLevel.BluntTransfer;
        regionDamage[(int)region] += blunt * 45f;
        var result = new System.Text.StringBuilder();
        Pain = Mathf.Clamp01(Pain + B.painPerHit * blunt * 1.5f);   // 打撲は、とても痛い

        bool torso = region == BodyRegion.Thorax || region == BodyRegion.Stomach;
        if (part == BodyPart.Head)
        {
            if (UnityEngine.Random.value < Mathf.InverseLerp(B.bluntConcussion.x, B.bluntConcussion.y, blunt))
            {
                Knockout(UnityEngine.Random.Range(B.concussionDuration.x, Mathf.Max(B.concussionDuration.x, B.concussionDuration.y)), M.wakeFromConcussion);
                result.Append(" 脳しんとうで気絶");
            }
        }
        else if (region == BodyRegion.Thorax)
        {
            if (!fractured[(int)region] && UnityEngine.Random.value < Mathf.InverseLerp(B.bluntRibFracture.x, B.bluntRibFracture.y, blunt))
            {
                fractured[(int)region] = true;   // 肋骨の骨折(添え木では固定できない。息をするたびに痛む)
                result.Append(" 肋骨の骨折");
            }
        }
        else if (IsLimb(region))
        {
            if (!fractured[(int)region] && UnityEngine.Random.value < FractureChance(part) * B.fractureChanceScale * Mathf.InverseLerp(0.2f, 1f, blunt))
            {
                fractured[(int)region] = true;
                splinted[(int)region] = false;
                result.Append(" 骨折");
            }
        }
        if (torso)
        {
            if (UnityEngine.Random.value < Mathf.InverseLerp(B.bluntKnockout.x, B.bluntKnockout.y, blunt))
            {
                Knockout(TorsoShockTime(blunt * 2f), M.wakeFromShock);
                result.Append(" 衝撃で気絶");
            }
            if (UnityEngine.Random.value < Mathf.InverseLerp(B.bluntInternal.x, B.bluntInternal.y, blunt))
            {
                wounds.Add(new Wound { region = region, kind = WoundKind.Heavy, baseRate = B.heavyBleedRate * blunt, timeLeft = float.MaxValue, internalBleed = true, source = "臓器" });
                RecalculateBleed();
                result.Append(" 体の中の出血");
            }
        }

        if (logHits) Debug.Log($"[Health] {name} {part}({region}) 貫通せず(伝わった重さ {blunt:0.00}){result}  血液 {Current:0.0}/{B.bloodVolume:0}");
        Damaged?.Invoke(blunt * 45f * 2f, part, Current);   // 止まった弾も、体は大きく揺さぶられる(よろめき・緊張)
        CheckThresholds(point, direction);
    }

    /// <summary>
    /// 落下のけが(height = 落ちた高さ m)。高いほど、脚の骨折・痛み・体の中の出血・気絶・死亡が起きやすい
    /// </summary>
    public void TakeFall(float height)
    {
        if (!IsAlive || height <= B.fallSafeHeight) return;
        float t = Mathf.InverseLerp(B.fallSafeHeight, B.fallFractureHeight, height);   // 0〜1: 脚へのけがの強さ
        float severe = Mathf.InverseLerp(4f, B.fallSevereHeight, height);          // 0〜1: 体へのけがの強さ
        var result = new System.Text.StringBuilder();

        // 死亡(高いほど起きやすい。15m で半分)
        float death = height <= B.fallDeathStartHeight ? 0f
            : height <= B.fallDeathHalfHeight ? 0.5f * Mathf.InverseLerp(B.fallDeathStartHeight, B.fallDeathHalfHeight, height)
            : 0.5f + 0.5f * Mathf.InverseLerp(B.fallDeathHalfHeight, B.fallDeathCertainHeight, height);
        if (UnityEngine.Random.value < death)
        {
            if (logHits) Debug.Log($"[Health] {name} {height:0.0}m から落ちて死亡");
            Damaged?.Invoke(100f, BodyPart.Foot, 0f);
            Die(transform.position, Vector3.zero);
            return;
        }

        // 脚: 骨折(片脚ずつ)と痛み
        foreach (BodyRegion leg in new[] { BodyRegion.LeftLeg, BodyRegion.RightLeg })
            if (!fractured[(int)leg] && UnityEngine.Random.value < t * t * 0.85f)
            {
                fractured[(int)leg] = true;
                splinted[(int)leg] = false;
                regionHits[(int)leg]++;
                result.Append($" {leg} 骨折");
            }
        Pain = Mathf.Clamp01(Pain + 0.2f + 0.6f * t);

        // 体: 体の中の出血(包帯では止まらない)と、すぐの失血
        if (severe > 0f)
        {
            if (UnityEngine.Random.value < severe * 0.8f)
            {
                wounds.Add(new Wound { region = BodyRegion.Stomach, kind = WoundKind.Heavy, baseRate = B.heavyBleedRate * 0.5f, timeLeft = float.MaxValue, internalBleed = true, source = "臓器" });
                RecalculateBleed();
                result.Append(" 体の中の出血");
            }
            Current -= severe * 600f;
            regionHits[(int)BodyRegion.Stomach]++;
        }

        // 気絶(頭を打つ)
        if (UnityEngine.Random.value < severe * 0.7f)
        {
            Knockout(UnityEngine.Random.Range(B.knockoutDuration.x, Mathf.Max(B.knockoutDuration.x, B.knockoutDuration.y)), M.wakeFromFall);
            result.Append(" 気絶");
        }

        if (logHits) Debug.Log($"[Health] {name} {height:0.0}m から落下{result}  血液 {Current:0.0}/{B.bloodVolume:0}");
        Damaged?.Invoke(Mathf.Lerp(20f, 90f, Mathf.Max(t, severe)), BodyPart.Foot, Current);
        CheckThresholds(transform.position, Vector3.zero);
    }

    /// <summary>IDamageable: 部位のない被弾(胴体に当たったとみなす)。値は傷の重さ(5.56mm の胴体 = 1)</summary>
    public void TakeDamage(float hitSeverity)
    {
        TakeHit(hitSeverity, null, transform.position, Vector3.zero);
    }

    /// <summary>当たった部位で、傷の種類を決める。できた傷の説明(ログ用)を返す</summary>
    private string RollWound(BodyPart part, BodyRegion region, float severity)
    {
        if (!B.bleedingEnabled || B.bleedChanceScale <= 0f) return "";
        float s = Mathf.Clamp(severity, 0.5f, 3f) * B.bleedChanceScale;   // 重い弾ほど、深い傷になりやすい
        float heavy, light;
        switch (part)
        {
            case BodyPart.Neck: heavy = 0.6f; light = 0.4f; break;
            case BodyPart.Chest: heavy = 0.55f; light = 0.4f; break;
            case BodyPart.Stomach:
            case BodyPart.Pelvis: heavy = 0.6f; light = 0.35f; break;
            case BodyPart.UpperLeg: heavy = 0.3f; light = 0.6f; break;
            case BodyPart.UpperArm: heavy = 0.2f; light = 0.6f; break;
            case BodyPart.LowerLeg:
            case BodyPart.LowerArm: heavy = 0.1f; light = 0.6f; break;
            default: heavy = 0f; light = 0.5f; break;   // 手・足
        }
        float roll = UnityEngine.Random.value;
        WoundKind kind;
        float rate;
        if (roll < heavy * s)
        {
            kind = WoundKind.Heavy;
            rate = part == BodyPart.Neck ? B.neckArterialRate : IsLeg(region) ? B.legArterialRate : IsArm(region) ? B.armArterialRate : B.heavyBleedRate;
        }
        else if (roll < (heavy + light) * s)
        {
            kind = WoundKind.Light;
            rate = B.lightBleedRate;
        }
        else return "";

        // 同じ部位に、軽い出血・重い出血は、いくつでも重なる
        rate *= Mathf.Max(severity, 1f);   // 重い弾ほど、傷が大きく、出血が速い
        wounds.Add(new Wound
        {
            region = region, kind = kind, baseRate = rate,
            needed = kind == WoundKind.Light ? Mathf.Max(M.lightBandagesNeeded, 1) : Mathf.Max(M.heavyBandagesNeeded, 1),
            timeLeft = kind == WoundKind.Light ? B.lightBleedDuration : float.MaxValue,
        });
        RecalculateBleed();
        return kind == WoundKind.Heavy ? " 重い出血" : " 軽い出血";
    }

    /// <summary>
    /// 当たった場所で倒れる: 心臓・大きな血管(手当てできない速い出血)・臓器(体の中の出血)・背骨(動けない)・痛みと衝撃。
    /// 確率は 5.56mm 1 発あたりで、弾が重いほど上がる(1 −(1 − 確率)^重さ)
    /// </summary>
    private string RollVitalHit(BodyPart part, BodyRegion region, float severity)
    {
        if (!B.vitalHitsEnabled) return "";
        string result = "";
        bool chest = part == BodyPart.Chest;
        bool torso = chest || part == BodyPart.Stomach || part == BodyPart.Pelvis;
        if (chest && Roll(B.heartChance, severity))
        {
            AddInternal(region, B.heartBleedRate, "心臓");
            result += " 心臓";
        }
        else if (torso && Roll(B.majorVesselChance, severity))
        {
            AddInternal(region, B.majorVesselBleedRate, "大きな血管");
            result += " 大きな血管";
        }
        else if (torso && Roll(B.organChance, severity))
        {
            AddInternal(region, B.organBleedRate * Mathf.Max(severity, 1f), chest ? "肺" : "臓器");
            result += chest ? " 肺" : " 臓器";
        }
        float spine = part == BodyPart.Neck ? B.neckSpineChance : torso ? B.spineChance : 0f;
        if (!SpinalInjury && Roll(spine, severity))
        {
            SpinalInjury = true;
            result += " 背骨(動けない)";
        }
        // 痛みと衝撃: 痛みが 60% を超えると、倒れることがある(腕・脚でも)。胴は、重症度で 30 秒〜2 分
        if (Roll(B.painCollapseChance * Mathf.InverseLerp(0.6f, 1f, Pain), severity))
        {
            float time = torso || part == BodyPart.Neck ? TorsoShockTime(severity)
                : UnityEngine.Random.Range(B.painCollapseDuration.x, Mathf.Max(B.painCollapseDuration.x, B.painCollapseDuration.y));
            Knockout(time, torso || part == BodyPart.Neck ? M.wakeFromShock : M.wakeFromPain);
            result += " 痛みと衝撃で倒れた";
        }
        return result;
    }

    /// <summary>気絶させる(seconds 秒)。wakeable = ほかの人が起こせる気絶か</summary>
    private void Knockout(float seconds, bool wakeable)
    {
        if (Time.time >= knockoutUntil) knockedAt = Time.time;
        knockoutUntil = Mathf.Max(knockoutUntil, Time.time + seconds);
        if (!wakeable) noWakeUntil = Mathf.Max(noWakeUntil, Time.time + seconds);
    }

    /// <summary>
    /// ほかの人が、今、起こせるか。時間で覚める気絶(ショック・痛みなど。医療データで選ぶ)だけ。
    /// 失血(血液が意識を失う量より少ない)・背骨・起こせない気絶(脳しんとうなど)のときと、倒れた直後は、起こせない
    /// </summary>
    public bool CanBeWoken => IsAlive && IsUnconscious && !SpinalInjury && Ratio > B.unconsciousRatio
                              && Time.time < knockoutUntil && Time.time >= noWakeUntil && Time.time - knockedAt >= M.wakeMinDownTime;

    /// <summary>起こす(ほかのプレイヤー・ボットが使う)。起きたら true</summary>
    public bool WakeUp()
    {
        if (!CanBeWoken) return false;
        knockoutUntil = Time.time;
        if (logHits) Debug.Log($"[Health] {name} 起こされた");
        CheckThresholds(transform.position, Vector3.zero);
        return !IsUnconscious;
    }

    /// <summary>
    /// 胴への被弾のショックで倒れている時間(秒)。重症度(この弾の重さと、失った血液の量)で、Trauma Knockout Duration の x〜y。少しばらつく
    /// </summary>
    private float TorsoShockTime(float severity)
    {
        float hit = Mathf.InverseLerp(B.torsoShockSeverity.x, B.torsoShockSeverity.y, severity);
        float blood = Mathf.InverseLerp(1f, B.unconsciousRatio, Ratio);
        float k = Mathf.Clamp01(Mathf.Lerp(hit, blood, B.torsoShockBloodWeight) + UnityEngine.Random.Range(-0.1f, 0.1f));
        return Mathf.Lerp(B.traumaKnockoutDuration.x, B.traumaKnockoutDuration.y, k);
    }

    /// <summary>5.56mm 1 発あたりの確率を、弾の重さで強めて振る</summary>
    private static bool Roll(float chance, float severity)
    {
        if (chance <= 0f) return false;
        float p = 1f - Mathf.Pow(1f - Mathf.Clamp01(chance), Mathf.Max(severity, 0.05f));
        return UnityEngine.Random.value < p;
    }

    private void AddInternal(BodyRegion region, float rate, string source)
    {
        wounds.Add(new Wound { region = region, kind = WoundKind.Heavy, baseRate = rate, timeLeft = float.MaxValue, internalBleed = true, source = source });
        RecalculateBleed();
    }

    private static float FractureChance(BodyPart part) => part switch
    {
        BodyPart.UpperLeg => 0.35f,
        BodyPart.LowerLeg => 0.45f,
        BodyPart.UpperArm => 0.35f,
        BodyPart.LowerArm => 0.4f,
        BodyPart.Hand => 0.3f,
        BodyPart.Foot => 0.3f,
        _ => 0f,
    };

    private void RecalculateBleed()
    {
        float total = 0f;
        foreach (Wound w in wounds)
        {
            // 包帯を巻くごとに弱まり(要る数を巻くと止まる)、止血帯を巻いた腕・脚は、さらに遅くなる。体の中の出血は、手当てでは変わらない
            float r = w.baseRate;
            if (!w.internalBleed)
            {
                r *= 1f - Mathf.Clamp01(w.bandages / (float)Mathf.Max(w.needed, 1));
                if (IsLimb(w.region) && tourniquet[(int)w.region]) r *= M.tourniquetBleedFactor;
            }
            w.rate = r;
            total += r;
        }
        BleedRate = total;
        BleedChanged?.Invoke(BleedRate);
    }

    private float PainFloor()
    {
        float floor = 0f;
        for (int i = 0; i < RegionCount; i++)
        {
            if (fractured[i]) floor = Mathf.Max(floor, splinted[i] ? M.splintedPain : i == (int)BodyRegion.Thorax ? B.fracturePain * 0.6f : B.fracturePain);
            if (tourniquet[i]) floor = Mathf.Max(floor, M.tourniquetPain);
        }
        return floor;
    }

    // ================================================================
    // 部位
    // ================================================================

    public static bool IsLimb(BodyRegion r) => r == BodyRegion.LeftArm || r == BodyRegion.RightArm || r == BodyRegion.LeftLeg || r == BodyRegion.RightLeg;
    public static bool IsLeg(BodyRegion r) => r == BodyRegion.LeftLeg || r == BodyRegion.RightLeg;
    public static bool IsArm(BodyRegion r) => r == BodyRegion.LeftArm || r == BodyRegion.RightArm;

    /// <summary>部位を、体の区分にする。腕と脚の左右は、当たった部位の場所(体から見て右か左か)で決める</summary>
    public BodyRegion RegionOf(BodyPart part, Transform zone)
    {
        bool right = zone == null || transform.InverseTransformPoint(zone.position).x >= 0f;
        switch (part)
        {
            case BodyPart.Head:
            case BodyPart.Neck: return BodyRegion.Head;
            case BodyPart.Chest: return BodyRegion.Thorax;
            case BodyPart.Stomach:
            case BodyPart.Pelvis: return BodyRegion.Stomach;
            case BodyPart.UpperArm:
            case BodyPart.LowerArm:
            case BodyPart.Hand: return right ? BodyRegion.RightArm : BodyRegion.LeftArm;
            default: return right ? BodyRegion.RightLeg : BodyRegion.LeftLeg;
        }
    }

    /// <summary>その区分に受けたダメージの合計</summary>
    public float RegionDamage(BodyRegion r) => regionDamage[(int)r];
    /// <summary>その区分に当たった回数</summary>
    public int RegionHits(BodyRegion r) => regionHits[(int)r];
    /// <summary>その区分の、止まっていない傷の数(heavy = 重い傷と動脈 / 軽い傷)</summary>
    public int RegionWounds(BodyRegion r, bool heavy)
    {
        int n = 0;
        foreach (Wound w in wounds) if (w.region == r && (w.kind != WoundKind.Light) == heavy) n++;
        return n;
    }
    /// <summary>その区分の、種類ごとの傷の数(体の中の出血は除く)</summary>
    public int RegionWoundCount(BodyRegion r, WoundKind kind)
    {
        int n = 0;
        foreach (Wound w in wounds) if (w.region == r && w.kind == kind && !w.internalBleed) n++;
        return n;
    }
    /// <summary>その区分の、その種類の傷に巻いた包帯の数と、止めるのに要る数の合計(体の中の出血は除く)</summary>
    public void RegionBandageProgress(BodyRegion r, WoundKind kind, out int applied, out int needed)
    {
        applied = needed = 0;
        foreach (Wound w in wounds)
            if (w.region == r && w.kind == kind && !w.internalBleed) { applied += w.bandages; needed += w.needed; }
    }
    /// <summary>その区分に、体の中の出血(手当てでは止まらない)があるか</summary>
    /// <summary>その区分の、体の中の出血の場所(心臓・大きな血管・肺・臓器。重なりは除く)</summary>
    public List<string> RegionInternalSources(BodyRegion r)
    {
        var list = new List<string>();
        foreach (Wound w in wounds)
            if (w.region == r && w.internalBleed && !list.Contains(w.source ?? "体の中")) list.Add(w.source ?? "体の中");
        return list;
    }

    /// <summary>血液が減っていく速さ(1 秒あたり。出血 − 輸血)。増えていれば負</summary>
    public float NetBloodLossRate => BleedRate - (TransfusionRemaining > 0f ? transfusionRate : 0f);

    /// <summary>このままだと、意識を失うまでの時間(秒)。減っていない・すでに失っていれば −1</summary>
    public float TimeToBloodUnconscious => TimeToRatio(B.unconsciousRatio);

    /// <summary>このままだと、死亡するまでの時間(秒)。減っていなければ −1</summary>
    public float TimeToBloodDeath => TimeToRatio(B.deathRatio);

    private float TimeToRatio(float ratio)
    {
        float left = Current - ratio * B.bloodVolume;
        float rate = NetBloodLossRate;
        return left <= 0f || rate <= 0.0001f ? -1f : left / rate;
    }

    /// <summary>気絶(ショック・脳しんとうなど、時間で覚めるもの)の残り時間(秒)。気絶していなければ 0</summary>
    public float KnockoutTimeLeft => Mathf.Max(0f, knockoutUntil - Time.time);

    /// <summary>意識が無い理由(画面用)。意識があれば空</summary>
    public string UnconsciousReason => !IsAlive || !IsUnconscious ? ""
        : SpinalInjury ? "背骨の損傷"
        : Ratio <= B.unconsciousRatio ? "失血"
        : "気絶";

    public bool RegionInternalBleed(BodyRegion r)
    {
        foreach (Wound w in wounds) if (w.region == r && w.internalBleed) return true;
        return false;
    }
    /// <summary>その区分の出血(1 秒あたり)</summary>
    /// <summary>その区分に、外から見える出血があるか(体の中の出血は含まない)</summary>
    public bool RegionBleedingExternally(BodyRegion r)
    {
        foreach (Wound w in wounds) if (w.region == r && !w.internalBleed && w.rate > 0f) return true;
        return false;
    }

    public float RegionBleedRate(BodyRegion r)
    {
        float n = 0f;
        foreach (Wound w in wounds) if (w.region == r) n += w.rate;
        return n;
    }
    /// <summary>その区分に、包帯で手当てできる(まだ巻いていない)傷があるか</summary>
    public bool RegionNeedsBandage(BodyRegion r)
    {
        foreach (Wound w in wounds) if (w.region == r && !w.internalBleed) return true;
        return false;
    }
    public bool IsFractured(BodyRegion r) => fractured[(int)r];
    public bool IsSplinted(BodyRegion r) => splinted[(int)r];
    public bool HasTourniquet(BodyRegion r) => tourniquet[(int)r];

    // ================================================================
    // 手当て(BandageUser が、使う時間をかけたあとに呼ぶ)
    // ================================================================

    /// <summary>
    /// 包帯 1 つ: その部位の、いちばん出血の多い傷に巻く(軽い出血は 1 つ、重い出血は 3 つで止まる。巻くごとに弱まる)。
    /// 部位を指定しなければ、いちばん出血の多い部位
    /// </summary>
    public bool ApplyBandage(BodyRegion? region = null)
    {
        BodyRegion? r = region ?? WorstBandageRegion();
        if (!IsAlive || r == null || !RegionNeedsBandage(r.Value)) return false;
        Wound target = null;
        foreach (Wound w in wounds)
            if (w.region == r.Value && !w.internalBleed && (target == null || w.rate > target.rate)) target = w;
        if (target == null) return false;
        target.bandages++;
        if (target.bandages >= target.needed) wounds.Remove(target);   // 止まった
        RecalculateBleed();
        if (logHits) Debug.Log($"[Health] {name} {r.Value} に包帯 → 出血 1 分に {BleedRate * 60f:0.0}");
        return true;
    }

    /// <summary>包帯がいちばん効く部位(巻いていない傷の出血が多い部位)。無ければ null</summary>
    public BodyRegion? WorstBandageRegion()
    {
        BodyRegion? best = null;
        float bestRate = 0f;
        for (int i = 0; i < RegionCount; i++)
        {
            float rate = 0f;
            foreach (Wound w in wounds) if ((int)w.region == i && !w.internalBleed) rate += w.rate;
            if (rate > bestRate) { bestRate = rate; best = (BodyRegion)i; }
        }
        return best;
    }

    /// <summary>止血帯: 腕・脚の出血を、半分の速さにする(Tourniquet Bleed Factor。そのあと受けた傷も)。止めるのは包帯。その腕・脚は、ぶれる・遅くなる。痛い</summary>
    public bool ApplyTourniquet(BodyRegion? limb = null)
    {
        BodyRegion? r = limb ?? WorstLimbBleed();
        if (!IsAlive || r == null || !IsLimb(r.Value) || tourniquet[(int)r.Value]) return false;
        tourniquet[(int)r.Value] = true;
        RecalculateBleed();
        Pain = Mathf.Max(Pain, M.tourniquetPain);
        if (logHits) Debug.Log($"[Health] {name} {r.Value} に止血帯 → 出血 1 分に {BleedRate * 60f:0.0}");
        return true;
    }

    /// <summary>出血のいちばん多い腕・脚(止血帯をまだ巻いていないもの)。無ければ null</summary>
    public BodyRegion? WorstLimbBleed()
    {
        BodyRegion? best = null;
        float bestRate = 0f;
        foreach (BodyRegion r in new[] { BodyRegion.LeftArm, BodyRegion.RightArm, BodyRegion.LeftLeg, BodyRegion.RightLeg })
        {
            if (tourniquet[(int)r]) continue;
            float rate = RegionBleedRate(r);
            if (rate > bestRate) { bestRate = rate; best = r; }
        }
        return best;
    }

    /// <summary>添え木: 骨折を固定する。部位を指定しなければ、固定していない骨折(脚を先に)</summary>
    public bool ApplySplint(BodyRegion? limb = null)
    {
        BodyRegion? r = limb ?? UnsplintedFracture();
        if (!IsAlive || r == null || !IsLimb(r.Value) || !fractured[(int)r.Value] || splinted[(int)r.Value]) return false;   // 肋骨は固定できない
        splinted[(int)r.Value] = true;
        if (logHits) Debug.Log($"[Health] {name} {r.Value} に添え木");
        return true;
    }

    /// <summary>固定していない骨折(脚を先に)。無ければ null</summary>
    public BodyRegion? UnsplintedFracture()
    {
        foreach (BodyRegion r in new[] { BodyRegion.LeftLeg, BodyRegion.RightLeg, BodyRegion.LeftArm, BodyRegion.RightArm })
            if (fractured[(int)r] && !splinted[(int)r]) return r;
        return null;
    }

    /// <summary>鎮痛剤を飲む(少しあとから、しばらく痛みを抑える)。効いている間は飲めない</summary>
    public bool TakePainkiller()
    {
        if (!IsAlive) return false;
        painkillerTakenAt = Time.time;
        return true;
    }

    /// <summary>輸血を始める(volume を、duration 秒かけて戻す)。輸血中は始められない</summary>
    public bool StartTransfusion(float volume, float duration)
    {
        if (!IsAlive || TransfusionRemaining > 0f || Current >= B.bloodVolume) return false;
        TransfusionRemaining = Mathf.Max(volume, 0f);
        transfusionRate = TransfusionRemaining / Mathf.Max(duration, 0.1f);
        return true;
    }

    /// <summary>血液を戻す(すぐに)</summary>
    public void Heal(float amount)
    {
        if (!IsAlive) return;
        Current = Mathf.Min(B.bloodVolume, Current + Mathf.Max(0f, amount));
        CheckThresholds(transform.position, Vector3.zero);
    }

    private void Die(Vector3 point, Vector3 direction)
    {
        if (!IsAlive) return;
        IsAlive = false;
        wounds.Clear();
        BleedRate = 0f;
        TransfusionRemaining = 0f;
        BleedChanged?.Invoke(0f);
        if (isPlayer) FpsInput.Unconscious = true;   // 死亡したプレイヤーは、操作できない
        Died?.Invoke();
        if (ragdollOnDeath && ragdoll != null)
        {
            ragdoll.SetRagdoll(true);
            if (direction.sqrMagnitude > 0.0001f) ragdoll.AddImpulseAt(point, direction.normalized * deathImpulse);
        }
    }
}
