using UnityEngine;

/// <summary>
/// ボットの恐怖。0(平静)〜1(パニック)。いろいろなことで上がり、時間で下がる。BotBrain が、レベルを読んで、行動を変える。
///
/// 上がるもの: 弾がすぐ近くをかすめる(近いほど) / 撃たれる / 近くで味方が倒れる(見える・近いほど) /
///           近くの敵の銃声 / 敵のほうが多い(近くの敵 − 近くの味方) / 血が減る(下限が上がる)
/// 下がるもの: 時間(落ち着く) / 近くに味方がいる(落ち着きやすい) / 敵を倒す(ほっとする)
/// ボットごとに、度胸(Bravery)が違う: 大きいほど、怖がりにくい。
///
/// 効果(BotBrain): 狙いが震える・ばらつく / 気づくのが遅れる / 近づかない / 身を低くする・伏せる /
///   敵が見えなくても、あてずっぽうに撃つ / 撃ち方が荒くなる(長い連射) / パニックなら、逃げる。
/// </summary>
[RequireComponent(typeof(Team))]
public class BotFear : MonoBehaviour
{
    public enum Stage { Calm, Nervous, Scared, Panic }

    [Header("=== 度胸 ===")]
    [Tooltip("基本の度胸(1 が標準。大きいほど、怖がりにくい)。BotBrain の Skill Level を使うときは、そちらから決まる")]
    public float baseBravery = 1f;
    [Tooltip("ボットごとの、度胸のばらつき(0.3 = 0.7〜1.3 倍)")]
    [Range(0f, 0.6f)] public float braveryVariation = 0.3f;

    [Header("=== 上がる量(度胸 1 のとき) ===")]
    [Tooltip("弾が頭をかすめたとき: 遠い(半径ぎりぎり)で、この量 → 真横で、この量")]
    public Vector2 nearMissGain = new Vector2(0.03f, 0.14f);
    [Tooltip("撃たれたときの基本の量と、傷の重さ(5.56mm の胴体 = 1)ごとに足す量")]
    public float hitGain = 0.25f;
    public float hitGainPerSeverity = 0.1f;
    [Tooltip("近くで味方が倒れたときの、いちばん近い(0m)ときの量。見えない・壁ごしなら半分")]
    public float allyDownGain = 0.3f;
    [Tooltip("味方が倒れたのを、怖がる距離(m)")]
    public float allyDownRange = 40f;
    [Tooltip("敵の銃声が、近い(0m)ときの、1 発あたりの量")]
    public float gunshotGain = 0.03f;
    [Tooltip("敵の銃声を怖がる距離(m)")]
    public float gunshotRange = 40f;
    [Tooltip("敵が味方より多いとき、1 秒あたり、差 1 人ごとに上がる量(近くだけ数える)")]
    public float outnumberedGain = 0.02f;
    [Tooltip("敵・味方を数える距離(m)")]
    public float countRange = 40f;

    [Header("=== 下がる量 ===")]
    [Tooltip("落ち着く速さ(1/秒)")]
    public float calmPerSecond = 0.06f;
    [Tooltip("近くの味方 1 人ごとに、落ち着く速さが増える割合(最大 3 人まで)")]
    public float allyCalmBonus = 0.4f;
    [Tooltip("味方を数える距離(m)")]
    public float allyCalmRange = 15f;
    [Tooltip("血が減っているときの恐怖の下限(血の割合が、ショックの境目〜気絶の境目の間で、0 → この値)")]
    public float woundedFloor = 0.5f;

    [Header("=== 段階の境目 ===")]
    public float nervousAt = 0.3f;
    public float scaredAt = 0.6f;
    public float panicAt = 0.85f;

    [Header("=== 効果の強さ ===")]
    [Tooltip("レベル 1 のとき、狙いのばらつきが増える割合(1.2 = 2.2 倍)")]
    public float spreadBoost = 1.2f;
    [Tooltip("レベル 1 のとき、敵に気づくまでの時間が増える割合")]
    public float reactionBoost = 0.5f;
    [Tooltip("レベル 1 のとき、体のふらつき(狙いの揺れ)が増える割合")]
    public float tremorBoost = 2f;

    /// <summary>恐怖のレベル(0〜1)</summary>
    public float Level { get; private set; }
    /// <summary>度胸(1 が標準)。基本の度胸 × ボットごとのばらつき</summary>
    public float Bravery => baseBravery * braveRoll;
    private float braveRoll = 1f;
    public Stage CurrentStage => Level >= panicAt ? Stage.Panic : Level >= scaredAt ? Stage.Scared : Level >= nervousAt ? Stage.Nervous : Stage.Calm;
    public bool Nervous => Level >= nervousAt;
    public bool Scared => Level >= scaredAt;
    public bool Panicked => Level >= panicAt;

    public float SpreadMultiplier => 1f + Level * spreadBoost;
    public float ReactionMultiplier => 1f + Level * reactionBoost;
    public float TremorMultiplier => 1f + Level * tremorBoost;

    private Team team;
    private Health health;
    private Suppression suppression;
    private float nextCount;
    private int nearbyAllies;

    void Awake()
    {
        team = GetComponent<Team>();
        health = GetComponent<Health>();
        suppression = GetComponent<Suppression>();
        braveRoll = 1f + Random.Range(-braveryVariation, braveryVariation);
    }

    void OnEnable()
    {
        if (health != null) health.Damaged += OnDamaged;
        if (suppression != null) suppression.NearMiss += OnNearMiss;
        Team.AnyDied += OnAnyDied;
        SoundEvents.Emitted += OnSound;
    }

    void OnDisable()
    {
        if (health != null) health.Damaged -= OnDamaged;
        if (suppression != null) suppression.NearMiss -= OnNearMiss;
        Team.AnyDied -= OnAnyDied;
        SoundEvents.Emitted -= OnSound;
    }

    /// <summary>恐怖を足す(度胸で割る)</summary>
    public void Add(float amount) { Level = Mathf.Clamp01(Level + amount / Mathf.Max(Bravery, 0.2f)); }

    /// <summary>ほっとした(敵を倒したなど)。恐怖を減らす</summary>
    public void Relieve(float amount) { Level = Mathf.Clamp01(Level - amount * Bravery); }

    void Update()
    {
        // 1 秒に 2 回、近くの敵・味方を数える(敵が多いほど怖い。味方がいると、落ち着きやすい)
        if (Time.time >= nextCount)
        {
            nextCount = Time.time + 0.5f;
            Count();
        }

        // 時間で落ち着く。近くに味方がいるほど、速い。血が減っていると、下限がある
        float calm = calmPerSecond * (1f + allyCalmBonus * Mathf.Min(nearbyAllies, 3));
        float floor = WoundedFloor();
        if (Level > floor) Level = Mathf.Max(floor, Level - calm * Time.deltaTime);
        else Level = floor;
    }

    private float WoundedFloor()
    {
        if (health == null || !health.IsAlive) return 0f;
        // 血の割合: ショック(70%)で 0 → 気絶(60%)に近づくほど、下限が上がる
        float t = Mathf.InverseLerp(0.7f, 0.6f, health.Ratio);
        return Mathf.Clamp01(t) * woundedFloor;
    }


    private void Count()
    {
        int enemies = 0, allies = 0;
        float r2 = countRange * countRange;
        float ally2 = allyCalmRange * allyCalmRange;
        nearbyAllies = 0;
        for (int i = 0; i < Team.All.Count; i++)
        {
            Team t = Team.All[i];
            if (t == null || t == team || !t.IsActive) continue;
            float d2 = (t.transform.position - transform.position).sqrMagnitude;
            if (team.IsEnemyOf(t)) { if (d2 <= r2) enemies++; }
            else if (t.id == team.id)
            {
                if (d2 <= r2) allies++;
                if (d2 <= ally2) nearbyAllies++;
            }
        }
        int diff = enemies - (allies + 1);   // 自分も数える
        if (diff > 0 && enemies > 0) Add(outnumberedGain * diff * 0.5f);   // 0.5 秒ごとの呼び出し
    }

    // ============================================================
    // きっかけ
    // ============================================================
    private void OnNearMiss(Vector3 closest, Vector3 direction, GameObject shooter)
    {
        if (shooter != null)
        {
            Team from = shooter.GetComponentInParent<Team>();
            if (from != null && !team.IsEnemyOf(from)) return;   // 味方の弾は、怖がらない
        }
        Vector3 head = suppression != null ? suppression.HeadPosition : transform.position + Vector3.up * 1.6f;
        float radius = suppression != null ? Mathf.Max(suppression.radius, 0.1f) : 2.5f;
        float closeness = Mathf.Clamp01(1f - Vector3.Distance(closest, head) / radius);
        Add(Mathf.Lerp(nearMissGain.x, nearMissGain.y, closeness));
    }

    private void OnDamaged(float amount, BodyPart? part, float pain)
    {
        // amount = 傷の重さ × 45(5.56mm の胴体 = 45)
        Add(hitGain + hitGainPerSeverity * (amount / 45f));
    }

    private void OnAnyDied(Team dead)
    {
        if (dead == null || dead == team || dead.id != team.id) return;   // 倒れたのが、味方のとき
        float d = Vector3.Distance(dead.transform.position, transform.position);
        if (d > allyDownRange) return;
        float amount = allyDownGain * (1f - d / allyDownRange);
        // 見えなければ(壁ごし・後ろ)、半分
        Vector3 eye = team.EyePosition;
        Vector3 to = dead.AimPoint - eye;
        bool seen = Vector3.Angle(transform.forward, Vector3.ProjectOnPlane(to, Vector3.up)) < 100f
                    && !Physics.Linecast(eye, dead.AimPoint, ~0, QueryTriggerInteraction.Ignore);
        Add(seen ? amount : amount * 0.5f);
    }

    private void OnSound(HeardSound s)
    {
        if (s.kind != SoundKind.Gunshot || s.source == gameObject) return;
        Team from = s.source != null ? s.source.GetComponentInParent<Team>() : null;
        if (from == null || !team.IsEnemyOf(from)) return;
        float d = Vector3.Distance(s.position, transform.position);
        if (d > gunshotRange) return;
        Add(gunshotGain * (1f - d / gunshotRange));
    }
}
