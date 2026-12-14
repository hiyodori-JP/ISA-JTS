using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.Core
{
    /// <summary>
    /// 遠くの物の更新を間引く。プレイヤー(無ければカメラ)からの距離で 3 段階:
    ///  Full    : すべて毎フレーム
    ///  Reduced : Animator を数フレームに 1 回だけ進める。reducedDisable の部品を止める
    ///  Dormant : Animator・dormantDisable / reducedDisable の部品を止める(遠くの AI は抽象シミュレーションへ)
    /// 判定は全体で 1 フレームあたり evaluationsPerFrame 個ずつ(数千体でも重くならないように)。
    /// </summary>
    public class SimulationLod : MonoBehaviour
    {
        public enum Tier : byte { Full, Reduced, Dormant }

        public float fullRange = 1500f;
        public float dormantRange = 4000f;
        [Tooltip("Reduced のとき、Animator を何フレームに 1 回進めるか")]
        [Range(2, 16)] public int reducedAnimatorStep = 4;
        public Behaviour[] reducedDisable;
        public Behaviour[] dormantDisable;
        [Tooltip("Dormant のとき、物理を止める")]
        public bool freezeRigidbodiesWhenDormant = true;

        public Tier Current { get; private set; } = Tier.Full;
        public event System.Action<Tier> TierChanged;

        Animator[] animators;
        Rigidbody[] bodies;
        bool[] bodyWasKinematic;
        WorldEntity entity;
        float animatorTime;
        int phase;

        static readonly List<SimulationLod> all = new List<SimulationLod>();
        static int cursor;
        public static int EvaluationsPerFrame = 64;
        static Driver driver;

        void Awake()
        {
            animators = GetComponentsInChildren<Animator>(true);
            bodies = GetComponentsInChildren<Rigidbody>(true);
            bodyWasKinematic = new bool[bodies.Length];
            entity = GetComponent<WorldEntity>();
            phase = UnityEngine.Random.Range(0, 16);
        }

        void OnEnable()
        {
            all.Add(this);
            if (driver == null)
            {
                var go = new GameObject("[SimulationLod]") { hideFlags = HideFlags.HideAndDontSave };
                driver = go.AddComponent<Driver>();
            }
        }

        void OnDisable()
        {
            all.Remove(this);
            Apply(Tier.Full);
        }

        public void Evaluate()
        {
            double3 pos = entity != null ? entity.WorldPosition : WorldSpace.ToWorld(transform.position);
            double d = WorldEntity.DistanceToNearestPlayer(pos);
            if (entity != null && entity.isPlayer) d = 0;
            // ヒステリシス 10%
            float k = 1.1f;
            Tier t = Current;
            switch (Current)
            {
                case Tier.Full: t = d > fullRange * k ? (d > dormantRange ? Tier.Dormant : Tier.Reduced) : Tier.Full; break;
                case Tier.Reduced: t = d < fullRange ? Tier.Full : d > dormantRange * k ? Tier.Dormant : Tier.Reduced; break;
                case Tier.Dormant: t = d < fullRange ? Tier.Full : d < dormantRange ? Tier.Reduced : Tier.Dormant; break;
            }
            if (t != Current) Apply(t);
        }

        void Apply(Tier t)
        {
            Tier old = Current;
            Current = t;
            bool full = t == Tier.Full;
            foreach (Animator a in animators) if (a) a.enabled = full;
            animatorTime = 0f;
            SetEnabled(reducedDisable, t == Tier.Full);
            SetEnabled(dormantDisable, t != Tier.Dormant);
            if (freezeRigidbodiesWhenDormant && (t == Tier.Dormant) != (old == Tier.Dormant))
            {
                for (int i = 0; i < bodies.Length; i++)
                {
                    Rigidbody rb = bodies[i];
                    if (!rb) continue;
                    if (t == Tier.Dormant) { bodyWasKinematic[i] = rb.isKinematic; rb.isKinematic = true; }
                    else rb.isKinematic = bodyWasKinematic[i];
                }
            }
            if (old != t) TierChanged?.Invoke(t);
        }

        static void SetEnabled(Behaviour[] list, bool on)
        {
            if (list == null) return;
            foreach (Behaviour b in list) if (b && b.enabled != on) b.enabled = on;
        }

        void TickReduced(int frame, float dt)
        {
            animatorTime += dt;
            if ((frame + phase) % reducedAnimatorStep != 0) return;
            foreach (Animator a in animators) if (a && a.gameObject.activeInHierarchy) a.Update(animatorTime);
            animatorTime = 0f;
        }

        [DefaultExecutionOrder(-100)]
        sealed class Driver : MonoBehaviour
        {
            void Update()
            {
                int n = all.Count;
                if (n == 0) return;
                int count = Mathf.Min(EvaluationsPerFrame, n);
                for (int i = 0; i < count; i++)
                {
                    cursor = (cursor + 1) % n;
                    all[cursor].Evaluate();
                }
                int frame = Time.frameCount;
                float dt = Time.deltaTime;
                for (int i = 0; i < n; i++)
                    if (all[i].Current == Tier.Reduced) all[i].TickReduced(frame, dt);
            }
        }
    }
}
