using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 弾。飛ぶ計算と当たり判定は BallisticsSystem がまとめて行う(Burst ジョブ + RaycastCommand)。
/// この部品は、当たったときの処理(ダメージ・跳弾・着弾エフェクト・弾痕)と、かすめた・衝撃波の知らせを受け持つ。
/// 見た目は持たない(見えるのは曳光弾の光 BulletTracer)。弾・着弾エフェクト・弾痕は使い回す(Pool)。
/// 撃つ側は、今まで通り Rigidbody.linearVelocity に初速を入れて出せばよい(最初の物理ステップで BallisticsSystem に移る)。
/// </summary>
public class Projectile : MonoBehaviour
{
    [Header("=== パラメータ ===")]
    [Tooltip("傷の重さ(5.56mm の胴体 = 1)。撃ったときに、武器データの弾薬のレベルから決まる(AmmoLevel)")]
    public float severity = 1f;
    public float gravityMultiplier = 1f;
    [Tooltip("空気抵抗の強さ(1/m)。撃ったときに、武器データの「300m 先での弾の速さ」から決まる。0 なら遅くならない")]
    public float dragPerMeter = 0f;

    [Header("=== 着弾エフェクト ===")]
    public GameObject hitEffectPrefab;
    public GameObject smokeEffectPrefab;
    public GameObject bulletHolePrefab;
    public float bulletHoleLifetime = 30f;
    [Tooltip("残る弾痕の数の上限。超えたら、いちばん古い弾痕を使い回す")]
    [Min(1)] public int bulletHoleMaxCount = 300;

    /// <summary>撃った人(自分の弾は、自分のサプレッションに効かない)</summary>
    [HideInInspector] public GameObject owner;
    /// <summary>この弾の衝撃波の音(null なら、銃声の係が作った音)</summary>
    [HideInInspector] public AudioClip crackSound;
    /// <summary>撃った武器の設定(跳弾の決まりを読む)。null なら跳ねない</summary>
    [HideInInspector] public WeaponDef weapon;

    /// <summary>今の速度(BallisticsSystem が書く)</summary>
    public Vector3 Velocity { get; internal set; }
    /// <summary>BallisticsSystem での番号(-1 = まだ登録していない)</summary>
    internal int slot = -1;

    private Rigidbody rb;
    private Collider[] ownColliders;
    private List<Suppression> notified;   // すでにかすめたと知らせた相手(同じ相手に、2回知らせない)
    private bool crackDone;   // 衝撃波を鳴らした・耳の横を通り過ぎた(もう調べない)
    private int ricochets;    // 跳ねた回数

    public enum HitResult { Stop, Continue, PassThrough }

    // 弾は使い回す(Pool)ので、出すたびに、前に飛んだときの状態を消す
    void OnEnable()
    {
        rb = GetComponent<Rigidbody>();
        ownColliders ??= GetComponentsInChildren<Collider>(true);
        Velocity = Vector3.zero;
        crackDone = false;
        ricochets = 0;
        slot = -1;
        notified?.Clear();
        if (rb != null)
        {
            rb.isKinematic = false;
            rb.detectCollisions = false;   // 当たり判定は BallisticsSystem の Raycast だけで行う
            rb.useGravity = false;
        }
        foreach (Collider c in ownColliders) c.enabled = false;   // 自分の弾・ほかの弾に Raycast が当たらないように
    }

    void OnDisable()
    {
        BallisticsSystem.Unregister(this);
        foreach (Collider c in ownColliders) if (c) c.enabled = true;
    }

    void FixedUpdate()
    {
        if (slot >= 0) return;
        // 撃った側が入れた初速を受け取って、BallisticsSystem に移す
        Vector3 v = rb != null ? rb.linearVelocity : transform.forward * 800f;
        if (rb != null) { rb.linearVelocity = Vector3.zero; rb.isKinematic = true; }
        Velocity = v;
        BallisticsSystem.Register(this, transform.position, v);
    }

    /// <summary>1 ステップで飛んだ線分(from → to)。かすめた知らせ・衝撃波(BallisticsSystem から呼ぶ)</summary>
    internal void OnStep(Vector3 from, Vector3 to, Vector3 velocity)
    {
        Velocity = velocity;
        float speed = velocity.magnitude;
        if (Suppression.All.Count > 0 && speed >= 1f)
        {
            Vector3 segment = to - from;
            float lengthSqr = segment.sqrMagnitude;
            foreach (Suppression s in Suppression.All)
            {
                if (s == null || !s.isActiveAndEnabled) continue;
                if (owner != null && (s.gameObject == owner || s.transform.IsChildOf(owner.transform))) continue;
                if (speed < s.minBulletSpeed) continue;
                if (notified != null && notified.Contains(s)) continue;

                Vector3 head = s.HeadPosition;
                float t = lengthSqr > 1e-6f ? Mathf.Clamp01(Vector3.Dot(head - from, segment) / lengthSqr) : 0f;
                Vector3 closest = from + segment * t;
                float distance = Vector3.Distance(closest, head);
                if (distance < s.radius)
                {
                    if (notified == null) notified = new List<Suppression>();
                    notified.Add(s);
                    s.NotifyNearMiss(closest, distance, owner, velocity / speed);
                }
            }
        }
        // 音より速い弾が、聞いている人の耳の近くを通ったら、衝撃波の「パチッ」(銃声の係が鳴らす)
        if (!crackDone) crackDone = GunshotAcoustics.BulletPass(from, to, velocity, owner, crackSound);
    }

    /// <summary>撃った人自身のコライダーか</summary>
    internal bool IsOwnerCollider(Collider c) =>
        owner != null && (c.gameObject == owner || c.transform.IsChildOf(owner.transform));

    /// <summary>
    /// 当たった(BallisticsSystem から呼ぶ)。velocity = 当たる直前の速度。
    /// Continue のときは、newPosition / newVelocity から飛び続ける(跳弾)
    /// </summary>
    internal HitResult OnHit(Collider collider, Vector3 point, Vector3 normal, Vector3 velocity,
                             out Vector3 newPosition, out Vector3 newVelocity)
    {
        newPosition = point; newVelocity = velocity;

        // 飛んでいる薬莢・ほかの弾・撃った人は、無視して飛び続ける
        if (IsOwnerCollider(collider) || collider.GetComponentInParent<ShellCasing>() != null || collider.GetComponentInParent<Projectile>() != null)
            return HitResult.PassThrough;

        bool body = collider.GetComponentInParent<Health>() != null || collider.GetComponentInParent<IDamageable>() != null;

        // 跳弾: 浅い角度で面に当たったら、跳ねて飛び続ける(人の体には跳ねない)。当たった所には、跡と煙・音を残す
        if (!body && TryRicochet(point, normal, velocity, out newPosition, out newVelocity))
        {
            Spawn(smokeEffectPrefab, point, normal);
            SoundSystem.PlayImpact(point, collider, false, owner);
            SoundSystem.PlayRicochet(point, owner);
            Rigidbody struck = collider.attachedRigidbody;
            if (bulletHolePrefab != null && (struck == null || struck.isKinematic))
                Pool.Spawn(bulletHolePrefab, point + normal * 0.001f, Quaternion.LookRotation(normal), bulletHoleLifetime, bulletHoleMaxCount);
            return HitResult.Continue;
        }

        // 部位つきの被弾: 当たったコライダーの HitZone(部位の倍率)と、傷の重さを、Health へ渡す。距離による減衰はしない
        Health health = collider.GetComponentInParent<Health>();
        if (health != null)
        {
            HitZone zone = collider.GetComponentInParent<HitZone>();
            Vector3 direction = velocity.sqrMagnitude > 0.01f ? velocity.normalized : transform.forward;
            health.TakeHit(severity, zone, point, direction);
        }
        else
        {
            var damageable = collider.GetComponentInParent<IDamageable>();
            if (damageable != null) damageable.TakeDamage(severity);
        }

        Spawn(hitEffectPrefab, point, normal);
        Spawn(smokeEffectPrefab, point, normal);
        // 着弾音(当たった面の材質で選ぶ。人の体に当たったら、体の音)
        SoundSystem.PlayImpact(point, collider, health != null, owner);

        // 弾痕は、動かない物にだけ付ける(人や、物理で動く物に付けると、空中に残る)
        Rigidbody hitBody = collider.attachedRigidbody;
        bool movingTarget = hitBody != null && !hitBody.isKinematic;
        if (bulletHolePrefab != null && health == null && !movingTarget)
        {
            GameObject hole = Pool.Spawn(bulletHolePrefab, point + normal * 0.001f,
                Quaternion.LookRotation(normal), bulletHoleLifetime, bulletHoleMaxCount);
            hole.transform.Rotate(Vector3.up, Random.Range(0f, 360f), Space.Self);
        }
        return HitResult.Stop;
    }

    /// <summary>
    /// 跳弾するか決めて、跳ねるなら向きと速さを変える。跳ねる角度(面と弾の向きの間)の上限は、面に関係なく一定(武器データの「跳弾」)。
    /// 浅いほど跳ねやすい(跳ねる角度の上限に近いほど、跳ねにくい)。跳ねたあとは、当たった角度より浅く(弾がつぶれて、面に沿って滑るため)、
    /// 少しばらついた向きへ、遅くなって飛ぶ。ダメージは、残った運動のエネルギーの分だけ
    /// </summary>
    private bool TryRicochet(Vector3 point, Vector3 n, Vector3 velocity, out Vector3 from, out Vector3 newVelocity)
    {
        from = point; newVelocity = velocity;
        WeaponDef w = weapon;
        if (w == null || !w.ricochet || ricochets >= w.ricochetMaxCount) return false;
        float speed = velocity.magnitude;
        if (speed < w.ricochetMinSpeed) return false;
        Vector3 dir = velocity / speed;
        float into = -Vector3.Dot(dir, n);
        if (into <= 0f) return false;
        float angle = Mathf.Asin(Mathf.Clamp01(into)) * Mathf.Rad2Deg;   // 面と弾の向きの間の角度(0 = すれすれ)
        float limit = w.ricochetAngle;
        if (limit <= 0f || angle >= limit) return false;
        float chance = 1f - (angle / limit) * (angle / limit);
        chance *= Mathf.Lerp(1f, w.ricochetChanceAtHighSpeed, Mathf.InverseLerp(300f, 900f, speed));   // 速い弾ほど、食い込む・砕ける
        if (Random.value > chance) return false;

        // 跳ねる向き: 面に沿った向きから、当たった角度の 3〜7 割の角度だけ起こし、横と上下に少しばらつかせる
        Vector3 along = Vector3.ProjectOnPlane(dir, n).normalized;
        float exit = angle * Random.Range(0.3f, 0.7f) + Random.Range(0f, w.ricochetScatter * 0.5f);
        float e = exit * Mathf.Deg2Rad;
        Vector3 outDir = along * Mathf.Cos(e) + n * Mathf.Sin(e);   // 面から exit 度だけ起こした向き
        outDir = Quaternion.AngleAxis(Random.Range(-w.ricochetScatter, w.ricochetScatter), n) * outDir;
        if (Vector3.Dot(outDir, n) < 0.02f) outDir = (outDir + n * 0.05f).normalized;   // 面の中へ向かないように

        float keep = Mathf.Clamp(w.ricochetSpeedKeep * Random.Range(0.85f, 1.15f), 0.05f, 1f);
        from = point + n * 0.02f;   // 面から少し離す(同じ面に、すぐまた当たらないように)
        newVelocity = outDir * speed * keep;
        transform.position = from;
        Velocity = newVelocity;
        severity *= keep * keep;   // 跳ねると、速さの 2 乗(運動のエネルギー)だけ弱くなる
        dragPerMeter *= w.ricochetDragMultiplier;   // つぶれて回転しながら飛ぶので、すぐ遅くなる
        ricochets++;
        crackDone = false;   // 跳ねた弾が、まだ音より速ければ、耳の近くで衝撃波が鳴る
        GetComponent<BulletTracer>()?.Restart(from);
        return true;
    }

    /// <summary>着弾エフェクトを、当たった面の向きに出す(パーティクルは、出し終わったらしまう)</summary>
    private static void Spawn(GameObject prefab, Vector3 point, Vector3 normal)
    {
        if (prefab == null) return;
        Pool.Spawn(prefab, point, Quaternion.LookRotation(normal));
    }
}
