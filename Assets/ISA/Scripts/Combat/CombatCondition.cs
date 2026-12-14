using UnityEngine;

/// <summary>
/// 体の状態(Health)・サプレッションによる、ゲーム上のデバフ(不利な状態)と、心拍の表現。プレイヤーのルートに付ける。
/// 移動・スタミナ・銃のブレ・ADS・心拍の脈動に、影響する。
///
/// 骨折・止血帯(手当てするまで続く):
///   脚 … 骨折: とても遅く、走れない / 添え木で固定: 少し遅く、走れない / 止血帯: 遅く、走れない
///   腕 … 骨折: 銃が大きくぶれる / 添え木: 少しぶれる / 止血帯: ぶれる
/// 胴体への被弾 … スタミナを失い、少しの間、回復しない
/// 痛み(Health.EffectivePain。鎮痛剤で抑える): 銃がぶれる、緊張(心拍)が下がらない
/// 失血: 15% で、スタミナの最大が少し減る。ショック(Health の Shock Ratio): 遅い、スタミナの最大が減る、ぶれる、走れない
/// サプレッション: 銃のブレが増える、ADS に入るのが遅い、立っているときの移動が少し遅い(反動は増えない)
/// 心拍: 被弾・サプレッション・超瀕死・出血で、緊張(0〜1)が上がり、ゆっくり下がる。
///       緊張が高いと、心拍数が上がり、呼吸が速く・大きくなり、心拍に合わせて照準が脈打つ(ADS で強い)。
/// 同じ部位が重ねて当たっても、効果は足さず、時間を延ばす。
/// </summary>
[RequireComponent(typeof(Health))]
public class CombatCondition : MonoBehaviour
{
    [Header("=== 被弾: 胴体 ===")]
    [Tooltip("胴体(胸・腹・骨盤)に当たったとき、失うスタミナ(最大に対する割合)")]
    [Range(0f, 1f)] public float torsoStaminaLoss = 0.15f;
    [Tooltip("胴体に当たったあと、スタミナが回復しない時間(秒)")]
    public float torsoRegenBlock = 3f;

    [Header("=== サプレッション ===")]
    [Tooltip("レベル 1 のとき、歩き・マウスのブレが増える割合(0.5 = 1.5 倍)。呼吸ブレは、Suppression.swayBoost")]
    public float suppressionMoveSwayBoost = 0.5f;
    [Tooltip("レベル 1 のとき、ADS に入る時間が増える割合(0.4 = +40%)")]
    public float suppressionAdsTimeBoost = 0.4f;
    [Tooltip("レベル 1 のとき、立っているときの移動の速さの倍率(身をかがめる動き)")]
    [Range(0.5f, 1f)] public float suppressionStandSpeed = 0.9f;

    [Header("=== 心拍(緊張) ===")]
    public float restingBpm = 65f;
    public float maxBpm = 175f;
    [Tooltip("ダメージ 45 の被弾 1 発で、緊張が上がる量(0〜1)")]
    [Range(0f, 1f)] public float stressPerHit = 0.5f;
    [Tooltip("サプレッションのレベル 1 のとき、緊張が下がらない下限")]
    [Range(0f, 1f)] public float suppressionStress = 0.8f;
    [Tooltip("ショックのとき、緊張が下がらない下限")]
    [Range(0f, 1f)] public float criticalStress = 0.7f;
    [Tooltip("出血しているとき、緊張が下がらない下限")]
    [Range(0f, 1f)] public float bleedingStress = 0.3f;
    [Tooltip("緊張が下がる速さ(1/秒)。0.08 で、最大から約 12 秒")]
    public float stressDecay = 0.08f;
    [Tooltip("緊張 1 のとき、呼吸が速くなる割合(0.8 = 1.8 倍)")]
    public float breathRateBoost = 0.8f;
    [Tooltip("緊張 1 のとき、呼吸ブレが大きくなる割合(1 = 2 倍)")]
    public float breathAmplitudeBoost = 1f;
    [Tooltip("緊張 1 のとき、心拍に合わせて、銃口が上下に脈打つ大きさ(度)。ADS では pulseAdsScale 倍")]
    public float pulseDegrees = 0.25f;
    public float pulseAdsScale = 1.5f;

    // ---- 外へ出す値 ----
    /// <summary>緊張(0〜1)</summary>
    public float Stress { get; private set; }
    /// <summary>見た目・動きに使う緊張(0〜1)。Stress は被弾で一気に上がるので、そのまま使うと、脈打ちの大きさが飛ぶ。なめらかに追いかける</summary>
    public float StressSmooth { get; private set; }
    /// <summary>今の心拍数(回/分)</summary>
    public float HeartRate => Mathf.Lerp(restingBpm, maxBpm, Stress);
    /// <summary>心拍の位相(0〜1)</summary>
    public float HeartPhase { get; private set; }
    /// <summary>心拍の波形(0〜1。「ドクッ・ドクッ」と 2 回ずつ盛り上がる)</summary>
    public float Beat { get; private set; }

    /// <summary>脚が使いにくい(骨折・止血帯)</summary>
    public bool IsLegInjured => LegSpeed < 0.999f;
    /// <summary>腕が使いにくい(骨折・止血帯)</summary>
    public bool IsArmInjured => ArmSway > 1.001f;

    /// <summary>脚の状態による、移動の速さの倍率(いちばん悪い脚)</summary>
    private float LegSpeed
    {
        get
        {
            float m = 1f;
            foreach (BodyRegion r in new[] { BodyRegion.LeftLeg, BodyRegion.RightLeg })
            {
                if (health.IsFractured(r)) m = Mathf.Min(m, health.IsSplinted(r) ? M.legSplintedSpeed : B.legFractureSpeed);
                if (health.HasTourniquet(r)) m = Mathf.Min(m, M.legTourniquetSpeed);
            }
            return m;
        }
    }

    /// <summary>腕の状態による、銃のブレの倍率(いちばん悪い腕)</summary>
    private float ArmSway
    {
        get
        {
            float m = 1f;
            foreach (BodyRegion r in new[] { BodyRegion.LeftArm, BodyRegion.RightArm })
            {
                if (health.IsFractured(r)) m = Mathf.Max(m, health.IsSplinted(r) ? M.armSplintedSway : B.armFractureSway);
                if (health.HasTourniquet(r)) m = Mathf.Max(m, M.armTourniquetSway);
            }
            return m;
        }
    }

    /// <summary>重い弾の衝撃で、よろめいている(0〜1。時間とともに弱まる)</summary>
    public float Stun => stunMaxTime > 0f ? Mathf.Clamp01(stunTimer / stunMaxTime) : 0f;

    /// <summary>移動の速さの倍率(脚・ショック・サプレッション・よろめき)</summary>
    public float SpeedMultiplier
    {
        get
        {
            float m = LegSpeed * Mathf.Lerp(1f, B.stunSpeed, Stun);
            if (health.IsCritical) m *= B.criticalSpeedMultiplier;
            if (suppression != null && player != null && player.State == FpsPlayer.PlayerState.Stand)
                m *= Mathf.Lerp(1f, suppressionStandSpeed, suppression.Level);
            return m;
        }
    }

    /// <summary>ダッシュできない状態か(脚の骨折・止血帯、ショック)</summary>
    public bool SprintBlocked => IsLegInjured || Stun > 0f || (B.criticalBlocksSprint && health.IsCritical);

    /// <summary>スタミナの最大の割合(失血で下がる)</summary>
    public float StaminaCap => (health.IsCritical ? B.criticalStaminaCap : health.Ratio <= 0.85f ? B.bloodLossStaminaCap : 1f)
                               * (health.IsFractured(BodyRegion.Thorax) ? B.ribFractureStaminaCap : 1f);   // 肋骨が折れていると、深く息ができない

    /// <summary>呼吸ブレの倍率(腕・超瀕死・サプレッション・緊張)</summary>
    public float BreathSwayScale
    {
        get
        {
            float m = ArmCriticalSway * (health.IsFractured(BodyRegion.Thorax) ? B.ribFractureBreathSway : 1f);
            if (suppression != null) m *= 1f + suppression.Level * suppression.swayBoost;
            return m * (1f + Stress * breathAmplitudeBoost);
        }
    }

    /// <summary>歩き・マウスのブレの倍率(腕・超瀕死・サプレッション)</summary>
    public float MoveSwayScale
    {
        get
        {
            float m = ArmCriticalSway;
            if (suppression != null) m *= 1f + suppression.Level * suppressionMoveSwayBoost;
            return m;
        }
    }

    /// <summary>ADS に入る時間の倍率(サプレッション)</summary>
    public float AdsTimeScale => suppression != null ? 1f + suppression.Level * suppressionAdsTimeBoost : 1f;

    /// <summary>呼吸の速さの倍率(緊張)</summary>
    public float BreathRateBoost => 1f + Stress * breathRateBoost;

    /// <summary>心拍に合わせた、銃口の脈打ち(度)。ADS の進み具合 adsBlend(0〜1)で、強さが変わる</summary>
    public float PulseDegreesNow(float adsBlend)
    {
        return Beat * pulseDegrees * StressSmooth * Mathf.Lerp(1f, pulseAdsScale, adsBlend);
    }

    private float ArmCriticalSway => ArmSway * (health.IsCritical ? B.criticalSwayMultiplier : 1f) * (1f + health.EffectivePain * B.painSwayBoost) * Mathf.Lerp(1f, B.stunSway, Stun);
    private float stunTimer, stunMaxTime;

    private Health health;
    private BodyDef B => health.Body;         // 骨折・痛み・よろめき・ショックの影響は、体のデータ
    private MedicalDef M => health.Medical;   // 添え木・止血帯の影響は、医療データ
    private FpsPlayer player;
    private Suppression suppression;

    void Awake()
    {
        health = GetComponent<Health>();
        player = GetComponent<FpsPlayer>();
        suppression = GetComponent<Suppression>();
    }

    void OnEnable()
    {
        health.Damaged += OnDamaged;
    }

    void OnDisable()
    {
        if (health != null) health.Damaged -= OnDamaged;
    }

    private void OnDamaged(float amount, BodyPart? part, float remaining)
    {
        // 緊張が上がる(ダメージ 45 を基準に、0.3〜2 倍)
        Stress = Mathf.Clamp01(Stress + stressPerHit * Mathf.Clamp(amount / 45f, 0.3f, 2f));

        // 重い弾の衝撃: 45 を超えた分だけ、よろめく(銃が大きくぶれ、遅く、走れない)
        float stun = Mathf.Min(Mathf.Max(amount - 45f, 0f) / 45f * B.stunPerDamage, B.stunMax);
        if (stun > stunTimer) { stunTimer = stun; stunMaxTime = stun; }

        if (!part.HasValue) return;
        switch (part.Value)
        {
            case BodyPart.Chest:
            case BodyPart.Stomach:
            case BodyPart.Pelvis:
                if (player != null) player.DrainStamina(player.maxStamina * torsoStaminaLoss, torsoRegenBlock);
                break;
        }
    }

    void Update()
    {
        float dt = Time.deltaTime;
        stunTimer = Mathf.Max(0f, stunTimer - dt);

        // 緊張: 下限(ショック・出血・痛み・サプレッション)より下には、下がらない
        float floor = health.EffectivePain * B.painStress;
        if (health.IsCritical) floor = Mathf.Max(floor, criticalStress);
        if (health.IsBleeding) floor = Mathf.Max(floor, bleedingStress);
        if (suppression != null) floor = Mathf.Max(floor, suppression.Level * suppressionStress);
        Stress = Mathf.Max(Mathf.MoveTowards(Stress, 0f, stressDecay * dt), floor);
        StressSmooth = Mathf.Lerp(StressSmooth, Stress, 1f - Mathf.Exp(-dt / 0.35f));

        // 心拍: 位相を積分する(心拍数が変わっても、跳ばない)。「ドクッ・ドクッ」の 2 つの山
        HeartPhase = (HeartPhase + HeartRate / 60f * dt) % 1f;
        Beat = Bump(HeartPhase, 0.06f, 0.035f) + 0.55f * Bump(HeartPhase, 0.32f, 0.05f);
    }

    private static float Bump(float phase, float center, float width)
    {
        float d = (phase - center) / width;
        return Mathf.Exp(-d * d);
    }
}
