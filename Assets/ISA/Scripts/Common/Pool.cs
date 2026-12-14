using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 作った物を使い回す(オブジェクトプール)。弾・マズルフラッシュ・着弾のエフェクト・弾痕・薬莢に使う。
/// 撃つたびに作って(Instantiate)消す(Destroy)と、作る手間と、たまったゴミの片付け(GC)で、ゲームが一瞬止まることがある。
/// ここでは、使い終わった物を消さずにしまっておき、次に同じ物が要るときに、しまってある物を出して使う。
///  - しまってある物が無ければ、新しく作る(数に上限は無い。一度作った物は、捨てずにしまう)
///  - maxActive を決めると、出ている数がそれを超えたとき、いちばん古い物をしまって使い回す(弾痕・薬莢)
///  - lifetime 秒たったら、自動でしまう。0 なら、パーティクルは出し終わる時間、それ以外は Default Lifetime
///  - パーティクル(ParticleSystem)は、出すときに最初から再生し直す。ずっと出し続ける(Looping)ものは、Duration で出すのを止める
/// 使い方: Pool.Spawn(プレハブ, 位置, 向き, 何秒で しまうか, 出ている数の上限) / Pool.Despawn(出した物)
/// </summary>
public static class Pool
{
    /// <summary>lifetime を 0 にしたときの、パーティクル以外の物の時間(秒)</summary>
    public const float DefaultLifetime = 10f;

    internal sealed class Entry
    {
        public readonly Stack<GameObject> free = new Stack<GameObject>();
        public readonly LinkedList<PooledObject> active = new LinkedList<PooledObject>();   // 出した順(先頭がいちばん古い)
    }

    private static readonly Dictionary<GameObject, Entry> pools = new Dictionary<GameObject, Entry>();
    private static PoolRunner runner;

    // 再生を始めるたびに、前の再生の残りを捨てる(エディタの「ドメインの再読み込みなし」でも、正しく動くように)
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        pools.Clear();
        runner = null;
    }

    /// <summary>
    /// prefab の物を、position・rotation に出す。lifetime 秒たったら、自動でしまう(0 なら、パーティクルは出し終わる時間、それ以外は Default Lifetime)。
    /// maxActive > 0 なら、出ている数がそれ以上のとき、いちばん古い物をしまってから出す。
    /// prefab は、見えない(非アクティブの)ひな形でもよい(作った薬莢など)
    /// </summary>
    public static GameObject Spawn(GameObject prefab, Vector3 position, Quaternion rotation, float lifetime = 0f, int maxActive = 0)
    {
        if (prefab == null) return null;
        PoolRunner r = Runner();
        if (!pools.TryGetValue(prefab, out Entry e)) pools[prefab] = e = new Entry();

        if (maxActive > 0)
            while (e.active.Count >= maxActive && e.active.First != null) Despawn(e.active.First.Value);

        GameObject go = null;
        while (go == null && e.free.Count > 0) go = e.free.Pop();   // シーンを移ったなどで消えた物は、飛ばす
        PooledObject po;
        if (go == null)
        {
            go = Object.Instantiate(prefab, position, rotation, r.transform);
            go.SetActive(false);   // 位置などを整えてから出す
            po = go.AddComponent<PooledObject>();
            po.entry = e;
            // パーティクルが自分で消える設定だと、しまう前に消えてしまうので、消さない設定にする
            foreach (ParticleSystem ps in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = ps.main;
                if (main.stopAction == ParticleSystemStopAction.Destroy || main.stopAction == ParticleSystemStopAction.Disable)
                    main.stopAction = ParticleSystemStopAction.None;
            }
        }
        else
        {
            po = go.GetComponent<PooledObject>();
            go.transform.SetPositionAndRotation(position, rotation);
        }

        // 物理で動く物は、止めてから出す(前に使ったときの速さが残らないように)
        Rigidbody rb = go.GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.position = position;
            rb.rotation = rotation;
            if (!rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
        }

        go.SetActive(true);

        float now = Time.time;
        float auto = DefaultLifetime;
        po.stopEmitAt = float.MaxValue;
        ParticleSystem[] systems = go.GetComponentsInChildren<ParticleSystem>();
        if (systems.Length > 0)
        {
            float duration = 0f, longest = 0f;
            bool looping = false;
            foreach (ParticleSystem ps in systems)
            {
                ParticleSystem.MainModule main = ps.main;
                duration = Mathf.Max(duration, main.duration);
                longest = Mathf.Max(longest, main.duration + main.startLifetime.constantMax);
                looping |= main.loop;
                ps.Clear(false);
                ps.Play(false);
            }
            auto = longest + 0.1f;
            if (looping) po.stopEmitAt = now + duration;   // ずっと出し続ける設定は、Duration で出すのを止める
        }
        foreach (TrailRenderer t in go.GetComponentsInChildren<TrailRenderer>()) t.Clear();

        po.despawnAt = now + (lifetime > 0f ? lifetime : auto);
        po.node = e.active.AddLast(po);
        po.active = true;
        return go;
    }

    /// <summary>出した物を、しまう(プールの物でなければ、消す)</summary>
    public static void Despawn(GameObject go)
    {
        if (go == null) return;
        PooledObject po = go.GetComponent<PooledObject>();
        if (po == null) Object.Destroy(go);
        else Despawn(po);
    }

    private static void Despawn(PooledObject po)
    {
        if (po == null || !po.active) return;
        po.active = false;
        if (po.node != null && po.node.List != null) po.entry.active.Remove(po.node);
        po.node = null;
        GameObject go = po.gameObject;
        go.SetActive(false);
        if (runner != null && go.transform.parent != runner.transform) go.transform.SetParent(runner.transform, false);
        po.entry.free.Push(go);
    }

    /// <summary>時間になった物を、しまう(PoolRunner が毎フレーム呼ぶ)</summary>
    internal static void Tick()
    {
        float now = Time.time;
        foreach (Entry e in pools.Values)
        {
            LinkedListNode<PooledObject> n = e.active.First;
            while (n != null)
            {
                LinkedListNode<PooledObject> next = n.Next;
                PooledObject po = n.Value;
                if (po == null)
                {
                    e.active.Remove(n);   // シーンを移ったなどで消えた
                }
                else if (now >= po.despawnAt)
                {
                    Despawn(po);
                }
                else if (now >= po.stopEmitAt)
                {
                    po.stopEmitAt = float.MaxValue;
                    foreach (ParticleSystem ps in po.GetComponentsInChildren<ParticleSystem>())
                        ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                }
                n = next;
            }
        }
    }

    private static PoolRunner Runner()
    {
        if (runner != null) return runner;
        runner = new GameObject("Pool").AddComponent<PoolRunner>();
        return runner;
    }
}

/// <summary>プールから出した物の印(Pool が付ける)</summary>
public class PooledObject : MonoBehaviour
{
    internal Pool.Entry entry;
    internal float despawnAt, stopEmitAt;
    internal bool active;
    internal LinkedListNode<PooledObject> node;
}
