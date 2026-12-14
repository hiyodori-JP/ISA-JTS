using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// GunshotAcoustics の、弾の衝撃波(音より速い弾が、耳の近くを通ったときの「パチッ」)
/// </summary>
public partial class GunshotAcoustics
{
    // ================================================================
    // 弾の衝撃波
    // ================================================================

    /// <summary>
    /// 音より速い弾は、後ろへ円すい形の衝撃波(マッハ円すい)を引きずって飛ぶ。耳に届くのは、弾が耳の横を通る少し前に、
    /// 弾道の手前(撃った人の側)で出た衝撃波なので、「パチッ」は弾道の手前の方から、弾が通った少しあとに聞こえる。
    /// 遠くから撃たれると、衝撃波のほうが銃声より先に届く。
    /// </summary>
    private bool CheckCrack(Vector3 from, Vector3 to, Vector3 velocity, GameObject owner, AudioClip clip)
    {
        float c = Mathf.Max(speedOfSound, 1f);
        float speed = velocity.magnitude;
        if (speed <= c * 1.05f) return true;   // 音より遅い弾は、衝撃波が出ない
        AudioListener listener = FindListener();
        if (listener == null) return false;
        if (owner != null && listener.transform.root == owner.transform.root) return true;   // 自分の弾

        Vector3 ear = listener.transform.position;
        Vector3 seg = to - from;
        float lenSq = seg.sqrMagnitude;
        if (lenSq < 1e-6f) return false;
        float t = Vector3.Dot(ear - from, seg) / lenSq;
        if (t > 1f) return false;   // まだ耳の横まで来ていない
        if (t < 0f) return true;    // もう通り過ぎた(遠ざかっている)
        Vector3 closest = from + seg * t;
        float miss = Vector3.Distance(closest, ear);
        if (miss > crackRadius) return true;

        // 衝撃波が出た点: 耳の横から、弾道を miss / tan(マッハ角) だけ戻った所
        Vector3 dir = seg / Mathf.Sqrt(lenSq);
        float sin = c / speed, cos = Mathf.Sqrt(1f - sin * sin);
        Vector3 emit = closest - dir * Mathf.Min(miss * cos / sin, crackRadius * 3f);
        // 弾が耳の横を通ってから、衝撃波が届くまでの時間(このステップで、もう通り過ぎた分を引く)
        float sinceClosest = (1f - t) * Time.fixedDeltaTime;
        float delay = Mathf.Max(0f, miss / c * (speed / c - cos) - sinceClosest);

        AudioClip crack = clip != null ? clip : crackClip != null ? crackClip : GetCrackClip();
        float vol = crackVolume * Mathf.Min(1f, Mathf.Pow(Mathf.Max(miss, 0.5f), -0.75f))   // 衝撃波の強さは、距離の 3/4 乗で弱まる
                    * SoundSystem.CategoryVolume(SoundCategory.Guns);
        float lp = Mathf.Lerp(20000f, 5000f, miss / crackRadius);
        PlayVoice(emit, crack, vol, lp, AudioSettings.dspTime + delay, miss, -32, crackSpread);
        dbgLastCrackMiss = miss;
        return true;
    }

    private AudioClip GetCrackClip()
    {
        if (crackClips == null)
        {
            crackClips = new AudioClip[3];
            for (int v = 0; v < crackClips.Length; v++) crackClips[v] = BuildCrack(v);
        }
        return crackClips[Random.Range(0, crackClips.Length)];
    }

    /// <summary>
    /// 衝撃波の音を作る: 一瞬で押して、まっすぐ引いて、戻る「N 波」(0.3ms ほど)。
    /// 少し遅れて、地面ではね返った N 波が続き、空気を裂く短い「シュッ」が重なる
    /// </summary>
    private static AudioClip BuildCrack(int variant)
    {
        int fs = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
        var rng = new System.Random(9173 + variant * 31);
        int len = Mathf.RoundToInt(0.12f * fs);
        var mono = new float[len];
        int start = Mathf.RoundToInt(0.002f * fs);
        int width = Mathf.Max(4, Mathf.RoundToInt((0.00025f + 0.0001f * (float)rng.NextDouble()) * fs));
        AddNWave(mono, start, width, 1f);
        int groundDelay = Mathf.RoundToInt((0.002f + 0.003f * (float)rng.NextDouble()) * fs);
        AddNWave(mono, start + groundDelay, width + 2, 0.55f);

        float tau = 0.006f * fs;
        float prev = 0f;
        for (int i = start; i < len; i++)
        {
            float noise = (float)rng.NextDouble() * 2f - 1f;
            mono[i] += 0.12f * (noise - prev) * Mathf.Exp(-(i - start) / tau);   // 高い音だけの雑音が、すぐ消える
            prev = noise;
        }
        float[] smooth = LowPass(mono, 14000f, fs);
        return Finish("BulletCrack" + variant, smooth, smooth, 0.9f, 0.5f, fs);
    }

    private static void AddNWave(float[] x, int at, int width, float amp)
    {
        for (int i = 0; i < width && at + i < x.Length; i++)
            x[at + i] += amp * (1f - 2f * i / (width - 1));
    }
}
