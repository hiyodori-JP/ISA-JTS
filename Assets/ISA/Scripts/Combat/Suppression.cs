using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// サプレッション(制圧)。敵の弾が、すぐ近くをかすめると、プレイヤーがすくむ。当たらなくても、効く。
/// 弾(Projectile)が、飛んでいる間に、近くにある Suppression を調べて、NotifyNearMiss を呼ぶ。
///  - レベル(0〜1): かすめるたびに上がり、時間で下がる
///  - 効果: 視点が小さく弾かれる / 画面の周辺が暗くなる / 弾が風を切る音 / 銃のブレが大きくなる
/// プレイヤーのルートに付ける。自分が撃った弾には、反応しない。体力の数字は、見せない(演出だけ)。
/// </summary>
public class Suppression : MonoBehaviour
{
    public static readonly List<Suppression> All = new List<Suppression>();

    [Header("=== 検出 ===")]
    [Tooltip("弾が、頭から、この距離(m)以内を通ると、かすめたとみなす")]
    public float radius = 2.5f;
    [Tooltip("これより遅い弾は、無視する(m/秒)")]
    public float minBulletSpeed = 150f;

    [Header("=== レベル ===")]
    [Tooltip("1 発が、いちばん近くを通ったとき(距離 0)に、上がるレベル(0〜1)")]
    [Range(0f, 1f)] public float gainPerBullet = 0.18f;
    [Tooltip("レベルが下がる速さ(1/秒)")]
    public float decayPerSecond = 0.3f;

    [Header("=== 効果 ===")]
    [Tooltip("かすめたときの、視点の弾かれ(度)。いちばん近いとき")]
    public float flinchPitch = 0.8f;
    public float flinchYaw = 0.8f;
    [Tooltip("視点が傾く勢い(度/秒)")]
    public float flinchRoll = 40f;
    [Tooltip("レベル 1 のときの、画面の周辺の暗さ(0〜1)")]
    [Range(0f, 1f)] public float vignetteMax = 0.5f;
    public Color vignetteColor = new Color(0.02f, 0.02f, 0.04f);
    [Tooltip("レベル 1 のとき、銃のブレ(呼吸)が、何倍増えるか(0 で、影響なし)")]
    public float swayBoost = 2f;

    [Header("=== 音(任意) ===")]
    [Tooltip("弾が、風を切る音(ランダムに選ぶ)")]
    public AudioClip[] whizClips;
    [Range(0f, 1f)] public float whizVolume = 1f;

    /// <summary>今のサプレッションのレベル(0〜1)</summary>
    public float Level { get; private set; }
    /// <summary>頭の位置(プレイヤーのカメラ。なければ、少し上)</summary>
    public Vector3 HeadPosition => player != null && player.PlayerCamera != null ? player.PlayerCamera.transform.position
        : team != null ? team.EyePosition : transform.position + Vector3.up * 1.6f;   // ボットは、姿勢で変わる目の高さ

    /// <summary>弾がかすめたことを知らせる(かすめた点、弾の飛んできた向き、撃った人)。ボットが、撃ってきた方向を警戒するのに使う</summary>
    public event System.Action<Vector3, Vector3, GameObject> NearMiss;
    /// <summary>最後にかすめた弾の、飛んできた向きと時刻</summary>
    public Vector3 LastBulletDirection { get; private set; }
    public float LastNearMissTime { get; private set; } = -999f;

    private FpsPlayer player;
    private Team team;

    void Awake()
    {
        player = GetComponent<FpsPlayer>();
        team = GetComponent<Team>();
    }

    void OnEnable()
    {
        if (!All.Contains(this)) All.Add(this);
    }

    void OnDisable()
    {
        All.Remove(this);
    }

    void Update()
    {
        Level = Mathf.MoveTowards(Level, 0f, decayPerSecond * Time.deltaTime);
    }

    /// <summary>弾が、近くをかすめた。closestPoint = 弾が、いちばん近づいた点、distance = そのときの距離</summary>
    public void NotifyNearMiss(Vector3 closestPoint, float distance, GameObject shooter = null, Vector3 bulletDirection = default)
    {
        if (bulletDirection.sqrMagnitude > 0.01f)
        {
            LastBulletDirection = bulletDirection.normalized;
            LastNearMissTime = Time.time;
        }
        NearMiss?.Invoke(closestPoint, bulletDirection, shooter);
        float closeness = Mathf.Clamp01(1f - distance / Mathf.Max(radius, 0.01f));   // 近いほど 1
        Level = Mathf.Clamp01(Level + gainPerBullet * (0.4f + 0.6f * closeness));

        if (player != null)
            player.AddHitFlinch(flinchPitch * closeness, Random.Range(-1f, 1f) * flinchYaw * closeness, Random.Range(-1f, 1f) * flinchRoll * closeness);

        if (whizClips != null && whizClips.Length > 0)
        {
            AudioClip clip = whizClips[Random.Range(0, whizClips.Length)];
            // 銃声と同じ仕組みで鳴らす(音の種類は銃声)。すぐ横を通った音なので、遅れ・遮りはなし
            if (clip != null)
                GunshotAcoustics.PlayAt(closestPoint, clip, whizVolume * SoundSystem.CategoryVolume(SoundCategory.Guns), radius, radius * 4f, false, false, 60f);
        }
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || player == null) return;
        ScreenFx.Draw(vignetteColor, Level * vignetteMax);
    }
}
