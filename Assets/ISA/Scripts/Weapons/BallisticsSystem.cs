using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

/// <summary>
/// 全部の弾の弾道計算(1 つだけ。無ければ自動で作る)。
/// 物理ステップごとに:
///  1. Burst ジョブで、全弾の重力・空気抵抗(速さの 2 乗)・移動を並列に計算し、飛んだ線分を作る
///  2. RaycastCommand でまとめて当たり判定(並列)
///  3. 当たった弾だけ、メインスレッドで Projectile.OnHit(ダメージ・跳弾・エフェクト)
/// 弾は Rigidbody で動かさない(数千発の機関砲・対空砲でも重くならないように)。
/// 原点が動いたら(FloatingOrigin)、全弾の位置を一緒に動かす。
/// </summary>
[DefaultExecutionOrder(-50)]
public class BallisticsSystem : MonoBehaviour
{
    [Tooltip("弾が消えるまでの時間(秒)。地面にも何にも当たらなかった弾")]
    public float maxLifetime = 12f;
    [Tooltip("当たり判定のレイヤー")]
    public LayerMask hitMask = Physics.DefaultRaycastLayers;
    [Tooltip("1 本の線分で拾う当たりの数(薬莢など、すり抜ける物の奥も見るため)")]
    [Range(1, 8)] public int maxHitsPerStep = 4;

    static BallisticsSystem instance;
    public static BallisticsSystem Instance
    {
        get
        {
            if (instance == null && Application.isPlaying)
            {
                instance = FindFirstObjectByType<BallisticsSystem>();
                if (instance == null) instance = new GameObject("BallisticsSystem").AddComponent<BallisticsSystem>();
            }
            return instance;
        }
    }

    public int ActiveCount => states.IsCreated ? states.Length : 0;

    [System.Serializable]
    public struct BulletState
    {
        public float3 position;
        public float3 velocity;
        public float drag;       // 1/m
        public float gravity;    // 重力の倍率
        public float age;
    }

    NativeList<BulletState> states;
    readonly List<Projectile> owners = new List<Projectile>();
    readonly List<int> toRemove = new List<int>();
    readonly List<RaycastHit> sortBuffer = new List<RaycastHit>(8);

    void Awake()
    {
        if (instance != null && instance != this) { Destroy(this); return; }
        instance = this;
        states = new NativeList<BulletState>(1024, Allocator.Persistent);
    }

    void OnEnable() => ISA.Core.WorldSpace.OriginShifted += OnOriginShifted;
    void OnDisable() => ISA.Core.WorldSpace.OriginShifted -= OnOriginShifted;

    void OnDestroy()
    {
        if (states.IsCreated) states.Dispose();
        if (instance == this) instance = null;
    }

    void OnOriginShifted(Vector3 d)
    {
        float3 fd = d;
        for (int i = 0; i < states.Length; i++)
        {
            BulletState s = states[i];
            s.position += fd;
            states[i] = s;
        }
    }

    // ---------- 登録 ----------
    public static void Register(Projectile p, Vector3 position, Vector3 velocity)
    {
        BallisticsSystem sys = Instance;
        if (sys == null || p.slot >= 0) return;
        p.slot = sys.states.Length;
        sys.states.Add(new BulletState
        {
            position = position, velocity = velocity,
            drag = p.dragPerMeter, gravity = p.gravityMultiplier, age = 0f
        });
        sys.owners.Add(p);
    }

    public static void Unregister(Projectile p)
    {
        if (instance == null || p.slot < 0) return;
        if (instance.iterating) { instance.owners[p.slot] = null; p.slot = -1; return; }   // 計算中は印だけ付ける
        instance.RemoveAt(p.slot);
    }

    bool iterating;

    void RemoveAt(int i)
    {
        int last = states.Length - 1;
        Projectile gone = owners[i];
        if (gone) gone.slot = -1;
        if (i != last)
        {
            states[i] = states[last];
            owners[i] = owners[last];
            if (owners[i]) owners[i].slot = i;
        }
        states.RemoveAt(last);
        owners.RemoveAt(last);
    }

    // ---------- 計算 ----------
    [BurstCompile]
    struct IntegrateJob : IJobParallelFor
    {
        public NativeArray<BulletState> states;
        [WriteOnly] public NativeArray<float3> from;
        [WriteOnly] public NativeArray<RaycastCommand> rays;
        public float3 gravity;
        public float dt;
        public QueryParameters query;

        public void Execute(int i)
        {
            BulletState s = states[i];
            float3 p0 = s.position;
            float3 v = s.velocity + gravity * (s.gravity * dt);
            if (s.drag > 0f) v /= 1f + s.drag * math.length(v) * dt;   // 空気抵抗(速さの 2 乗)を、1 ステップぶんちょうどの式で
            float3 p1 = p0 + v * dt;
            s.velocity = v;
            s.position = p1;
            s.age += dt;
            states[i] = s;
            from[i] = p0;
            float3 seg = p1 - p0;
            float len = math.length(seg);
            rays[i] = new RaycastCommand(p0, len > 1e-6f ? seg / len : new float3(0, 0, 1), query, len);
        }
    }

    void FixedUpdate()
    {
        int n = states.Length;
        if (n == 0) return;
        int maxHits = Mathf.Max(1, maxHitsPerStep);

        var from = new NativeArray<float3>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
        var rays = new NativeArray<RaycastCommand>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
        var hits = new NativeArray<RaycastHit>(n * maxHits, Allocator.TempJob);
        var query = new QueryParameters(hitMask, false, QueryTriggerInteraction.Ignore, false);

        JobHandle h = new IntegrateJob
        {
            states = states.AsArray(), from = from, rays = rays,
            gravity = Physics.gravity, dt = Time.fixedDeltaTime, query = query
        }.Schedule(n, 64);
        h = RaycastCommand.ScheduleBatch(rays, hits, 32, maxHits, h);
        h.Complete();

        toRemove.Clear();
        iterating = true;
        for (int i = 0; i < n; i++)
        {
            Projectile p = owners[i];
            BulletState s = states[i];
            if (p == null || !p.isActiveAndEnabled) { toRemove.Add(i); continue; }

            Vector3 p0 = from[i];
            Vector3 p1 = s.position;
            bool stopped = false;

            // 当たり(近い順)
            sortBuffer.Clear();
            for (int k = 0; k < maxHits; k++)
            {
                RaycastHit hit = hits[i * maxHits + k];
                if (hit.collider == null) break;
                sortBuffer.Add(hit);
            }
            if (sortBuffer.Count > 1) sortBuffer.Sort((a, b) => a.distance.CompareTo(b.distance));
            foreach (RaycastHit hit in sortBuffer)
            {
                Collider c = hit.collider;
                if (c == null) continue;
                p.OnStep(p0, hit.point, s.velocity);
                if (owners[i] == null) { stopped = true; break; }   // 別の処理で消された
                Projectile.HitResult r = p.OnHit(c, hit.point, hit.normal, s.velocity, out Vector3 np, out Vector3 nv);
                if (r == Projectile.HitResult.PassThrough) continue;
                if (r == Projectile.HitResult.Stop) { stopped = true; break; }
                // 跳ねた: この線分の残りは、次のステップから
                s.position = np; s.velocity = nv; s.drag = p.dragPerMeter;
                p1 = np;
                break;
            }
            if (stopped) { toRemove.Add(i); p.slot = -1; Pool.Despawn(p.gameObject); continue; }

            if (sortBuffer.Count == 0) p.OnStep(p0, p1, s.velocity);
            states[i] = s;
            p.transform.position = p1;
            if (s.age > maxLifetime) { toRemove.Add(i); p.slot = -1; Pool.Despawn(p.gameObject); }
        }
        iterating = false;

        // 後ろから消す(番号がずれないように)
        for (int k = toRemove.Count - 1; k >= 0; k--)
        {
            int i = toRemove[k];
            if (i < states.Length) RemoveAt(i);
        }

        from.Dispose(); rays.Dispose(); hits.Dispose();
    }
}
