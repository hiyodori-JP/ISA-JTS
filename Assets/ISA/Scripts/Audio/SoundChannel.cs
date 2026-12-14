using UnityEngine;

/// <summary>
/// 同じ GameObject の AudioSource(足音など)を、音の種類の音量(SoundData)に合わせる。
/// 聞く人との間に壁や丘があれば、小さく・こもらせる(銃声と同じ調べ方)。
/// 聞く人と同じ人(自分の足音など)は、遮らない。
/// FpsPlayer・WeaponSystem が、自分の音源に自動で付ける。
/// </summary>
public class SoundChannel : MonoBehaviour
{
    public SoundCategory category = SoundCategory.Footsteps;
    [Tooltip("聞く人との間に壁や丘があれば、小さく・こもらせる")]
    public bool occlusion = true;
    [Tooltip("この音源の大きさ(音の種類の音量に掛ける)")]
    [Range(0f, 1f)] public float volume = 1f;

    private AudioSource[] sources;
    private AudioLowPassFilter lowPass;
    private float blend;   // 0 = 遮られていない、1 = 遮られている
    private bool blocked;
    private float nextCheck;

    void Awake()
    {
        sources = GetComponents<AudioSource>();
    }

    void LateUpdate()
    {
        SoundDef d = SoundSystem.Settings;
        if (d == null) return;

        AudioListener listener = SoundSystem.Listener;
        bool check = occlusion && listener != null && listener.transform.root != transform.root && InRange(listener.transform.position);
        if (!check) blocked = false;
        else if (Time.time >= nextCheck)
        {
            nextCheck = Time.time + d.occlusionCheckInterval * Random.Range(0.8f, 1.2f);
            blocked = GunshotAcoustics.Occluded(listener.transform.position, transform.position);
        }
        blend = Mathf.MoveTowards(blend, blocked ? 1f : 0f, Time.deltaTime / Mathf.Max(d.occlusionFadeTime, 0.01f));

        float v = volume * SoundSystem.CategoryVolume(category) * Mathf.Lerp(1f, d.occludedVolume, blend);
        foreach (AudioSource s in sources) if (s != null) s.volume = v;

        if (blend > 0.001f)
        {
            if (lowPass == null) lowPass = gameObject.AddComponent<AudioLowPassFilter>();
            lowPass.enabled = true;
            lowPass.cutoffFrequency = 22000f * Mathf.Pow(Mathf.Clamp(d.occludedCutoff, 100f, 22000f) / 22000f, blend);
        }
        else if (lowPass != null && lowPass.enabled) lowPass.enabled = false;
    }

    /// <summary>どれかの音源が聞こえる距離にいるか(遠すぎる音源は、壁を調べない)</summary>
    private bool InRange(Vector3 ear)
    {
        float sq = (ear - transform.position).sqrMagnitude;
        foreach (AudioSource s in sources)
            if (s != null && sq <= s.maxDistance * s.maxDistance) return true;
        return false;
    }
}
