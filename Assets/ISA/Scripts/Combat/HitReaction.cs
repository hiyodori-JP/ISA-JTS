using UnityEngine;

/// <summary>
/// 被弾の演出(プレイヤー用)。体力の数字は見せず、演出で伝える。
///  - 撃たれた瞬間: 視点が弾かれる(下向き + 左右 + 傾き)。ダメージが大きいほど、強い
///  - 画面の周辺が、赤く光る
///  - 超瀕死: 画面の周辺が、赤く脈打つ。心拍の音(任意)
///  - 被弾の音(任意)
/// プレイヤーのルート(Health と FpsPlayer のあるオブジェクト)に付ける。敵には付けない。
/// </summary>
[RequireComponent(typeof(Health))]
public class HitReaction : MonoBehaviour
{
    [Header("=== 視点の弾かれ ===")]
    [Tooltip("撃たれたとき、視点が下へ弾かれる量(度)。ダメージ 45 のとき")]
    public float flinchPitch = 2.5f;
    [Tooltip("視点が左右へ弾かれる量の最大(度。向きはランダム)")]
    public float flinchYaw = 1.5f;
    [Tooltip("視点が傾く勢いの最大(度/秒。向きはランダム)")]
    public float flinchRoll = 90f;

    [Header("=== 画面の赤い光 ===")]
    public Color flashColor = new Color(0.8f, 0.04f, 0.04f);
    [Tooltip("撃たれた瞬間の、赤い光の濃さ(0〜1)。ダメージ 45 のとき")]
    [Range(0f, 1f)] public float flashPeak = 0.4f;
    [Tooltip("赤い光が消えるまでの時間(秒)")]
    public float flashDuration = 0.6f;

    [Header("=== 超瀕死 ===")]
    [Tooltip("超瀕死のとき、画面の周辺が脈打つ")]
    public bool criticalPulse = true;
    public Color criticalColor = new Color(0.6f, 0.02f, 0.02f);
    [Range(0f, 1f)] public float criticalAlpha = 0.35f;
    [Tooltip("脈打つ速さ(回/秒)")]
    public float criticalPulseRate = 1.3f;

    [Header("=== 音(任意) ===")]
    public AudioClip[] hitClips;
    [Range(0f, 1f)] public float hitVolume = 0.8f;
    [Tooltip("超瀕死の間、ループで鳴らす音(心拍など)")]
    public AudioClip criticalLoop;
    [Range(0f, 1f)] public float criticalLoopVolume = 0.6f;

    private Health health;
    private CombatCondition condition;
    private FpsPlayer player;
    private AudioSource loopSource;
    private AudioSource oneShotSource;
    private float flashAlpha;

    void Awake()
    {
        health = GetComponent<Health>();
        condition = GetComponent<CombatCondition>();
        player = GetComponent<FpsPlayer>();
        oneShotSource = gameObject.AddComponent<AudioSource>();
        oneShotSource.playOnAwake = false;
        oneShotSource.spatialBlend = 0f;
        loopSource = gameObject.AddComponent<AudioSource>();
        loopSource.playOnAwake = false;
        loopSource.loop = true;
        loopSource.spatialBlend = 0f;
        loopSource.volume = 0f;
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
        float s = Mathf.Clamp(amount / 45f, 0.3f, 2.5f);   // 5.56mm 1 発(45)を、1 とする強さ
        if (part == BodyPart.Head) s *= 1.5f;              // 頭は、強く弾かれる

        if (player != null)
            player.AddHitFlinch(flinchPitch * s, Random.Range(-1f, 1f) * flinchYaw * s, Random.Range(-1f, 1f) * flinchRoll * s);

        flashAlpha = Mathf.Max(flashAlpha, Mathf.Clamp01(flashPeak * Mathf.Min(s, 1.5f)));

        if (hitClips != null && hitClips.Length > 0)
        {
            AudioClip clip = hitClips[Random.Range(0, hitClips.Length)];
            if (clip != null) oneShotSource.PlayOneShot(clip, hitVolume);
        }
    }

    void Update()
    {
        flashAlpha = Mathf.MoveTowards(flashAlpha, 0f, flashPeak / Mathf.Max(flashDuration, 0.05f) * Time.deltaTime);

        // 超瀕死の間だけ、ループ音を鳴らす
        if (criticalLoop != null)
        {
            bool critical = health.IsCritical;
            if (critical && !loopSource.isPlaying) { loopSource.clip = criticalLoop; loopSource.Play(); }
            float targetVolume = critical ? criticalLoopVolume : 0f;
            loopSource.volume = Mathf.MoveTowards(loopSource.volume, targetVolume, Time.deltaTime * 1.5f);
            if (condition != null) loopSource.pitch = Mathf.Clamp(condition.HeartRate / 80f, 0.8f, 2f);   // 心拍数に合わせて、速く鳴る
            if (!critical && loopSource.isPlaying && loopSource.volume <= 0.001f) loopSource.Stop();
        }
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || player == null) return;   // プレイヤー以外は、画面に何も出さない

        ScreenFx.Draw(flashColor, flashAlpha);

        if (criticalPulse && health.IsCritical)
        {
            // 心拍のように、2回続けて脈打つ。CombatCondition があれば、その心拍(緊張で速くなる)に合わせる
            float t = Time.time * criticalPulseRate;
            float phase = t - Mathf.Floor(t);
            float beat = Mathf.Max(Mathf.Sin(phase * Mathf.PI * 2f), 0f) + 0.6f * Mathf.Max(Mathf.Sin((phase - 0.25f) * Mathf.PI * 2f), 0f);
            if (condition != null) beat = condition.Beat;
            ScreenFx.Draw(criticalColor, criticalAlpha * (0.35f + 0.65f * Mathf.Clamp01(beat)));
        }
    }
}
