using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 音のまとめ役(シーンに一つ。置いていなければ、最初に使ったときに自動で作る)。設定は SoundDef(ISA/Data の SoundData)。
///  - 音の種類ごとの音量(銃声・着弾・足音・銃の操作・息・環境音)
///  - 耳へのダメージ: すぐ近くの大きな銃声で、しばらく音がこもって小さく聞こえ、耳鳴りがする(時間で治る)
///  - リミッター: たくさんの銃声が重なっても、音割れしない
///  - 着弾音: 当たった面の材質で音を選び、銃声と同じ仕組み(距離・空気・遮り・音の速さ)で鳴らす。すぐ近くの着弾は強調する
///  - 環境音: ずっと鳴る音(風など)と、周りのどこかでときどき鳴る音(鳥の声など)
/// 耳の処理(こもり・耳鳴り・リミッター)は、聞く人(AudioListener)に付ける ListenerFx が行う。
/// </summary>
public class SoundSystem : MonoBehaviour
{
    private static SoundSystem instance;
    private static bool quitting;

    /// <summary>シーンの音のまとめ役。無ければ作る(再生中だけ)</summary>
    public static SoundSystem Instance
    {
        get
        {
            if (instance != null) return instance;
            if (quitting || !Application.isPlaying) return null;
            instance = FindAnyObjectByType<SoundSystem>();
            if (instance == null) instance = new GameObject("SoundSystem").AddComponent<SoundSystem>();
            return instance;
        }
    }

    [Tooltip("音の設定のデータアセット。空なら、エディタでは ISA/Data の SoundData を使う。" +
             "ゲームを書き出す(ビルドする)ときは、シーンに SoundSystem を置いて、ここに SoundData を入れる")]
    public SoundDef def;

    [Header("=== 状態(確認用)===")]
    [Tooltip("耳へのダメージ(0 = なし、1 = いちばん遠い)")] public float dbgHearingLoss;
    [Tooltip("リミッターが、直前に下げた量(dB)")] public float dbgLimiterDb;
    [Tooltip("前の着弾の材質")] public SurfaceKind dbgLastImpactSurface;

    private SoundDef fallbackDef;
    private AudioListener cachedListener;
    private ListenerFx fx;
    private float hearingLoss;
    private struct PendingExposure
    {
        public float time;
        public float exposure;
    }
    private readonly List<PendingExposure> pendingExposures = new List<PendingExposure>();   // 遠くの銃声は、音が届いてから耳に効く
    private readonly List<AudioSource> ambientSources = new List<AudioSource>();
    private float nextAmbientOneShot;

    /// <summary>今の音の設定</summary>
    public SoundDef Def
    {
        get
        {
#if UNITY_EDITOR
            // エディタでは、どこに置いても見つける(ISA/Data の中を先に探す)
            if (def == null) def = FindSoundDefInProject();
#endif
            if (def != null) return def;
            if (fallbackDef == null)
            {
                fallbackDef = ScriptableObject.CreateInstance<SoundDef>();
                Debug.LogWarning("[SoundSystem] SoundData が見つからないので、最初の値で鳴らしている(Inspector で変えた値は効かない)。" +
                                 "SoundSystem の Def に SoundData を入れる");
            }
            return fallbackDef;
        }
    }

#if UNITY_EDITOR
    private static SoundDef FindSoundDefInProject()
    {
        string[] found = UnityEditor.AssetDatabase.FindAssets("t:SoundDef", new[] { "Assets/ISA/Data" });
        if (found.Length == 0) found = UnityEditor.AssetDatabase.FindAssets("t:SoundDef");
        if (found.Length == 0) return null;
        return UnityEditor.AssetDatabase.LoadAssetAtPath<SoundDef>(UnityEditor.AssetDatabase.GUIDToAssetPath(found[0]));
    }
#endif

    /// <summary>今の音の設定(まとめ役が無いときは null)</summary>
    public static SoundDef Settings
    {
        get
        {
            SoundSystem s = Instance;
            return s != null ? s.Def : null;
        }
    }

    /// <summary>聞く人(AudioListener)</summary>
    public static AudioListener Listener
    {
        get
        {
            SoundSystem s = Instance;
            return s != null ? s.FindListener() : null;
        }
    }

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Debug.LogWarning("[SoundSystem] シーンに 2 つある。こちらは使わない", this);
            enabled = false;
            return;
        }
        instance = this;
    }

    void OnApplicationQuit()
    {
        quitting = true;
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        if (fallbackDef != null) Destroy(fallbackDef);
    }

    // ================================================================
    // 音量
    // ================================================================

    /// <summary>音の種類ごとの音量(全体の音量 × 種類の音量)</summary>
    public static float CategoryVolume(SoundCategory category)
    {
        SoundSystem s = Instance;
        if (s == null) return 1f;
        SoundDef d = s.Def;
        float v = category switch
        {
            SoundCategory.Guns => d.gunsVolume,
            SoundCategory.Impacts => d.impactsVolume,
            SoundCategory.Footsteps => d.footstepsVolume,
            SoundCategory.Foley => d.foleyVolume,
            SoundCategory.Player => d.playerVolume,
            SoundCategory.Ambient => d.ambientVolume,
            _ => 1f,
        };
        return d.masterVolume * v * ISA.Core.SoundVolume.Get(category.ToString());
    }

    // ================================================================
    // 耳へのダメージ
    // ================================================================

    /// <summary>
    /// 銃声が鳴った(GunshotAcoustics から呼ぶ)。すぐ近くの大きな銃声なら、音が届いたときに、耳が傷む。
    /// loudness = 銃の音の強さ(武器データ。ライフル 1、サプレッサー付きは小さく)、enclosure = 撃った場所の囲まれ具合、
    /// travelTime = 音が届くまでの時間(秒)
    /// </summary>
    public static void NoteGunshot(float distance, bool occluded, float enclosure, bool isLocal, float loudness, float travelTime)
    {
        SoundSystem s = Instance;
        if (s == null || loudness <= 0f) return;
        SoundDef d = s.Def;
        if (!d.hearingDamage) return;
        float near = isLocal ? 1f : Mathf.Clamp01(1f / Mathf.Max(distance, 1f));   // 音の強さ(音圧)は、距離に反比例
        float exposure = loudness * near * (occluded ? 0.3f : 1f) * Mathf.Lerp(1f, d.hearingEnclosedMultiplier, Mathf.Clamp01(enclosure));
        if (exposure < d.hearingThreshold) return;
        s.pendingExposures.Add(new PendingExposure { time = Time.time + travelTime, exposure = exposure });
    }

    // ================================================================
    // 着弾音
    // ================================================================

    /// <summary>
    /// 着弾音を鳴らす(Projectile から呼ぶ)。flesh = 人の体に当たった。shooter = 撃った人(AI に知らせる)。
    /// 聞く人のすぐ近く(Near Impact Radius 以内)の着弾は、大きく鳴らし、鋭い音を重ねる
    /// </summary>
    public static void PlayImpact(Vector3 point, Collider hit, bool flesh, GameObject shooter)
    {
        SoundSystem s = Instance;
        if (s == null) return;
        SoundDef d = s.Def;
        SurfaceKind kind = flesh ? SurfaceKind.Flesh : Surfaces.Of(hit, point);
        s.dbgLastImpactSurface = kind;
        float volume = d.impactVolume * CategoryVolume(SoundCategory.Impacts);

        AudioListener listener = s.FindListener();
        float distance = listener != null ? Vector3.Distance(point, listener.transform.position) : float.MaxValue;
        float near = d.nearImpactRadius > 0f ? Mathf.Clamp01(1f - distance / d.nearImpactRadius) : 0f;   // 近いほど 1
        if (near > 0f)
        {
            volume *= Mathf.Lerp(1f, d.nearImpactBoost, near);
            if (d.nearImpactClips != null && d.nearImpactClips.Length > 0)
            {
                AudioClip snap = d.nearImpactClips[Random.Range(0, d.nearImpactClips.Length)];
                if (snap != null)
                    GunshotAcoustics.PlayAt(point, snap, d.nearImpactVolume * near * CategoryVolume(SoundCategory.Impacts),
                        d.nearImpactRadius, d.nearImpactRadius * 2f, false, false, 60f);
            }
        }

        AudioClip clip = d.impactClips != null ? d.impactClips.Pick(kind) : null;
        if (clip != null) GunshotAcoustics.PlayAt(point, clip, volume, d.impactReferenceDistance, d.impactMaxDistance);
        SoundEvents.Emit(point, d.impactHearingRadius, shooter, SoundKind.Impact);
    }

    /// <summary>跳弾の音(着弾音に重ねる)。銃声と同じ仕組み(距離・空気・遮り・音の速さ)で鳴らす</summary>
    public static void PlayRicochet(Vector3 point, GameObject shooter)
    {
        SoundSystem s = Instance;
        if (s == null) return;
        SoundDef d = s.Def;
        if (d.ricochetClips == null || d.ricochetClips.Length == 0) return;
        AudioClip clip = d.ricochetClips[Random.Range(0, d.ricochetClips.Length)];
        if (clip != null)
            GunshotAcoustics.PlayAt(point, clip, d.ricochetVolume * CategoryVolume(SoundCategory.Impacts), d.ricochetReferenceDistance, d.ricochetMaxDistance, true, true, 45f);
    }

    // ================================================================
    // 毎フレーム
    // ================================================================

    void Update()
    {
        SoundDef d = Def;
        float dt = Time.deltaTime;

        // 届いた銃声で、耳が傷む。時間で治る
        for (int i = pendingExposures.Count - 1; i >= 0; i--)
        {
            if (pendingExposures[i].time > Time.time) continue;
            hearingLoss = Mathf.Min(1f, hearingLoss + d.hearingDamagePerShot * pendingExposures[i].exposure);
            pendingExposures.RemoveAt(i);
        }
        if (!d.hearingDamage) hearingLoss = 0f;
        hearingLoss = Mathf.Max(0f, hearingLoss - d.hearingRecoveryPerSecond * dt);
        dbgHearingLoss = hearingLoss;

        UpdateListenerFx(d);
        UpdateAmbient(d);
    }

    /// <summary>聞く人に付けた耳の処理へ、今の値を渡す</summary>
    private void UpdateListenerFx(SoundDef d)
    {
        AudioListener listener = FindListener();
        if (listener == null) return;
        if (fx == null || fx.gameObject != listener.gameObject)
        {
            fx = listener.GetComponent<ListenerFx>();
            if (fx == null) fx = listener.gameObject.AddComponent<ListenerFx>();
        }
        float shaped = Mathf.Pow(hearingLoss, 0.7f);   // 少しのダメージでも、こもりがわかるように
        fx.cutoff = hearingLoss > 0.001f ? 20000f * Mathf.Pow(Mathf.Clamp(d.muffleCutoff, 200f, 20000f) / 20000f, shaped) : 20000f;
        fx.gain = Mathf.Pow(10f, -d.muffleDb * shaped / 20f);
        fx.tinnitusAmp = d.tinnitusVolume * Mathf.Clamp01(Mathf.InverseLerp(d.tinnitusStart, 1f, hearingLoss));
        fx.tinnitusFrequency = d.tinnitusFrequency;
        fx.limiter = d.limiter;
        fx.ceiling = Mathf.Pow(10f, d.limiterCeilingDb / 20f);
        fx.release = d.limiterRelease;
        dbgLimiterDb = fx.LimiterReductionDb;
    }

    /// <summary>環境音: ずっと鳴る音と、周りのどこかでときどき鳴る音</summary>
    private void UpdateAmbient(SoundDef d)
    {
        int count = d.ambientLoops != null ? d.ambientLoops.Length : 0;
        while (ambientSources.Count < count)
        {
            AudioSource src = gameObject.AddComponent<AudioSource>();
            src.loop = true;
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            ambientSources.Add(src);
        }
        float category = CategoryVolume(SoundCategory.Ambient);
        for (int i = 0; i < ambientSources.Count; i++)
        {
            AudioSource src = ambientSources[i];
            SoundDef.AmbientLoop loop = i < count ? d.ambientLoops[i] : null;
            AudioClip clip = loop != null ? loop.clip : null;
            if (src.clip != clip)
            {
                src.Stop();
                src.clip = clip;
                if (clip != null)
                {
                    src.time = Random.Range(0f, clip.length * 0.9f);   // 途中から鳴らす(毎回同じ所から始まらないように)
                    src.Play();
                }
            }
            src.volume = loop != null ? loop.volume * category : 0f;
        }

        if (d.ambientOneShots == null || d.ambientOneShots.Length == 0 || Time.time < nextAmbientOneShot) return;
        nextAmbientOneShot = Time.time + Random.Range(Mathf.Max(d.ambientOneShotInterval.x, 0.1f), Mathf.Max(d.ambientOneShotInterval.y, d.ambientOneShotInterval.x, 0.1f));
        AudioListener listener = FindListener();
        AudioClip shot = d.ambientOneShots[Random.Range(0, d.ambientOneShots.Length)];
        if (listener == null || shot == null) return;
        Vector2 dir = Random.insideUnitCircle.normalized;
        float distance = Random.Range(d.ambientOneShotDistance.x, Mathf.Max(d.ambientOneShotDistance.x, d.ambientOneShotDistance.y));
        Vector3 position = listener.transform.position + new Vector3(dir.x, 0f, dir.y) * distance + Vector3.up * Random.Range(2f, 10f);
        GunshotAcoustics.PlayAt(position, shot, d.ambientOneShotVolume * category, Mathf.Max(d.ambientOneShotDistance.x, 1f), 1000f, false, true, 30f);
    }

    private AudioListener FindListener()
    {
        if (cachedListener != null && cachedListener.isActiveAndEnabled) return cachedListener;
        cachedListener = FindAnyObjectByType<AudioListener>();
        return cachedListener;
    }
}
