using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// GunshotAcoustics の、残響・こだまの音を作る(響きの型を作って畳み込む。別のスレッド)
/// </summary>
public partial class GunshotAcoustics
{
    // ================================================================
    // 残響とこだまの音を作る(銃声の音ごとに一度だけ。何種類か作り、毎回ランダムに選ぶ)
    // ================================================================

    /// <summary>
    /// 残響の音(何種類かのうち、できあがっているものからランダムに1つ。まだ無ければ null)。
    /// enclosed = 囲まれた場所の残響、size = その部屋の広さの段階(0 = 狭い、1 = 目安、2 = 広い)。
    /// 初めて使う銃声の音なら、別のスレッドで作り始める。種類ごとに響きの型が違うので、連射で重なっても「うなる」ことがない。
    /// 音のデータを読めないとき(Load Type が Streaming など)は、いつも null。
    /// </summary>
    private AudioClip GetTailClip(AudioClip source, bool enclosed, int size)
    {
        if (source == null) return null;
        int kind = enclosed ? 1 + Mathf.Clamp(size, 0, RoomSizeScale.Length - 1) : 0;
        string settings = TailSettingsKey(kind);
        if (settings != tailSettings[kind])
        {
            DropTails(kind);
            tailSettings[kind] = settings;
        }
        if (!tailSets.TryGetValue((source, kind), out TailSet set))
        {
            set = StartTails(source, kind);
            tailSets[(source, kind)] = set;
        }
        FinishTails(set);

        int ready = 0;
        foreach (AudioClip c in set.clips) if (c != null) ready++;
        if (ready == 0) return null;
        int pick = Random.Range(0, ready);
        foreach (AudioClip c in set.clips)
        {
            if (c == null) continue;
            if (pick-- == 0) return c;
        }
        return null;
    }

    private string TailSettingsKey(int kind)
    {
        string common = $"{tailExciteLength}|{tailEarlyBrightness}|{tailLowPass}|{tailDarkenTime}|{tailDiffusion}|{tailVariants}|{tailRepeatAmount}|{tailRepeatBrightness}";
        if (kind == 0 && openTailImpulseResponse != null) return $"IR:{openTailImpulseResponse.GetInstanceID()}|{impulseSkipDirect}|{tailExciteLength}";
        return kind == 0 ? $"{tailDecayTime}|{tailDelay}|{tailDensity}|{tailBuildUpTime}|{tailPhysicalDarkening}|{tailAbsorptionScale}|{tailLowCut}|{airAbsorption4kHz}|{speedOfSound}|{common}"
                         : $"{enclosedTailDecayTime}|{enclosedTailDelay}|{enclosedTailDensity}|{common}";
    }

    /// <summary>設定が変わったので、その種類の残響を捨てる(作っている途中のものは、できあがっても使わない)</summary>
    private void DropTails(int kind)
    {
        var drop = new List<(AudioClip, int)>();
        foreach (KeyValuePair<(AudioClip, int), TailSet> kv in tailSets)
        {
            if (kv.Key.Item2 != kind) continue;
            foreach (AudioClip c in kv.Value.clips) if (c != null) Destroy(c);
            buildingTails.Remove(kv.Value);
            drop.Add(kv.Key);
        }
        foreach (var key in drop) tailSets.Remove(key);
    }

    /// <summary>残響を作り始める(銃声の音を読むのはここ。響きの型を作って畳み込むのは、別のスレッド)</summary>
    private TailSet StartTails(AudioClip source, int kind)
    {
        int variants = Mathf.Max(1, tailVariants);
        var set = new TailSet
        {
            clips = new AudioClip[variants],
            jobs = new TailJob[variants],
            name = source.name + (kind == 0 ? "_Tail" : "_TailRoom" + (kind - 1) + "_"),
        };
        float[] input = ReadMono(source, out float inPeak);
        if (input == null)
        {
            Debug.LogWarning($"[GunshotAcoustics] {source.name} の音のデータを読めないので、残響の音を作れない。音の Load Type を Decompress On Load にする", source);
            return set;
        }
        // なめらかな響きほど、同じ山の高さでも大きく聞こえるので、少し下げる
        set.targetPeak = inPeak * 0.3f * Mathf.Lerp(0.7f, 1f, Mathf.Clamp01(tailRepeatAmount));

        TailParams p = MakeTailParams(source, kind);
        float[] excite = Head(input, Mathf.RoundToInt(Mathf.Max(tailExciteLength, 0.005f) * source.frequency));
        for (int v = 0; v < variants; v++)
        {
            var job = new TailJob();
            set.jobs[v] = job;
            int variant = v;
            System.Threading.Tasks.Task.Run(() => BuildTailJob(job, excite, p, variant));
        }
        buildingTails.Add(set);
        return set;
    }

    /// <summary>作り終わった残響を、音にする(Unity の音は、メインのスレッドでしか作れない)。全部終わったら true</summary>
    private bool FinishTails(TailSet set)
    {
        bool all = true;
        for (int v = 0; v < set.jobs.Length; v++)
        {
            TailJob job = set.jobs[v];
            if (job == null) continue;
            if (!job.done) { all = false; continue; }
            if (job.failed) Debug.LogWarning($"[GunshotAcoustics] 残響の音 {set.name}{v} を作れなかった");
            else set.clips[v] = Finish(set.name + v, job.left, job.right, set.targetPeak, 0.85f, job.fs);
            set.jobs[v] = null;
        }
        return all;
    }

    /// <summary>
    /// こだまの音(何種類かのうち、ランダムに1つ)。丘や林のでこぼこで、少しずつずれた反射が重なるので、
    /// 銃声を Echo Smear の時間の中で少しずつずらして重ね、ぼやけた「ドォン…」にする(最初が一番大きい)。
    /// </summary>
    private AudioClip GetEchoClip(AudioClip source)
    {
        string settings = $"{echoSmear}|{echoSmearCount}|{echoLowPass}";
        buildEcho ??= BuildEcho;
        return PickVariant(source, echoClips, ref echoClipsSettings, settings, 3, buildEcho, "こだま");
    }

    private AudioClip PickVariant(AudioClip source, Dictionary<AudioClip, AudioClip[]> cache, ref string cacheSettings, string settings,
        int variants, System.Func<AudioClip, int, AudioClip> build, string label)
    {
        if (source == null) return null;
        if (settings != cacheSettings)
        {
            foreach (AudioClip[] arr in cache.Values) foreach (AudioClip c in arr) if (c != null) Destroy(c);
            cache.Clear();
            cacheSettings = settings;
        }
        if (!cache.TryGetValue(source, out AudioClip[] list))
        {
            list = new AudioClip[variants];
            for (int v = 0; v < variants; v++) list[v] = build(source, v);
            cache[source] = list;
            if (list[0] == null)
                Debug.LogWarning($"[GunshotAcoustics] {source.name} の音のデータを読めないので、{label}の音を作れない。音の Load Type を Decompress On Load にする", source);
        }
        return list[Random.Range(0, list.Length)];
    }

    private readonly Dictionary<AudioClip, AudioClip> dryClips = new Dictionary<AudioClip, AudioClip>();
    private string dryClipsSettings;

    /// <summary>
    /// 銃声の音から、もともと入っている響き(録音した場所の響き)を消した音。いちばん大きいところから Dry Hold Time はそのまま、
    /// そのあと Dry Fade Time で 60dB 小さくする。オフのときや、音のデータを読めないときは、元の音
    /// </summary>
    private AudioClip GetDryClip(AudioClip source)
    {
        if (source == null || !dryDirectSound) return source;
        string settings = $"{dryHoldTime}|{dryFadeTime}";
        if (settings != dryClipsSettings)
        {
            foreach (KeyValuePair<AudioClip, AudioClip> kv in dryClips) if (kv.Value != null && kv.Value != kv.Key) Destroy(kv.Value);
            dryClips.Clear();
            dryClipsSettings = settings;
        }
        if (dryClips.TryGetValue(source, out AudioClip dry)) return dry;

        dry = source;
        int ch = Mathf.Max(1, source.channels);
        int n = source.samples;
        var data = new float[n * ch];
        if (source.loadState != AudioDataLoadState.Loaded) source.LoadAudioData();
        if (source.GetData(data, 0))
        {
            int peakAt = 0;
            float peak = 0f;
            for (int i = 0; i < data.Length; i++)
                if (Mathf.Abs(data[i]) > peak) { peak = Mathf.Abs(data[i]); peakAt = i / ch; }
            int hold = peakAt + Mathf.RoundToInt(Mathf.Max(dryHoldTime, 0f) * source.frequency);
            float fade = Mathf.Max(dryFadeTime, 0.005f) * source.frequency;
            int len = Mathf.Min(n, hold + Mathf.CeilToInt(fade));   // 60dB 小さくなったところで切る
            var outData = new float[len * ch];
            for (int i = 0; i < len; i++)
            {
                float g = i <= hold ? 1f : Mathf.Pow(10f, -3f * (i - hold) / fade);
                for (int c = 0; c < ch; c++) outData[i * ch + c] = data[i * ch + c] * g;
            }
            dry = AudioClip.Create(source.name + "_Dry", Mathf.Max(len, 1), ch, source.frequency, false);
            dry.SetData(outData, 0);
        }
        else Debug.LogWarning($"[GunshotAcoustics] {source.name} の音のデータを読めないので、響きを消せない。音の Load Type を Decompress On Load にする", source);
        dryClips[source] = dry;
        return dry;
    }

    /// <summary>音のデータを、左右を混ぜた 1 本で読む。読めなければ null</summary>
    private static float[] ReadMono(AudioClip source, out float peak)
    {
        peak = 0f;
        int ch = Mathf.Max(1, source.channels);
        int n = source.samples;
        var data = new float[n * ch];
        if (source.loadState != AudioDataLoadState.Loaded) source.LoadAudioData();
        if (!source.GetData(data, 0)) return null;
        var mono = new float[n];
        for (int i = 0; i < n; i++)
        {
            float sum = 0f;
            for (int c = 0; c < ch; c++) sum += data[i * ch + c];
            mono[i] = sum / ch;
            peak = Mathf.Max(peak, Mathf.Abs(mono[i]));
        }
        return peak > 0f ? mono : null;
    }

    /// <summary>響きの型を作るための設定(別のスレッドへ渡すので、値を写しておく)</summary>
    private struct TailParams
    {
        public int fs;
        public bool enclosed;
        public float decay, delay, density, buildUp;
        public float pathAbsorb;   // 道のり 1m・1Hz² あたりの吸収(dB)× 音の速さ。0 なら、時間で決めたこもり方(darken)を使う
        public float lowCut;       // 下地の低い音を削る境目(Hz)。0 なら削らない
        public float early, repeatEarly, late, darken;
        public float repeat, diffusion;
        public int seed;
        public float[] irL, irR;   // 本物の響きの型(屋外。null なら作る)
        public int irFs;
    }

    private TailParams MakeTailParams(AudioClip source, int kind)
    {
        bool enclosed = kind > 0;
        float roomScale = enclosed ? RoomSizeScale[kind - 1] : 1f;
        float late = Mathf.Max(tailLowPass, 50f);
        float early = Mathf.Max(tailEarlyBrightness, late);
        var p = new TailParams
        {
            fs = source.frequency,
            enclosed = enclosed,
            decay = Mathf.Max(enclosed ? enclosedTailDecayTime * roomScale : tailDecayTime, 0.1f),   // 残響の長さは、部屋の広さにほぼ比例する
            delay = enclosed ? enclosedTailDelay * roomScale : tailDelay,                         // 最初の反射は、壁が遠いほど遅い
            density = enclosed ? enclosedTailDensity / roomScale : tailDensity,                   // 壁が近いほど、反射が密
            buildUp = enclosed ? 0f : Mathf.Max(tailBuildUpTime, 0f),
            pathAbsorb = enclosed || !tailPhysicalDarkening ? 0f
                : Mathf.Max(airAbsorption4kHz, 0.01f) / 100f / (4000f * 4000f) * Mathf.Max(tailAbsorptionScale, 1f) * Mathf.Max(speedOfSound, 1f),
            lowCut = enclosed ? 0f : Mathf.Max(tailLowCut, 0f),
            early = early,
            repeatEarly = Mathf.Clamp(tailRepeatBrightness, late, early),
            late = late,
            darken = Mathf.Max(tailDarkenTime, 0.01f),
            repeat = Mathf.Clamp01(tailRepeatAmount),
            diffusion = Mathf.Clamp01(tailDiffusion),
            seed = source.name.Length * 7919 + source.samples + kind * 32452843,
        };
        if (!enclosed && openTailImpulseResponse != null) ReadImpulseResponse(openTailImpulseResponse, ref p);
        return p;
    }

    /// <summary>
    /// 残響の音を作る(別のスレッドで動く。Unity の機能は呼ばない)。
    ///  1. 響きの型(インパルス応答)を作る(BuildImpulseResponse)
    ///  2. 銃声の頭を、響きの型に畳み込む(Convolve)。銃声の音色のまま、型のとおりに響く
    /// 残響は高い音がすぐ消えて暗いので、44.1kHz 以上の音は、半分の細かさ(サンプルレート)で計算して軽くする
    /// </summary>
    private static void BuildTailJob(TailJob job, float[] excite, TailParams p, int variant)
    {
        try
        {
            int fs = p.fs;
            float[] x = excite;
            if (fs >= 44100)
            {
                x = Decimate2(excite, fs);
                fs /= 2;
            }
            float[] hL, hR;
            if (p.irL != null)
            {
                // 本物の響きの型: 計算の細かさに合わせ直す。奇数番目の種類は左右を入れ替えて、連射で同じ響きが並ばないようにする
                hL = Resample(variant % 2 == 0 ? p.irL : p.irR, p.irFs, fs);
                hR = Resample(variant % 2 == 0 ? p.irR : p.irL, p.irFs, fs);
            }
            else BuildImpulseResponse(p, fs, variant, out hL, out hR);
            Convolve(x, hL, hR, out job.left, out job.right);
            job.fs = fs;
        }
        catch (System.Exception)
        {
            job.failed = true;
        }
        job.done = true;
    }

    /// <summary>
    /// 響きの型(左右の 2 本)を作る。2 つの層を重ねる:
    ///  A. 下地: 雑音を、残響の長さ(Decay で 60dB 小さくなる)で小さくしたもの。1 秒に何万もの細かい反射が重なった、なめらかな響き。
    ///     始めは高い音まで響き(Tail Early Brightness)、Tail Darken Time の間に、なめらかにこもっていく(Tail Low Pass)。
    ///     高い音ほど早く消え、低い音の「ゴォー」が長く残る(空気・地面・草木が高い音を吸うのと同じ)。
    ///     開けた場所は、細かい反射の粒が、始めはまばらで、時間とともに増えて(Tail Build Up Time)つながる。囲まれた場所は、すぐ密に響く
    ///  B. まばらな反射: 遠くの地形・建物からの、はっきりした反射(Tail Density 個 / 秒)。暗くして(Tail Repeat Brightness)、小さく乗せる。
    ///     後になるほど、1 つの反射を細かく分けて、ぼかす(Tail Diffusion)
    /// 2 つの層の割合は Tail Repeat Amount(響きの量の割合)で決める。左右は別の雑音なので、広がって聞こえる
    /// </summary>
    private static void BuildImpulseResponse(TailParams p, int fs, int variant, out float[] left, out float[] right)
    {
        var rng = new System.Random(p.seed + variant * 104729);
        int pre = Mathf.RoundToInt(p.delay * fs);
        int body = Mathf.RoundToInt((p.decay * 1.1f + 0.05f) * fs);
        int len = pre + body;
        left = new float[len];
        right = new float[len];

        // ---- A. 下地(なめらかな響き)----
        if (p.repeat < 0.999f)
        {
            var l = new float[len];
            var r = new float[len];
            if (p.buildUp > 0.001f)
            {
                // 屋外: 反射の粒を、時刻ごとの数(1 秒あたり)に合わせて、ばらばらの時刻に置く。左右は別々に置く
                OpenAirGrains(l, pre, body, fs, p, rng);
                OpenAirGrains(r, pre, body, fs, p, rng);
            }
            else
            {
                float attack = p.enclosed ? 0.004f : 0.03f;   // 響きが立ち上がる時間(秒)
                for (int i = 0; i < body; i++)
                {
                    float t = i / (float)fs;
                    float env = (1f - (float)System.Math.Exp(-t / attack)) * DecayEnvelope(t, p.decay);
                    l[pre + i] = ((float)rng.NextDouble() * 2f - 1f) * env;
                    r[pre + i] = ((float)rng.NextDouble() * 2f - 1f) * env;
                }
            }
            Darken(l, r, pre, p.early, p.late, p.darken, p.pathAbsorb, fs);
            if (p.lowCut > 0f) { HighPass(l, p.lowCut, fs); HighPass(r, p.lowCut, fs); }   // 屋外の下地: 木や枝は低い音を跳ね返さない
            MixByEnergy(left, right, l, r, 1f - p.repeat);
        }

        // ---- B. まばらな反射(暗く。始めはまばら、後になるほど密)----
        if (p.repeat > 0.001f)
        {
            var l = new float[len];
            var r = new float[len];
            int count = Mathf.Max(4, Mathf.RoundToInt(p.density * p.decay));
            float half = Mathf.Max(p.decay * 0.5f, 0.01f);
            for (int k = 0; k < count; k++)
            {
                float t = (float)System.Math.Pow(rng.NextDouble(), 0.7) * p.decay;   // 後の時刻ほど多い(始めはまばら)
                float amp = DecayEnvelope(t, p.decay) * (0.5f + 0.5f * (float)rng.NextDouble());
                float pan = (float)rng.NextDouble();
                // 後になるほど、1 つの反射を細かく分けてずらして重ねる(繰り返しに聞こえないように、ぼかす)
                int pieces = 1 + Mathf.RoundToInt(p.diffusion * 12f * Mathf.Clamp01(t / half));
                float spread = p.diffusion * (0.01f + 0.06f * Mathf.Clamp01(t / half));   // ずらす幅(秒)
                float pieceAmp = amp / Mathf.Sqrt(pieces);
                for (int q = 0; q < pieces; q++)
                {
                    float dt = q == 0 ? 0f : (float)rng.NextDouble() * spread;
                    int at = pre + Mathf.RoundToInt((t + dt) * fs);
                    if (at >= len) continue;
                    float a = pieceAmp * (q == 0 ? 1f : 0.4f + 0.6f * (float)rng.NextDouble()) * (rng.NextDouble() < 0.5 ? -1f : 1f);
                    l[at] += a * Mathf.Sqrt(1f - pan);
                    r[at] += a * Mathf.Sqrt(pan);
                }
            }
            Darken(l, r, pre, p.repeatEarly, p.late, p.darken, p.pathAbsorb, fs);
            MixByEnergy(left, right, l, r, p.repeat);
        }
    }

    // 屋外の残響が、すき間なく重なったときの、反射の粒の数(1 秒あたり)。これくらいで、雑音と同じなめらかさに聞こえる
    private const double OpenAirMaxGrains = 3000.0;

    /// <summary>
    /// 屋外の残響の下地: 1 つ 1 つの反射(粒)を置く。粒の数は、Build Up の時間までに、時刻の 2 乗で増える
    /// (遠くほど、反射する木や地形が多い)。粒 1 つの大きさは、すき間なく重なったときに、雑音の下地と同じ大きさになる値なので、
    /// 響きの大きさは、粒が増えるにつれて大きくなり、その後、残響の長さで小さくなっていく
    /// </summary>
    private static void OpenAirGrains(float[] h, int pre, int body, int fs, TailParams p, System.Random rng)
    {
        double build = System.Math.Max(p.buildUp, 0.001);
        double end = body / (double)fs;
        float grain = (float)System.Math.Sqrt(fs / OpenAirMaxGrains);
        double t = 0.0;
        while (true)
        {
            // 一番多いときの数で時刻を進め、その時刻の数の割合で、粒を残す(時刻で数が変わる、ばらばらの時刻)
            t += -System.Math.Log(1.0 - rng.NextDouble()) / OpenAirMaxGrains;
            if (t >= end) break;
            double u = System.Math.Min(t / build, 1.0);
            if (rng.NextDouble() >= u * u) continue;
            int at = pre + (int)(t * fs);
            if (at >= h.Length) break;
            h[at] += ((float)rng.NextDouble() * 2f - 1f) * grain * DecayEnvelope((float)t, p.decay);
        }
    }

    /// <summary>
    /// 本物の響きの型の音を読む(メインのスレッドで)。頭の直接の音(いちばん大きいところ + Impulse Skip Direct)は飛ばし、
    /// そこから 5ms かけて、なめらかに始める。読めなければ、作った響きの型を使う
    /// </summary>
    private void ReadImpulseResponse(AudioClip ir, ref TailParams p)
    {
        int ch = Mathf.Max(1, ir.channels);
        int n = ir.samples;
        var data = new float[n * ch];
        if (ir.loadState != AudioDataLoadState.Loaded) ir.LoadAudioData();
        if (!ir.GetData(data, 0))
        {
            Debug.LogWarning($"[GunshotAcoustics] 響きの型 {ir.name} を読めない。音の Load Type を Decompress On Load にする", ir);
            return;
        }
        int peakAt = 0;
        float peak = 0f;
        for (int i = 0; i < data.Length; i++)
            if (Mathf.Abs(data[i]) > peak) { peak = Mathf.Abs(data[i]); peakAt = i / ch; }
        int start = Mathf.Min(n - 1, peakAt + Mathf.RoundToInt(impulseSkipDirect * ir.frequency));
        int len = n - start;
        int ramp = Mathf.Max(1, Mathf.RoundToInt(0.005f * ir.frequency));
        p.irL = new float[len];
        p.irR = new float[len];
        for (int i = 0; i < len; i++)
        {
            float g = Mathf.Clamp01(i / (float)ramp);
            int at = (start + i) * ch;
            p.irL[i] = data[at] * g;
            p.irR[i] = data[at + (ch > 1 ? 1 : 0)] * g;
        }
        p.irFs = ir.frequency;
        p.delay = 0f;
    }

    /// <summary>サンプルレートを合わせ直す(下げるときは、先に高い音を削る。直線でつなぐ)</summary>
    private static float[] Resample(float[] x, int from, int to)
    {
        if (from == to) return (float[])x.Clone();
        if (to < from) x = LowPass(LowPass(x, to * 0.45f, from), to * 0.45f, from);
        int n = Mathf.Max(1, (int)((long)x.Length * to / from));
        var y = new float[n];
        double step = from / (double)to;
        for (int i = 0; i < n; i++)
        {
            double pos = i * step;
            int k = (int)pos;
            float f = (float)(pos - k);
            y[i] = k + 1 < x.Length ? x[k] + (x[k + 1] - x[k]) * f : x[System.Math.Min(k, x.Length - 1)];
        }
        return y;
    }

    /// <summary>残響の大きさの減り方(Decay で 60dB 小さくなる)</summary>
    private static float DecayEnvelope(float t, float decay)
    {
        return (float)System.Math.Pow(10.0, -3.0 * t / System.Math.Max(decay, 0.1f));
    }

    /// <summary>
    /// 時間とともに、なめらかにこもらせる。一次のローパスを 2 回(急な削り方)。高い音を削る境目は:
    ///  ・pathAbsorb > 0(屋外): 本物の空気と同じ。直接の音より、音の速さ × 時間だけ長い道のりを通った分、3dB 小さくなる周波数(early より上にはしない)。
    ///    吸収は周波数の 2 乗 × 道のりなので、境目は 1/√時間 で下がる(始めは速く、後になるほどゆるやかにこもる)
    ///  ・それ以外: start から darken 秒かけて、early Hz から late Hz へ、等比で下げる
    /// </summary>
    private static void Darken(float[] l, float[] r, int start, float early, float late, float darken, float pathAbsorb, int fs)
    {
        // 一次を 2 回通すと、境目で 6dB 下がるので、2 回合わせて 3dB 下がる周波数が境目になるように、1 回分の境目を上げる
        const double TwoPoleWiden = 1.556;
        float l1 = 0f, l2 = 0f, r1 = 0f, r2 = 0f, a = 1f;
        for (int i = start; i < l.Length; i++)
        {
            if (((i - start) & 31) == 0)   // 境目の周波数は、32 サンプルごとに計算し直す
            {
                double cutoff;
                if (pathAbsorb > 0f)
                {
                    double t = System.Math.Max(i / (double)fs, 1e-3);   // 直接の音からの遅れ(響き始めるまでの間も含む)
                    cutoff = System.Math.Min(early, System.Math.Sqrt(3.0 / (pathAbsorb * t)) * TwoPoleWiden);
                    cutoff = System.Math.Max(cutoff, 80.0);
                }
                else
                {
                    float u = Mathf.Clamp01((i - start) / (float)fs / darken);
                    cutoff = early * System.Math.Pow(late / early, u);
                }
                a = 1f - (float)System.Math.Exp(-2.0 * System.Math.PI * cutoff / fs);
            }
            l1 += a * (l[i] - l1); l2 += a * (l1 - l2); l[i] = l2;
            r1 += a * (r[i] - r1); r2 += a * (r1 - r2); r[i] = r2;
        }
    }

    /// <summary>サンプルレートを半分にする(先に、高い音を削っておく)</summary>
    private static float[] Decimate2(float[] x, int fs)
    {
        float[] smooth = LowPass(LowPass(x, fs * 0.2f, fs), fs * 0.2f, fs);
        var y = new float[(x.Length + 1) / 2];
        for (int i = 0; i < y.Length; i++) y[i] = smooth[i * 2];
        return y;
    }

    /// <summary>
    /// 畳み込み: x を、左右の響きの型(hL, hR)に通す。FFT で計算する(長い型でも速い)。
    /// 左右の型を、複素数の実部・虚部にまとめて、1 回で両方を計算する
    /// </summary>
    private static void Convolve(float[] x, float[] hL, float[] hR, out float[] left, out float[] right)
    {
        int n = x.Length + hL.Length - 1;
        int size = 1;
        while (size < n) size <<= 1;
        var xr = new double[size];
        var xi = new double[size];
        var hr = new double[size];
        var hi = new double[size];
        for (int i = 0; i < x.Length; i++) xr[i] = x[i];
        for (int i = 0; i < hL.Length; i++) { hr[i] = hL[i]; hi[i] = hR[i]; }
        Fft(xr, xi, false);
        Fft(hr, hi, false);
        for (int i = 0; i < size; i++)
        {
            double re = xr[i] * hr[i] - xi[i] * hi[i];
            double im = xr[i] * hi[i] + xi[i] * hr[i];
            xr[i] = re;
            xi[i] = im;
        }
        Fft(xr, xi, true);
        left = new float[n];
        right = new float[n];
        for (int i = 0; i < n; i++)
        {
            left[i] = (float)xr[i];    // x と hL の畳み込み
            right[i] = (float)xi[i];   // x と hR の畳み込み
        }
    }

    /// <summary>高速フーリエ変換(長さは 2 のべき乗)。inverse = 逆変換(長さで割る)</summary>
    private static void Fft(double[] re, double[] im, bool inverse)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = 2.0 * System.Math.PI / len * (inverse ? 1.0 : -1.0);
            double wr = System.Math.Cos(angle), wi = System.Math.Sin(angle);
            int half = len >> 1;
            for (int i = 0; i < n; i += len)
            {
                double cr = 1.0, ci = 0.0;
                for (int k = 0; k < half; k++)
                {
                    int a = i + k, b = a + half;
                    double tr = re[b] * cr - im[b] * ci;
                    double ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                    double next = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = next;
                }
            }
        }
        if (!inverse) return;
        for (int i = 0; i < n; i++)
        {
            re[i] /= n;
            im[i] /= n;
        }
    }

    /// <summary>層(l, r)を、響きの量(エネルギー)が share の割合になるようにそろえて、足す</summary>
    private static void MixByEnergy(float[] left, float[] right, float[] l, float[] r, float share)
    {
        double sum = 0;
        for (int i = 0; i < l.Length; i++) sum += l[i] * l[i] + r[i] * r[i];
        if (sum <= 0) return;
        float gain = Mathf.Sqrt(share) / (float)System.Math.Sqrt(sum / l.Length);
        for (int i = 0; i < l.Length; i++)
        {
            left[i] += l[i] * gain;
            right[i] += r[i] * gain;
        }
    }

    /// <summary>音の頭の length サンプルだけを切り出す(終わりの 4 割で、なめらかに 0 へ)</summary>
    private static float[] Head(float[] x, int length)
    {
        int n = Mathf.Clamp(length, 1, x.Length);
        var y = new float[n];
        int fadeStart = Mathf.RoundToInt(n * 0.6f);
        for (int i = 0; i < n; i++)
            y[i] = x[i] * (i < fadeStart ? 1f : 1f - (float)(i - fadeStart) / Mathf.Max(n - fadeStart, 1));
        return y;
    }

    private AudioClip BuildEcho(AudioClip source, int variant)
    {
        float[] raw = ReadMono(source, out float inPeak);
        if (raw == null) return null;
        int fs = source.frequency;
        // 反射で失われる高い音を、しっかり削る(一次のローパスを 2 回 = 急な削り方)
        float[] input = LowPass(LowPass(raw, echoLowPass, fs), echoLowPass, fs);
        float lowPeak = 0f;
        foreach (float v in input) lowPeak = Mathf.Max(lowPeak, Mathf.Abs(v));
        if (lowPeak <= 0f) return null;
        inPeak = lowPeak;   // 大きさは、削ったあとの山にそろえる(削った分、音は小さく・低くなる)
        int n = input.Length;
        int smear = Mathf.RoundToInt(Mathf.Max(echoSmear, 0.005f) * fs);
        int len = n + smear;
        var left = new float[len];
        var right = new float[len];

        // 最初の反射(一番大きい)のあとに、少しずつずれた小さな反射が続く
        var rng = new System.Random(source.samples * 31 + variant * 7907);
        int count = Mathf.Max(1, echoSmearCount);
        for (int k = 0; k < count; k++)
        {
            float t = k == 0 ? 0f : (float)rng.NextDouble();
            int offset = Mathf.RoundToInt(t * smear);
            float amp = (k == 0 ? 1f : 0.6f * (1f - t) + 0.1f) * (k == 0 ? 1f : 0.5f + 0.5f * (float)rng.NextDouble());
            const float pan = 0.5f;   // 左右は同じ(こだまの向きは、3D の位置だけで決める。左右をばらつかせると、向きと別に揺れて不自然)
            AddShifted(input, left, right, offset, amp * Mathf.Sqrt(1f - pan), amp * Mathf.Sqrt(pan));
        }
        return Finish(source.name + "_Echo" + variant, left, right, inPeak, 0.7f, fs);
    }

    private static void AddShifted(float[] src, float[] left, float[] right, int offset, float l, float r)
    {
        int n = src.Length, len = left.Length;
        for (int i = 0; i < n && offset + i < len; i++)
        {
            float v = src[i];
            left[offset + i] += v * l;
            right[offset + i] += v * r;
        }
    }

    /// <summary>山の大きさを targetPeak にそろえ、fadeFrom(全体に対する割合)から先を、なめらかに 0 にして、音にする</summary>
    private static AudioClip Finish(string name, float[] left, float[] right, float targetPeak, float fadeFrom, int fs)
    {
        int len = left.Length;
        float outPeak = 0f;
        for (int i = 0; i < len; i++) outPeak = Mathf.Max(outPeak, Mathf.Abs(left[i]), Mathf.Abs(right[i]));
        float gain = outPeak > 0f ? targetPeak / outPeak : 0f;
        int fadeStart = Mathf.RoundToInt(len * fadeFrom);
        var stereo = new float[len * 2];
        for (int i = 0; i < len; i++)
        {
            float fade = i < fadeStart ? 1f : 1f - (float)(i - fadeStart) / Mathf.Max(len - fadeStart, 1);
            stereo[i * 2] = left[i] * gain * fade;
            stereo[i * 2 + 1] = right[i] * gain * fade;
        }
        AudioClip clip = AudioClip.Create(name, len, 2, fs, false);
        clip.SetData(stereo, 0);
        return clip;
    }

    /// <summary>低い音を削る(一次。その場で書き換える)</summary>
    private static void HighPass(float[] x, float cutoff, int fs)
    {
        float a = 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / fs);
        float s = 0f;
        for (int i = 0; i < x.Length; i++)
        {
            s += a * (x[i] - s);
            x[i] -= s;
        }
    }

    /// <summary>高い音を削る(一次のローパス。cutoff = 境目の周波数 Hz)</summary>
    private static float[] LowPass(float[] x, float cutoff, int fs)
    {
        var y = new float[x.Length];
        float a = 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / fs);
        float s = 0f;
        for (int i = 0; i < x.Length; i++)
        {
            s += a * (x[i] - s);
            y[i] = s;
        }
        return y;
    }
}
