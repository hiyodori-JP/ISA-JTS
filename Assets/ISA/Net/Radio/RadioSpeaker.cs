using System.Collections.Generic;
using ISA.Core;
using UnityEngine;

namespace ISA.Net
{
    /// <summary>
    /// 受信した声を無線らしく鳴らす。2 台の無線機を左右に振り分けられる。
    /// 300〜3000Hz に絞る・ひずみ・受信が悪いほど雑音と途切れ・送信が終わったときのスケルチの「ザッ」・2 人同時に話すとうなり。
    /// </summary>
    public class RadioSpeaker : MonoBehaviour
    {
        public const int RATE = RadioMic.RATE;
        public const int RADIOS = 2;

        static RadioSpeaker instance;
        public static RadioSpeaker Instance
        {
            get
            {
                if (instance == null)
                {
                    var go = new GameObject("Radio Speaker");
                    DontDestroyOnLoad(go);
                    instance = go.AddComponent<RadioSpeaker>();
                }
                return instance;
            }
        }

        public static RadioSpeaker Existing => instance;
        public static RadioMic Mic { get; } = new RadioMic();

        public static float Volume(int radio) => PlayerPrefs.GetFloat("ISA.Radio.Vol" + radio, 1f);
        public static void SetVolume(int radio, float v) => PlayerPrefs.SetFloat("ISA.Radio.Vol" + radio, v);
        /// <summary>-1 左 〜 1 右</summary>
        public static float Pan(int radio) => PlayerPrefs.GetFloat("ISA.Radio.Pan" + radio, radio == 0 ? -0.5f : 0.5f);
        public static void SetPan(int radio, float v) => PlayerPrefs.SetFloat("ISA.Radio.Pan" + radio, v);
        public static bool Effects
        {
            get => PlayerPrefs.GetInt("ISA.Radio.Fx", 1) == 1;
            set => PlayerPrefs.SetInt("ISA.Radio.Fx", value ? 1 : 0);
        }

        /// <summary>設定画面の「自分の声を聞く」。マイク → 符号化 → この受信の良さで鳴らす</summary>
        public bool LoopTest;
        public float LoopQuality = 1f;

        class Talk
        {
            public readonly Queue<float[]> frames = new Queue<float[]>();
            public float[] cur;
            public int pos, idle;
            public ushort seq;
            public bool started, ended;
            public float quality, fade = 1f, walk;
        }

        class Radio
        {
            public readonly Dictionary<int, Talk> talks = new Dictionary<int, Talk>();
            public float volume = 1f, l = 0.7f, r = 0.7f;
            public int tail;                  // スケルチの残り(サンプル)
            public float tailLevel;
            public float hp, hpx, lp1, lp2, het;
            public int lastTalker = -1;
            public float lastQuality;
            public bool active;
        }

        readonly Radio[] radios = { new Radio(), new Radio() };
        readonly object gate = new object();
        readonly System.Random rng = new System.Random();
        float voice = 1f;
        bool fx = true;
        AudioSource source;
        ushort loopSeq;

        void Awake()
        {
            var clip = AudioClip.Create("Radio", RATE, 2, RATE, true, Read);
            source = gameObject.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.spatialBlend = 0f;
            source.bypassReverbZones = true;
            source.priority = 0;
            source.Play();
        }

        /// <summary>鳴らさずに Render で取り出す(テスト用)</summary>
        public void Offline() { if (source != null) source.Stop(); }

        void Update()
        {
            float v = SoundVolume.Get("Voice");
            bool f = Effects;
            lock (gate)
            {
                voice = v;
                fx = f;
                for (int i = 0; i < RADIOS; i++)
                {
                    float p = Mathf.Clamp(Pan(i), -1f, 1f) * 0.5f + 0.5f;
                    radios[i].volume = Volume(i);
                    radios[i].l = Mathf.Cos(p * Mathf.PI * 0.5f);
                    radios[i].r = Mathf.Sin(p * Mathf.PI * 0.5f);
                }
            }
            if (LoopTest)
            {
                if (!Mic.Running) Mic.Start();
                Mic.Pull();
                byte[] frame;
                while ((frame = Mic.NextFrame()) != null) Push(0, -1, loopSeq++, false, LoopQuality, frame);
            }
        }

        /// <summary>受信した 1 フレーム(ADPCM)</summary>
        public void Push(int radio, int talker, ushort seq, bool end, float quality, byte[] adpcm)
        {
            float[] pcm = null;
            if (adpcm != null && adpcm.Length > 3)
            {
                pcm = new float[(adpcm.Length - 3) * 2];
                ImaAdpcm.Decode(adpcm, pcm);
            }
            lock (gate)
            {
                Radio r = radios[radio];
                if (!r.talks.TryGetValue(talker, out Talk t) || t.ended && t.frames.Count == 0 && t.cur == null)
                {
                    t = new Talk { seq = (ushort)(seq - 1) };
                    r.talks[talker] = t;
                }
                if ((short)(seq - t.seq) <= 0) return;   // 古い・重複
                t.seq = seq;
                t.quality = quality;
                t.idle = 0;
                if (pcm != null) t.frames.Enqueue(pcm);
                while (t.frames.Count > 10) t.frames.Dequeue();   // 遅れすぎたら捨てる
                if (end) t.ended = true;
                r.lastTalker = talker;
                r.lastQuality = quality;
            }
        }

        /// <summary>HUD 用: いま鳴っているか、誰か、受信の良さ</summary>
        public bool Receiving(int radio, out int talker, out float quality)
        {
            lock (gate)
            {
                Radio r = radios[radio];
                talker = r.lastTalker;
                quality = r.lastQuality;
                return r.active;
            }
        }

        public void Clear()
        {
            lock (gate) foreach (Radio r in radios) { r.talks.Clear(); r.tail = 0; r.active = false; }
        }

        float Noise() => (float)(rng.NextDouble() * 2.0 - 1.0);

        void Read(float[] data)
        {
            lock (gate) Render(data, 2);
        }

        /// <summary>RATE で左右交互(channels = 2)、または 1 チャンネルに書く</summary>
        public void Render(float[] data, int channels)
        {
            int n = data.Length / channels;
            System.Array.Clear(data, 0, data.Length);
            for (int ri = 0; ri < RADIOS; ri++)
            {
                Radio r = radios[ri];
                bool any = r.talks.Count > 0 || r.tail > 0;
                r.active = r.talks.Count > 0;
                if (!any) continue;
                float hpA = Mathf.Exp(-2f * Mathf.PI * 300f / RATE);
                float lpA = Mathf.Exp(-2f * Mathf.PI * 2800f / RATE);
                for (int i = 0; i < n; i++)
                {
                    float sig = 0f, noise = 0f;
                    int speaking = 0;
                    List<int> done = null;
                    foreach (var kv in r.talks)
                    {
                        Talk t = kv.Value;
                        if (!t.started && (t.frames.Count >= 3 || t.ended)) t.started = true;   // 120ms ためてから鳴らす
                        if (!t.started) continue;
                        speaking++;
                        float q = t.quality;
                        if (t.cur == null || t.pos >= t.cur.Length)
                        {
                            t.cur = t.frames.Count > 0 ? t.frames.Dequeue() : null;
                            t.pos = 0;
                        }
                        float s = 0f;
                        if (t.cur != null) { s = t.cur[t.pos++]; t.idle = 0; }
                        else if (++t.idle > RATE / 2) t.ended = true;   // 終わりが届かなかった
                        if (fx)
                        {
                            // 受信が悪いと途切れる(ゆっくり変わる揺らぎ)
                            t.walk = Mathf.Clamp(t.walk + Noise() * 0.004f, -1f, 1f) * 0.9995f;
                            float drop = q < 0.6f ? Mathf.Clamp01((t.walk + 1f) * 0.5f - q * 1.4f) : 0f;
                            t.fade += ((drop > 0.25f ? 0.1f : 1f) - t.fade) * 0.004f;
                            s *= t.fade * (0.6f + 0.4f * q);
                            float nq = 1f - q;
                            noise += Noise() * (0.015f + 0.3f * nq * nq);
                        }
                        sig += s;
                        if (t.ended && t.frames.Count == 0 && t.cur == null)
                        {
                            (done ??= new List<int>()).Add(kv.Key);
                            if (fx) { r.tail = (int)(RATE * 0.14f); r.tailLevel = 0.18f + 0.15f * (1f - q); }
                        }
                    }
                    if (done != null) foreach (int k in done) r.talks.Remove(k);
                    if (fx)
                    {
                        if (speaking >= 2) { r.het += 2f * Mathf.PI * 1150f / RATE; sig += Mathf.Sin(r.het) * 0.08f; }   // 同時送信のうなり
                        if (r.tail > 0) { noise += Noise() * r.tailLevel * Mathf.Min(1f, r.tail / (RATE * 0.03f)); r.tail--; }
                        float x = sig + noise;
                        // 300Hz の高域通過、2800Hz の低域通過 2 段、少しひずませる
                        float y = hpA * (r.hp + x - r.hpx);
                        r.hpx = x; r.hp = y;
                        r.lp1 = y * (1 - lpA) + r.lp1 * lpA;
                        r.lp2 = r.lp1 * (1 - lpA) + r.lp2 * lpA;
                        float o = r.lp2 * 2.2f;
                        sig = o / (1f + Mathf.Abs(o)) * 0.9f;
                    }
                    float v = sig * r.volume * voice;
                    if (channels == 2) { data[i * 2] += v * r.l; data[i * 2 + 1] += v * r.r; }
                    else data[i] += v;
                }
            }
        }
    }
}
