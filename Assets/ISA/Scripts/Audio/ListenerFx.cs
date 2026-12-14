using UnityEngine;

/// <summary>
/// 聞く人(AudioListener)の耳の処理。全部の音を混ぜたあとに、次の順でかける(音のまとめ役 SoundSystem が自動で付ける):
///  1. 耳へのダメージ: 高い音を削り(こもる)、全体を小さくする
///  2. 耳鳴り: 高い「キーン」を足す(作った音)
///  3. リミッター: 大きすぎる瞬間だけ全体を下げて、音割れを防ぐ
/// 値は SoundSystem が毎フレーム渡す。音の処理は別のスレッドで動くので、ここでは Unity の機能を呼ばない。
/// </summary>
public class ListenerFx : MonoBehaviour
{
    [System.NonSerialized] public volatile float cutoff = 20000f;      // こもり具合(Hz)。19000 以上なら削らない
    [System.NonSerialized] public volatile float gain = 1f;            // 全体の大きさ
    [System.NonSerialized] public volatile float tinnitusAmp;          // 耳鳴りの大きさ
    [System.NonSerialized] public volatile float tinnitusFrequency = 4800f;
    [System.NonSerialized] public volatile bool limiter = true;
    [System.NonSerialized] public volatile float ceiling = 0.89f;      // リミッターの上限(1 が最大)
    [System.NonSerialized] public volatile float release = 0.2f;       // リミッターが戻る時間(秒)

    /// <summary>リミッターが、直前に下げた量(dB。確認用)</summary>
    public float LimiterReductionDb => reductionDb;

    private volatile float reductionDb;
    private int sampleRate = 48000;
    private readonly float[] lp1 = new float[8];
    private readonly float[] lp2 = new float[8];
    private float cutoffNow = 20000f, gainNow = 1f, tinNow, env;
    private double phase;

    void Awake()
    {
        sampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
    }

    void OnAudioFilterRead(float[] data, int channels)
    {
        if (channels <= 0 || channels > lp1.Length) return;
        int frames = data.Length / channels;
        if (frames == 0) return;
        double sr = sampleRate;

        // こもり具合は、1 回の処理(約 20ms)ごとに少しずつ近づける
        cutoffNow += (cutoff - cutoffNow) * 0.3f;
        bool filter = cutoffNow < 19000f;
        float a = filter ? 1f - (float)System.Math.Exp(-2.0 * System.Math.PI * cutoffNow / sr) : 1f;
        // 大きさ・耳鳴りは、サンプルごとになめらかに近づける(ぷつぷつ鳴らないように)
        float smooth = 1f - (float)System.Math.Exp(-1.0 / (0.03 * sr));
        float targetGain = gain, targetTin = tinnitusAmp;
        double step = tinnitusFrequency / sr;
        bool lim = limiter;
        float ceil = System.Math.Max(ceiling, 0.01f);
        float relCoef = (float)System.Math.Exp(-1.0 / (System.Math.Max(release, 0.005f) * sr));
        float minGain = 1f;

        for (int f = 0; f < frames; f++)
        {
            gainNow += (targetGain - gainNow) * smooth;
            tinNow += (targetTin - tinNow) * smooth;
            float tin = 0f;
            if (tinNow > 1e-6f)
            {
                phase += step;
                if (phase >= 1.0) phase -= 1.0;
                tin = tinNow * (float)System.Math.Sin(2.0 * System.Math.PI * phase);
            }

            int i0 = f * channels;
            float peak = 0f;
            for (int c = 0; c < channels; c++)
            {
                float x = data[i0 + c];
                if (filter)
                {
                    // 一次のローパスを 2 回(高い音を急に削る)
                    lp1[c] += a * (x - lp1[c]);
                    lp2[c] += a * (lp1[c] - lp2[c]);
                    x = lp2[c];
                }
                else lp1[c] = lp2[c] = x;   // 削らない間も、状態を合わせておく(かけ始めにぷつっと鳴らないように)
                x = x * gainNow + tin;
                data[i0 + c] = x;
                float ax = x < 0f ? -x : x;
                if (ax > peak) peak = ax;
            }

            if (!lim) continue;
            // 大きすぎる瞬間は、すぐ下げ、ゆっくり戻す
            env = peak > env * relCoef ? peak : env * relCoef;
            if (env <= ceil) continue;
            float g = ceil / env;
            if (g < minGain) minGain = g;
            for (int c = 0; c < channels; c++) data[i0 + c] *= g;
        }
        reductionDb = minGain < 1f ? 20f * (float)System.Math.Log10(minGain) : 0f;
    }
}
