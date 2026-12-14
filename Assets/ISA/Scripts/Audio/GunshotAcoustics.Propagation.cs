using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// GunshotAcoustics の、音の伝わり方(3D の音源の割り当て、距離・空気・地面・銃口の向き・遮り、大きい音の優先度、連射の重なり)
/// </summary>
public partial class GunshotAcoustics
{
    /// <summary>銃声以外の短い音を鳴らす(PlayAt から呼ぶ)</summary>
    private void EmitPoint(Vector3 position, AudioClip clip, float volume, float referenceDist, float maxDist, bool delay, bool occlusion, float spread)
    {
        AudioListener listener = FindListener();
        Vector3 ear = listener != null ? listener.transform.position : position;
        float distance = Vector3.Distance(position, ear);
        if (distance > maxDist) return;
        float gain = distance <= referenceDist ? 1f : Mathf.Pow(referenceDist / distance, rolloffDbPerDoubling / 6.0206f);
        gain *= Mathf.Clamp01((maxDist - distance) / Mathf.Max(maxDist * 0.2f, 0.01f));   // いちばん遠い所で、急に消えないように
        bool blocked = occlusion && IsBlocked(ear, position, distance, 0.5f, 0.3f);
        float vol = volume * gain * (blocked ? occludedVolume : 1f);
        float lp = AirCutoff(distance) * (blocked ? occludedLowPass : 1f);
        double start = AudioSettings.dspTime + (delay ? distance / Mathf.Max(speedOfSound, 1f) : 0.0);
        PlayVoice(position, clip, vol, lp, start, distance, 48, spread);
    }

    /// <summary>
    /// 3D の音を鳴らす。空いている音源がなければ、耳で聞いていちばん小さい音(鳴り終わりに近いほど小さいとみる)を止めて使う。
    /// それもこの音より大きければ、この音を鳴らさない。いま鳴っている大きい音に埋もれて聞こえない音も、鳴らさない
    /// </summary>
    private void PlayVoice(Vector3 position, AudioClip clip, float volume, float cutoff, double startTime, float distance, int priorityOffset, float spread,
        float pitch = 1f)
    {
        if (clip == null || volume <= 0.002f) return;
        double now = AudioSettings.dspTime;
        if (!Audible(volume, now)) { dbgCulled++; return; }

        Voice pick = null, weakest = null;
        float weakestLevel = float.MaxValue;
        foreach (Voice v in voices)
        {
            if (v.end <= now) { pick = v; break; }
            float remain = Mathf.Clamp01((float)((v.end - now) / v.length));
            float level = v.level * remain;
            if (level < weakestLevel) { weakestLevel = level; weakest = v; }
        }
        if (pick == null)
        {
            if (weakest == null || weakestLevel >= volume) { dbgCulled++; return; }
            pick = weakest;
        }

        pick.source.Stop();
        pick.source.transform.position = position;
        pick.source.clip = clip;
        pick.source.volume = volume;
        pick.source.pitch = pitch;
        pick.source.spread = spread;   // 広がり: 大きいほど、横からの音も両耳で聞こえる(片耳だけで鳴る不自然さを防ぐ)
        pick.lowPass.cutoffFrequency = Mathf.Max(cutoff, 100f);
        // 遠い音ほど優先度を下げる(Unity は、同時に鳴る音が多いと、優先度の低い音から省く)
        pick.source.priority = Mathf.Clamp(64 + priorityOffset + Mathf.RoundToInt(distance / Mathf.Max(maxAudibleDistance, 1f) * 128f), 0, 256);
        pick.source.PlayScheduled(startTime);
        pick.length = Mathf.Max(clip.length / Mathf.Max(pitch, 0.01f), 0.01f);
        pick.end = System.Math.Max(startTime, now) + pick.length;
        pick.level = volume;
    }

    // ---- いま鳴っている一番大きい音(大きい音の直後は、小さい音が聞こえない)----
    private double loudTime;
    private float loudPeak;

    private float CurrentLoudness(double now)
    {
        return loudPeak * Mathf.Exp(-(float)(now - loudTime) / Mathf.Max(loudnessRelease, 0.01f));
    }

    private void NoteLoudness(float level, double now)
    {
        if (level >= CurrentLoudness(now)) { loudPeak = level; loudTime = now; }
    }

    private bool Audible(float level, double now)
    {
        NoteLoudness(level, now);
        return level >= CurrentLoudness(now) * Mathf.Pow(10f, -loudnessWindowDb / 20f);
    }

    /// <summary>距離による大きさ(Reference Distance までは 1。そこから、倍の距離ごとに Rolloff Db Per Doubling だけ減る)</summary>
    private float DistanceGain(float distance)
    {
        if (distance <= referenceDistance) return 1f;
        return Mathf.Pow(referenceDistance / distance, rolloffDbPerDoubling / 6.0206f);
    }

    /// <summary>
    /// 空気で高い音が消える(遠いほど、高い音を削る境目の周波数が下がる)。空気の吸収(dB)は、周波数の 2 乗と距離にほぼ比例するので、
    /// 3dB 小さくなる周波数を、高い音を削る境目にする。4kHz で 100m あたり 2.8dB なら: 30m で約 7500Hz、100m で約 4100Hz、400m で約 2100Hz、1km で約 1300Hz
    /// </summary>
    private float AirCutoff(float distance)
    {
        if (distance < 1f) return 20000f;
        float perHz2 = Mathf.Max(airAbsorption4kHz, 0.01f) / 100f / (4000f * 4000f);   // 1m・1Hz² あたりの吸収(dB)
        return Mathf.Clamp(Mathf.Sqrt(3f / (perHz2 * distance)), 250f, 20000f);
    }

    /// <summary>
    /// 地面の効果(大きさの倍率): 撃った人も聞く人も地面に近いと、音は地面すれすれを通り、草地や土に吸われる。
    /// 遠い(20m〜200m で強くなる)ほど、地面すれすれ(見上げる角度が 10 度より小さい)ほど強い
    /// </summary>
    private float GroundEffect(Vector3 shot, Vector3 ear, float distance)
    {
        if (groundEffectDb <= 0f || distance < 20f) return 1f;
        float heights = HeightAboveGround(shot) + HeightAboveGround(ear);
        float angle = Mathf.Atan2(heights, distance) * Mathf.Rad2Deg;
        float graze = 1f - Mathf.Clamp01(angle / 10f);
        float far = Mathf.InverseLerp(20f, 200f, distance);
        return Mathf.Pow(10f, -groundEffectDb * graze * far / 20f);
    }

    /// <summary>地面(下にある、はね返す物)からの高さ(m)。50m 以内に無ければ 50</summary>
    private float HeightAboveGround(Vector3 p)
    {
        CountRays(1);
        int n = Physics.RaycastNonAlloc(p, Vector3.down, occlusionHits, 50f, reflectorMask, QueryTriggerInteraction.Ignore);
        float best = 50f;
        for (int i = 0; i < n; i++)
        {
            if (occlusionHits[i].distance < 0.05f || IsMovingObject(occlusionHits[i].collider)) continue;
            best = Mathf.Min(best, occlusionHits[i].distance);
        }
        return best;
    }

    /// <summary>
    /// 銃口の向き(大きさの倍率)。toward = 撃った位置から、音が向かう先。銃口の真正面で 1、真横で Directivity Db の半分、真後ろで Directivity Db 小さい。
    /// bright = 高い音を削る境目の倍率(真後ろで Directivity Rear Brightness)。銃口の向きが無ければ 1
    /// </summary>
    private float Directivity(Vector3 muzzleDirection, Vector3 toward, out float bright)
    {
        bright = 1f;
        if (muzzleDirection.sqrMagnitude < 1e-6f || toward.sqrMagnitude < 1e-6f) return 1f;
        float back = (1f - Vector3.Dot(muzzleDirection.normalized, toward.normalized)) * 0.5f;   // 0 = 正面、0.5 = 真横、1 = 真後ろ
        bright = Mathf.Lerp(1f, directivityRearBrightness, back);
        return Mathf.Pow(10f, -directivityDb * back / 20f);
    }

    /// <summary>
    /// from から to までの間に、丘や壁があるか(両端の近く = 本人の当たり判定と、飛んでいる弾・薬莢は除く)。
    /// まっすぐの線が遮られたら、上と横に 1.5m ずらした線も調べ、どれかが通れば遮られていないとする
    /// (細い木の幹などは、音が回り込んで届くため)。
    /// </summary>
    private bool IsBlocked(Vector3 from, Vector3 to, float distance, float skipNear, float skipFar)
    {
        if (distance < skipNear + skipFar) return false;
        if (!LineBlocked(from, to, skipNear, skipFar)) return false;
        Vector3 dir = (to - from).normalized;
        Vector3 side = Vector3.Cross(Vector3.up, dir);
        if (side.sqrMagnitude < 1e-4f) side = Vector3.right;
        side = side.normalized * 1.5f;
        Vector3 up = Vector3.up * 1.5f;
        if (!LineBlocked(from + up, to + up, skipNear, skipFar)) return false;
        if (!LineBlocked(from + side, to + side, skipNear, skipFar)) return false;
        return true;
    }

    private bool LineBlocked(Vector3 from, Vector3 to, float skipNear, float skipFar)
    {
        float distance = Vector3.Distance(from, to);
        if (distance < skipNear + skipFar) return false;
        CountRays(1);
        Vector3 dir = (to - from) / distance;
        int n = Physics.RaycastNonAlloc(from, dir, occlusionHits, distance - skipFar, reflectorMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            if (occlusionHits[i].distance < skipNear) continue;
            if (IsMovingObject(occlusionHits[i].collider)) continue;
            return true;
        }
        return false;
    }

    /// <summary>飛んでいる弾・落ちた薬莢など、動く物(物理で動く Rigidbody)。音をはね返す・遮る物として数えない</summary>
    private static bool IsMovingObject(Collider c)
    {
        Rigidbody rb = c.attachedRigidbody;
        return rb != null && !rb.isKinematic;
    }

    private void CountRays(int n)
    {
        if (rayFrame != Time.frameCount) { rayFrame = Time.frameCount; raysThisFrame = 0; }
        raysThisFrame += n;
        dbgRaysThisFrame = raysThisFrame;
    }

    // ---- 連射の重なり ----
    private double loadTime;
    private float load;

    /// <summary>
    /// 連射で重なる残響とこだまの、1発あたりの大きさの倍率。直前の銃声がどれくらい重なっているか(load)を数え、
    /// 1/√load にする(何本重なっても、響きの量がほぼ一定になる)。1発だけなら 1。
    /// </summary>
    private float RapidFireScale(double now)
    {
        float tau = Mathf.Max(tailDecayTime * 0.35f, 0.1f);
        load = load * Mathf.Exp(-(float)(now - loadTime) / tau) + 1f;
        loadTime = now;
        return Mathf.Pow(load, -0.5f * rapidFireCompensation);
    }

    private AudioListener FindListener()
    {
        if (cachedListener != null && cachedListener.isActiveAndEnabled) return cachedListener;
        cachedListener = FindAnyObjectByType<AudioListener>();
        return cachedListener;
    }
}
