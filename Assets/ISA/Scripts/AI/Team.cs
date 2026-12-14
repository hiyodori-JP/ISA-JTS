using System.Collections.Generic;
using UnityEngine;

public enum TeamId { None, Blue, Red }

/// <summary>
/// 陣営。プレイヤーとボットの両方に付ける(プレイヤーは Health が自動で付ける)。
/// ボットは Team.All から、敵を探す。狙う点・目の位置・戦えるか、もここで答える。
/// </summary>
public class Team : MonoBehaviour
{
    public static readonly List<Team> All = new List<Team>();

    public TeamId id = TeamId.Red;
    [Tooltip("CharacterController が無いときの、狙う点(足元からの高さ m。胸のあたり)")]
    public float aimHeight = 1.2f;
    [Tooltip("CharacterController が無いときの、目の高さ(足元から m)")]
    public float eyeHeight = 1.6f;

    [Tooltip("見つかりにくさ(0〜1)。迷彩・ギリースーツなどで、敵に気づかれにくくなる。0 = 何もなし")]
    [Range(0f, 0.9f)] public float concealment = 0f;

    private CharacterController controller;
    private Health health;
    private FpsPlayer fpsPlayer;
    private BotBrain brain;
    private UnityEngine.AI.NavMeshAgent agent;

    public Health Health => health;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        health = GetComponent<Health>();
        fpsPlayer = GetComponent<FpsPlayer>();
        brain = GetComponent<BotBrain>();
        agent = GetComponent<UnityEngine.AI.NavMeshAgent>();
    }

    /// <summary>最後に撃った時刻(撃つと、銃口の閃光で、見つかりやすくなる)</summary>
    public float LastFireTime { get; private set; } = -999f;
    public void MarkFired() { LastFireTime = Time.time; }

    /// <summary>見た目の大きさ(立ち 1、しゃがみ 約 0.7、伏せ 約 0.4)。低い姿勢ほど、見つかりにくい</summary>
    public float Profile
    {
        get
        {
            if (fpsPlayer != null)
            {
                switch (fpsPlayer.State)
                {
                    case FpsPlayer.PlayerState.Crouch: return 0.7f;
                    case FpsPlayer.PlayerState.Prone: return 0.4f;
                    default: return 1f;
                }
            }
            if (brain != null) return brain.Stance == 2 ? 0.4f : brain.Stance == 1 ? 0.7f : 1f;
            return 1f;
        }
    }

    /// <summary>平面上の移動の速さ(m/s)。動いている敵は、見つかりやすい</summary>
    public float Speed
    {
        get
        {
            Vector3 v = controller != null && controller.enabled ? controller.velocity : agent != null && agent.enabled ? agent.velocity : Vector3.zero;
            v.y = 0f;
            return v.magnitude;
        }
    }

    /// <summary>体の 4 つの点(0 = 頭、1 = 胸、2 = 腰、3 = 脚)。目から、どれだけ見えるか(露出)を調べるのに使う</summary>
    public void GetBodyPoints(Vector3[] pts)
    {
        Vector3 head = EyePosition;
        Vector3 chest = AimPoint;
        float low = controller != null && controller.enabled ? controller.bounds.min.y : transform.position.y;
        float height = Mathf.Max(head.y - low, 0.3f);
        pts[0] = head;
        pts[1] = chest;
        pts[2] = new Vector3(chest.x, low + height * 0.45f, chest.z);
        pts[3] = new Vector3(chest.x, low + Mathf.Max(height * 0.14f, 0.12f), chest.z);
    }

    /// <summary>誰かが死んだ(味方・敵を問わず)。死んだ人の位置を、近くの人が見て、怖がるのに使う</summary>
    public static event System.Action<Team> AnyDied;

    void OnEnable()
    {
        if (!All.Contains(this)) All.Add(this);
        if (health != null) health.Died += OnDied;
    }

    void OnDisable()
    {
        All.Remove(this);
        if (health != null) health.Died -= OnDied;
    }

    private void OnDied() { AnyDied?.Invoke(this); }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => All.Clear();

    /// <summary>撃たれる側として、狙う点(胸)</summary>
    public Vector3 AimPoint => controller != null && controller.enabled ? controller.bounds.center : transform.position + Vector3.up * aimHeight;

    /// <summary>目の位置</summary>
    public Vector3 EyePosition => controller != null && controller.enabled
        ? new Vector3(controller.bounds.center.x, controller.bounds.max.y - 0.12f, controller.bounds.center.z)
        : transform.position + Vector3.up * eyeHeight;

    /// <summary>生きていて、意識がある(戦える・狙う相手になる)</summary>
    public bool IsActive => isActiveAndEnabled && (health == null || (health.IsAlive && !health.IsUnconscious));

    public bool IsEnemyOf(Team other) => other != null && other != this && id != TeamId.None && other.id != TeamId.None && other.id != id;

    /// <summary>オブジェクト(コライダーなど)が属する陣営。無ければ null</summary>
    public static Team Of(Component c) => c != null ? c.GetComponentInParent<Team>() : null;
}
