using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ボットの目と耳。人間の知覚に近づけてある。
///
/// 【目】敵ごとに「気づき(0〜1)」を持つ。見えていると上がり、見えないと下がる。1 に届くと「敵だ」と分かる(Target)。
///   その途中(0.35〜1)は「何かいる」(Suspect)。上がる速さ(感度)は、次の掛け算で決まる:
///   ・露出: 頭・胸・腰・脚の 4 点のうち、遮られずに見える割合(顔だけ出している敵は、見つかりにくい)
///   ・視野: 視線の中心(中心視野)は敏感、端(周辺視野)は鈍い。視野の外は見えない(ごく近いと、気配で気づく)
///   ・大きさ: 遠いほど小さく見える。低い姿勢(しゃがみ・伏せ)は、さらに小さい
///   ・動き: 動いている敵は、気づきやすい(特に周辺視野で)。止まっていると、気づきにくい
///   ・閃光: 撃った直後の敵は、銃口の光で、とても見つかりやすい
///   ・草・迷彩: 間に草があると、見えにくい(FoliageSystem の草を数える)。Team の Concealment(迷彩)も
///   ・注意: すでに敵と戦っていると、ほかの敵に気づきにくい(視野が狭くなる)。怖いほど、ひどい
///   ・警戒: 音や被弾のあとは、しばらく敏感になる(Alertness)
///   反応時間 = 「感度 1 のとき、気づきが 0 → 1 になるまでの秒数」。
///
/// 【耳】SoundEvents の音を聞く。方向の聞き分けは、ある程度できるが、距離は曖昧(遠いほど、ずれる)。
///   同じ音が続くと、位置が、だんだん正確になる。敵の銃声・足音・着弾・かすめた弾に、警戒する。
///
/// 【記憶】見失った敵の、最後にいた場所と、動いていた向きを覚える。時間がたつほど、先へ進んだと予想する(PredictedPosition)。
/// 判断(どう動くか)は、BotBrain が、ここの結果を読んで決める。
/// </summary>
[RequireComponent(typeof(Team))]
public class BotPerception : MonoBehaviour
{
    [Header("=== 目: 視野 ===")]
    [Tooltip("見える距離(m)")]
    public float viewDistance = 200f;
    [Tooltip("視野の角度(度。正面から左右へ、この半分ずつ。この外は、見えない)")]
    [Range(10f, 360f)] public float fieldOfView = 120f;
    [Tooltip("中心視野の角度(度。視線の正面から、この半分ずつ。この中は、いちばん敏感)")]
    [Range(5f, 90f)] public float foveaAngle = 30f;
    [Tooltip("視野の端(周辺視野)での、感度(中心を 1 として)")]
    [Range(0f, 1f)] public float peripheralSensitivity = 0.25f;
    [Tooltip("視野の外でも、この距離(m)以内なら、気配で気づく(感度は、0.5)")]
    public float closeNoticeRadius = 5f;

    [Header("=== 目: 気づき ===")]
    [Tooltip("反応時間(秒): 感度が 1 のとき(40m 先の、立って止まっている敵を、視線の中心で見たとき)、気づくまでの時間")]
    public float reactionTime = 0.5f;
    [Tooltip("感度が 1 になる距離(m)。これより近いと敏感、遠いと鈍い(距離の平方根に反比例)")]
    public float refDistance = 40f;
    [Tooltip("動いている敵の、感度の増え方(速さ 1m/s あたり。5m/s まで。周辺視野では、さらに効く)")]
    public float motionBonus = 0.25f;
    [Tooltip("撃った直後(1 秒かけて消える)の敵の、感度の増え方")]
    public float muzzleFlashBonus = 1.5f;
    [Tooltip("すでに敵と戦っているとき、ほかの敵への感度の下がり方(0 = 変わらない、1 = ほとんど気づかない)。怖いほど、強い")]
    [Range(0f, 1f)] public float tunnelVision = 0.5f;
    [Tooltip("警戒しているとき(音・被弾のあと)の、感度の増え方。警戒していないときは、同じだけ下がる")]
    [Range(0f, 1f)] public float alertBonus = 0.4f;
    [Tooltip("見えなくなったとき、気づきが下がる速さ(1/秒)")]
    public float awarenessDecay = 0.3f;
    [Tooltip("気づきがこの値を超えたら、「何かいる」と疑って、立ち止まって、そちらを見る")]
    [Range(0.1f, 0.9f)] public float suspicionThreshold = 0.35f;
    [Tooltip("見えなくなってから、見失ったことにするまでの時間(秒)")]
    public float loseSightTime = 0.4f;
    [Tooltip("目の判定の間隔(秒)。敵が多いときの、負荷を減らす")]
    public float checkInterval = 0.1f;

    [Header("=== 目: 草・迷彩 ===")]
    [Tooltip("間にある草で、見えにくくなる(FoliageSystem があるとき)")]
    public bool grassConcealment = true;
    [Tooltip("草 1 本あたりの隠れ方(線の近くの草の本数に対して。大きいほど、少しの草で隠れる)")]
    public float grassHideStrength = 0.06f;

    [Header("=== 耳 ===")]
    [Tooltip("聞こえた音の、距離のずれ(音との距離に対する割合)と、方向のずれ(度 = 基本 + この値 × 60)。小さいほど、聞き分けが正確")]
    public float hearingError = 0.1f;
    [Tooltip("方向のずれの基本(度)")]
    public float hearingAngleBase = 3f;
    [Tooltip("足音に気づく確率(1 回ごと。足音は、毎回気づくわけではない)")]
    [Range(0f, 1f)] public float footstepNoticeChance = 0.5f;

    [Header("=== 記憶 ===")]
    [Tooltip("見失った敵の場所を覚えている時間(秒)")]
    public float memoryTime = 20f;
    [Tooltip("見失った敵が、動いていた向きへ進んだと予想する距離の上限(m)")]
    public float predictMax = 15f;

    // ---- 結果 ----
    /// <summary>今、見えていて、気づいている(確信している)敵(いなければ null)</summary>
    public Team Target { get; private set; }
    /// <summary>その敵のうち、見えている体の点(胸が見えなければ、腰・頭・脚)。狙う点</summary>
    public Vector3 TargetAimPoint => Target != null ? Target.AimPoint + targetAimOffset : transform.position;
    /// <summary>敵を最後に見た場所(HasLastKnown が true のとき有効)</summary>
    public Vector3 LastKnownPosition { get; private set; }
    public bool HasLastKnown { get; private set; }
    /// <summary>敵が最後に見えてからの時間(秒)</summary>
    public float TimeSinceSeen => Time.time - lastSeenTime;
    /// <summary>今の敵の動いている速さ(m/s)。弾を、先へ撃つために使う</summary>
    public Vector3 TargetVelocity { get; private set; }
    /// <summary>見失った敵が、いまいそうな場所(最後に見た場所から、動いていた向きへ、時間に応じて進んだ予想)</summary>
    public Vector3 PredictedPosition
    {
        get
        {
            if (!HasLastKnown) return transform.position;
            Vector3 v = lastKnownVelocity; v.y = 0f;
            if (v.sqrMagnitude < 0.04f) return LastKnownPosition;
            float travel = Mathf.Min(v.magnitude * Mathf.Min(TimeSinceSeen, 6f) * 0.6f, predictMax);
            return LastKnownPosition + v.normalized * travel;
        }
    }

    /// <summary>「何かいる」(気づきが、疑いの段階)。敵は、まだ確信していない</summary>
    public bool HasSuspect { get; private set; }
    /// <summary>疑っている場所(確信が低いほど、ずれている)</summary>
    public Vector3 SuspectPosition => suspect != null ? suspect.AimPoint + suspectError * Mathf.Clamp01((1f - suspicion) / Mathf.Max(1f - suspicionThreshold, 0.01f)) : transform.position;
    /// <summary>疑いの強さ(0.35〜1)</summary>
    public float Suspicion => suspicion;

    /// <summary>警戒の度合い(0〜1)。音・被弾・敵の発見のあとに 1 になり、15 秒で 0 に戻る。高いと、目が敏感になる</summary>
    public float Alertness { get; private set; }

    /// <summary>聞いた音(警戒の対象)。未処理なら HasHeard が true</summary>
    public bool HasHeard { get; private set; }
    public Vector3 HeardPosition { get; private set; }
    public SoundKind HeardKind { get; private set; }
    public float HeardTime { get; private set; }

    /// <summary>その敵への、気づき(0〜1.5)。デバッグ用</summary>
    public float AwarenessOf(Team t) => t != null && tracks.TryGetValue(t, out Track tr) ? tr.awareness : 0f;

    private class Track
    {
        public float awareness;
        public bool visible;
        public Vector3 aimPoint;       // 見えている体の点
        public float grass;            // 草による隠れ(0〜1)
        public float grassTime;        // 次に、草を数える時刻
        public Vector3 suspectError;   // 疑っているときの、場所のずれ(気づきが上がるほど、小さくなる)
        public bool errorSet;
    }

    private readonly Dictionary<Team, Track> tracks = new Dictionary<Team, Track>();
    private readonly List<Team> removeList = new List<Team>();

    private Team self;
    private BotFear fear;
    private Suppression suppression;
    private float nextCheck;
    private float lastLookTime;
    private float lastSeenTime = -999f;
    private Vector3 targetAimOffset;
    private Vector3 lastKnownVelocity;
    private Team suspect;
    private float suspicion;
    private Vector3 suspectError;
    private Vector3 lastTargetPos;
    private float lastTargetPosTime;
    private float lastGunshotTime = -999f;
    private Vector3 lastGunshotPos;

    private readonly Vector3[] bodyPoints = new Vector3[4];
    private static readonly int[] PointPriority = { 1, 2, 0, 3 };       // 狙う点の優先: 胸 → 腰 → 頭 → 脚
    private static readonly float[] PointWeight = { 0.15f, 0.45f, 0.25f, 0.15f };   // 露出の重み(頭・胸・腰・脚)
    private readonly RaycastHit[] hits = new RaycastHit[24];

    void Awake()
    {
        self = GetComponent<Team>();
        fear = GetComponent<BotFear>();
        nextCheck = Random.value * checkInterval;   // ボットごとに、判定のタイミングをずらす
        lastLookTime = Time.time;
    }

    void OnEnable()
    {
        SoundEvents.Emitted += OnSound;
        ISA.Core.WorldSpace.OriginShifted += OnOriginShifted;
        suppression = GetComponent<Suppression>();
        if (suppression != null) suppression.NearMiss += OnNearMiss;   // 弾がかすめたら、撃ってきた方向を警戒する
    }

    void OnDisable()
    {
        SoundEvents.Emitted -= OnSound;
        ISA.Core.WorldSpace.OriginShifted -= OnOriginShifted;
        if (suppression != null) suppression.NearMiss -= OnNearMiss;
    }

    private void OnOriginShifted(Vector3 d)
    {
        lastTargetPos += d;
        lastGunshotPos += d;
        foreach (Track t in tracks.Values) t.aimPoint += d;
    }

    private void OnNearMiss(Vector3 closest, Vector3 direction, GameObject shooter) { NotifyBulletPass(closest, direction, shooter); }

    void Update()
    {
        if (Time.time >= nextCheck)
        {
            nextCheck = Time.time + checkInterval;
            Look();
        }
        Alertness = Mathf.MoveTowards(Alertness, 0f, Time.deltaTime / 15f);
        // 見失った場所の記憶は、時間が経つと忘れる
        if (HasLastKnown && Target == null && TimeSinceSeen > memoryTime) HasLastKnown = false;
        // 目の前の敵の速さ(位置の変化から求める。なめらかにする)
        if (Target != null) TrackVelocity();
    }

    // ============================================================
    // 目
    // ============================================================
    private void Look()
    {
        float now = Time.time;
        float dt = Mathf.Clamp(now - lastLookTime, 0.02f, 0.5f);
        lastLookTime = now;

        Vector3 eye = self.EyePosition;
        float reaction = Mathf.Max(reactionTime, 0.05f) * (fear != null ? fear.ReactionMultiplier : 1f);   // 怖いと、気づくのが遅れる
        float alertMul = 1f + alertBonus * (Alertness * 2f - 1f);                                        // 警戒していると敏感、していないと鈍い
        float focus = Target != null ? 1f - tunnelVision * (0.6f + 0.4f * (fear != null ? fear.Level : 0f)) : 1f;   // 戦っていると、ほかへの注意が薄い
        int foliageBudget = 1;   // 1 回の判定で、草を数えるのは、1 人まで(負荷)

        // 敵ごとに、感度を求めて、気づきを更新する
        for (int i = 0; i < Team.All.Count; i++)
        {
            Team t = Team.All[i];
            if (t == null || !self.IsEnemyOf(t) || !t.IsActive) continue;
            if (!tracks.TryGetValue(t, out Track tr)) { tr = new Track(); tracks[t] = tr; }

            float attention = t == Target ? 1f : focus;
            float sens = Sensitivity(eye, t, tr, alertMul * attention, ref foliageBudget, out Vector3 aimPoint);
            if (sens > 0f)
            {
                tr.visible = true;
                tr.aimPoint = aimPoint;
                tr.awareness = Mathf.Min(1.5f, tr.awareness + sens / reaction * dt);
            }
            else
            {
                tr.visible = false;
                tr.awareness = Mathf.Max(0f, tr.awareness - awarenessDecay * dt);
            }
        }

        // 倒れた・いなくなった敵の記録を捨てる。気づきが 0 になった記録も捨てる
        removeList.Clear();
        foreach (var kv in tracks)
            if (kv.Key == null || !kv.Key.IsActive || (kv.Value.awareness <= 0f && !kv.Value.visible)) removeList.Add(kv.Key);
        foreach (Team t in removeList) tracks.Remove(t);

        // 確信した敵(見えていて、気づきが 1 以上)のうち、いまの対象を優先し、なければ、いちばん近い敵
        Team newTarget = null;
        float nearest = float.MaxValue;
        Team bestSuspect = null;
        float bestSuspectAwareness = 0f;
        foreach (var kv in tracks)
        {
            Team t = kv.Key;
            Track tr = kv.Value;
            if (!tr.visible) continue;
            if (tr.awareness >= 1f)
            {
                if (t == Target) { newTarget = t; nearest = -1f; }
                else if (nearest >= 0f)
                {
                    float d = (t.transform.position - transform.position).sqrMagnitude;
                    if (d < nearest) { nearest = d; newTarget = t; }
                }
            }
            else if (tr.awareness >= suspicionThreshold && tr.awareness > bestSuspectAwareness)
            {
                bestSuspect = t;
                bestSuspectAwareness = tr.awareness;
            }
        }

        if (newTarget != null)
        {
            if (Target != newTarget) { lastTargetPos = newTarget.AimPoint; lastTargetPosTime = now; TargetVelocity = Vector3.zero; }
            Target = newTarget;
            lastSeenTime = now;
            LastKnownPosition = newTarget.transform.position;
            lastKnownVelocity = TargetVelocity;
            HasLastKnown = true;
            targetAimOffset = tracks[newTarget].aimPoint - newTarget.AimPoint;
            HasHeard = false;      // 見えたので、音への警戒は、もう要らない
            HasSuspect = false;
            Alertness = 1f;
        }
        else
        {
            if (Target != null && now - lastSeenTime > loseSightTime)
            {
                // 見失った(場所は覚えている)。すぐ見つけ直せるように、気づきは、少し残す
                if (tracks.TryGetValue(Target, out Track lost)) lost.awareness = Mathf.Min(lost.awareness, 0.7f);
                Target = null;
            }
            if (bestSuspect != null && Target == null)
            {
                Track tr = tracks[bestSuspect];
                if (!tr.errorSet)
                {
                    // 疑った敵の場所は、遠いほど、ずれて見える(確信するにつれて、正確になる)
                    float d = Vector3.Distance(bestSuspect.transform.position, transform.position);
                    Vector3 err = Random.insideUnitSphere * (d * 0.08f); err.y = 0f;
                    tr.suspectError = err;
                    tr.errorSet = true;
                }
                suspect = bestSuspect;
                suspicion = bestSuspectAwareness;
                suspectError = tr.suspectError;
                HasSuspect = true;
                Alertness = Mathf.Max(Alertness, 0.6f);
            }
            else HasSuspect = false;
        }
    }

    /// <summary>
    /// その敵への、感度(気づきが上がる速さの元)。見えなければ 0。
    /// 露出 × 視野 × 大きさ × 動き × 閃光 × (1 − 草・迷彩の隠れ) × 注意と警戒
    /// </summary>
    private float Sensitivity(Vector3 eye, Team t, Track tr, float attentionAndAlert, ref int foliageBudget, out Vector3 aimPoint)
    {
        aimPoint = t.AimPoint;
        Vector3 to = t.AimPoint - eye;
        float d = to.magnitude;
        if (d > viewDistance) return 0f;

        // 視野: 中心は 1、端へ向かって、周辺視野の感度まで下がる。視野の外は 0(ごく近ければ、気配で 0.5)
        float angle = Vector3.Angle(transform.forward, Vector3.ProjectOnPlane(to, Vector3.up));
        float half = fieldOfView * 0.5f;
        float fovea = Mathf.Min(foveaAngle * 0.5f, half);
        float angular;
        if (angle <= fovea) angular = 1f;
        else if (angle <= half) angular = Mathf.Lerp(1f, peripheralSensitivity, Mathf.InverseLerp(fovea, half, angle));
        else angular = d <= closeNoticeRadius ? 0.5f : 0f;
        if (angular <= 0f) return 0f;

        // 露出: 体の 4 点のうち、遮られずに見える割合
        float exposure = Exposure(eye, t, out aimPoint);
        if (exposure <= 0f) return 0f;

        // 大きさ: 遠いほど小さい(平方根)。低い姿勢は、さらに小さい
        float size = Mathf.Clamp(Mathf.Sqrt(refDistance / Mathf.Max(d, 1f)), 0.1f, 2f) * t.Profile;

        // 動き: 動いている敵は、気づきやすい(周辺視野では、動きがいちばん目立つ)
        float motion = 1f + Mathf.Min(t.Speed, 5f) * motionBonus * (1f + (1f - angular));

        // 閃光: 撃った直後は、とても見つかりやすい(1 秒かけて消える)
        float flash = 1f + muzzleFlashBonus * Mathf.Clamp01(1f - (Time.time - t.LastFireTime));

        // 草・迷彩の隠れ
        float concealed = Concealment(eye, t, tr, d, ref foliageBudget);

        return exposure * angular * size * motion * flash * (1f - concealed) * Mathf.Max(attentionAndAlert, 0.05f);
    }

    /// <summary>体の 4 点(頭・胸・腰・脚)のうち、目から、遮られずに見える割合(0〜1)。狙う点も返す</summary>
    private float Exposure(Vector3 eye, Team t, out Vector3 aimPoint)
    {
        t.GetBodyPoints(bodyPoints);
        float visible = 0f;
        bool[] seen = seenBuffer;
        for (int i = 0; i < 4; i++)
        {
            seen[i] = Clear(eye, bodyPoints[i], t);
            if (seen[i]) visible += PointWeight[i];
        }
        aimPoint = t.AimPoint;
        foreach (int i in PointPriority)
            if (seen[i]) { aimPoint = bodyPoints[i]; break; }
        return visible;
    }

    private readonly bool[] seenBuffer = new bool[4];

    /// <summary>間にある草と、迷彩による、隠れ(0〜0.9)</summary>
    private float Concealment(Vector3 eye, Team t, Track tr, float distance, ref int foliageBudget)
    {
        float camo = t.concealment;
        if (grassConcealment && distance < 120f && Foliage.FoliageSystem.Instance != null)
        {
            if (Time.time >= tr.grassTime && foliageBudget > 0)
            {
                foliageBudget--;
                tr.grassTime = Time.time + 0.3f + Random.value * 0.2f;
                int blades = Foliage.FoliageSystem.Instance.CountVisibleDetailsNearSegment(eye, t.AimPoint, 0.35f, eye);
                tr.grass = 1f - Mathf.Exp(-blades * grassHideStrength);
            }
            // 低い姿勢ほど、草に隠れる(立っていると、草は、膝ぐらいまで)
            float hide = Mathf.Clamp(1.3f * (1f - t.Profile) + 0.3f, 0.3f, 1f);
            float grass = Mathf.Min(0.8f, tr.grass * hide);
            camo = 1f - (1f - camo) * (1f - grass);
        }
        return Mathf.Clamp(camo, 0f, 0.9f);
    }

    /// <summary>目から目標の点へ、遮るものが無いか(自分の体・弾・薬莢は無視する)</summary>
    private bool Clear(Vector3 from, Vector3 to, Team target)
    {
        Vector3 delta = to - from;
        float dist = delta.magnitude;
        if (dist < 0.01f) return true;
        int n = Physics.RaycastNonAlloc(from, delta / dist, hits, dist + 0.3f, ~0, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        Collider nearestCol = null;
        for (int i = 0; i < n; i++)
        {
            Collider c = hits[i].collider;
            if (c.transform.IsChildOf(transform)) continue;                // 自分の体
            if (c.GetComponentInParent<Projectile>() != null) continue;    // 飛んでいる弾
            if (c.GetComponentInParent<ShellCasing>() != null) continue;   // 薬莢
            if (hits[i].distance < nearest) { nearest = hits[i].distance; nearestCol = c; }
        }
        return nearestCol == null || Team.Of(nearestCol) == target;   // 最初に当たったのが、その敵の体なら、見えている
    }

    private void TrackVelocity()
    {
        float dt = Time.time - lastTargetPosTime;
        if (dt < 0.1f) return;
        Vector3 p = Target.AimPoint;
        Vector3 v = (p - lastTargetPos) / dt;
        v.y = 0f;
        TargetVelocity = Vector3.Lerp(TargetVelocity, v, 0.5f);
        lastTargetPos = p;
        lastTargetPosTime = Time.time;
    }

    // ============================================================
    // 耳
    // ============================================================
    private void OnSound(HeardSound s)
    {
        if (s.source == gameObject) return;                       // 自分の音
        Team from = s.source != null ? s.source.GetComponentInParent<Team>() : null;
        if (from != null && !self.IsEnemyOf(from)) return;        // 味方の音には、警戒しない(音を出したのが敵か、わからない着弾などは、聞く)
        Vector3 ear = self.EyePosition;
        if (!SoundEvents.CanHear(s, ear)) return;
        if (s.kind == SoundKind.Footstep && Random.value > footstepNoticeChance) return;

        // 重要度: 銃声 > 着地・足音 > 着弾・銃の操作。いまの警戒より弱い音は、無視する(新しいほうが優先)
        if (HasHeard && Priority(s.kind) < Priority(HeardKind) && Time.time - HeardTime < 4f) return;

        // 聞き分け: 方向は、ある程度正確。距離は、曖昧(ずれの大きさは、hearingError)
        Vector3 v = s.position - ear;
        float distance = v.magnitude;
        float angleError = hearingAngleBase + hearingError * 60f;
        float distanceError = Mathf.Clamp(hearingError * 2.5f, 0.05f, 0.6f);
        Vector3 dir = Quaternion.Euler(Random.Range(-angleError, angleError) * 0.4f, Random.Range(-angleError, angleError), 0f) * (distance > 0.01f ? v / distance : transform.forward);
        Vector3 estimate = ear + dir * (distance * (1f + Random.Range(-1f, 1f) * distanceError));

        // 同じ種類の音が続いたら、位置を、少しずつ正確にする(前の推定と、新しい推定の間をとる)
        bool refine = HasHeard && HeardKind == s.kind && Time.time - HeardTime < 4f && Vector3.Distance(HeardPosition, estimate) < 30f;
        HeardPosition = refine ? Vector3.Lerp(HeardPosition, estimate, 0.5f) : estimate;
        HeardKind = s.kind;
        HeardTime = Time.time;
        HasHeard = true;
        Alertness = Mathf.Max(Alertness, s.kind == SoundKind.Gunshot || s.kind == SoundKind.Landing ? 1f : 0.7f);

        if (s.kind == SoundKind.Gunshot) { lastGunshotTime = Time.time; lastGunshotPos = HeardPosition; }
    }

    private static int Priority(SoundKind k)
    {
        switch (k)
        {
            case SoundKind.Gunshot: return 3;
            case SoundKind.Landing: return 2;
            case SoundKind.Footstep: return 2;
            default: return 1;
        }
    }

    /// <summary>
    /// 弾が、すぐ近くをかすめた。人間は、弾の飛んできた向きは、だいたい分かるが、撃った人までの距離は、分からない。
    /// かすめた点から、弾の来た向きへ、およそ 40〜90m 後ろを、警戒する(向きにも、少し誤差)。撃ったのが味方なら、無視する
    /// </summary>
    public void NotifyBulletPass(Vector3 closestPoint, Vector3 bulletDirection, GameObject shooter)
    {
        if (shooter == gameObject) return;
        Team from = shooter != null ? shooter.GetComponentInParent<Team>() : null;
        if (from != null && !self.IsEnemyOf(from)) return;
        Alertness = 1f;
        if (Target != null || bulletDirection.sqrMagnitude < 0.01f) return;   // もう敵が見えているなら、要らない

        Vector3 back = -bulletDirection.normalized;
        back.y = 0f;
        back = Quaternion.Euler(0f, Random.Range(-12f, 12f), 0f) * back.normalized;
        HeardPosition = closestPoint + back * Random.Range(40f, 90f);
        HeardKind = SoundKind.Gunshot;
        HeardTime = Time.time;
        HasHeard = true;
    }

    /// <summary>最後に見た場所の記憶を消す(倒した敵の場所へ、行かないように)</summary>
    public void ForgetLastKnown() { HasLastKnown = false; }

    /// <summary>聞いた音への警戒を、済んだことにする</summary>
    public void ClearHeard() { HasHeard = false; }

    /// <summary>撃たれた。撃った敵は見えないので、さっき聞いた銃声の方へ、なければ、いちばん近い敵がいそうな方へ、警戒する</summary>
    public void NotifyHit()
    {
        Alertness = 1f;
        if (Target != null) return;
        if (Time.time - lastGunshotTime < 3f)
        {
            HeardPosition = lastGunshotPos;
        }
        else
        {
            Team nearest = null;
            float best = float.MaxValue;
            foreach (Team t in Team.All)
            {
                if (t == null || !self.IsEnemyOf(t) || !t.IsActive) continue;
                float d = (t.transform.position - transform.position).sqrMagnitude;
                if (d < best) { best = d; nearest = t; }
            }
            if (nearest == null) return;
            Vector3 err = Random.insideUnitSphere * 15f; err.y = 0f;
            HeardPosition = nearest.transform.position + err;   // 撃たれた方向の、おおよその場所
        }
        HeardKind = SoundKind.Gunshot;
        HeardTime = Time.time;
        HasHeard = true;
    }
}
