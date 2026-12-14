using System.Collections.Generic;
using UnityEngine;

namespace ISA.Net
{
    /// <summary>
    /// マイクを 8kHz にして取り出す。送信のときは 40ms(320 サンプル)ずつ、音量をそろえて ADPCM にする
    /// </summary>
    public class RadioMic
    {
        public const int RATE = 8000, FRAME = 320;

        public static string Device
        {
            get => PlayerPrefs.GetString("ISA.Radio.Mic", "");
            set { PlayerPrefs.SetString("ISA.Radio.Mic", value ?? ""); PlayerPrefs.Save(); }
        }
        public static float Gain
        {
            get => PlayerPrefs.GetFloat("ISA.Radio.Gain", 1f);
            set { PlayerPrefs.SetFloat("ISA.Radio.Gain", value); }
        }
        /// <summary>音量を自動でそろえる</summary>
        public static bool Agc
        {
            get => PlayerPrefs.GetInt("ISA.Radio.Agc", 1) == 1;
            set { PlayerPrefs.SetInt("ISA.Radio.Agc", value ? 1 : 0); }
        }

        /// <summary>テスト用: マイクの代わり(8kHz のサンプルを n 個返す)</summary>
        public static System.Func<int, float[]> TestSource;

        AudioClip clip;
        string device;
        int rate, read;
        float[] chunk = new float[0];
        double phase;
        float lp1, lp2;
        public readonly List<float> Pending = new List<float>();
        public float Level { get; private set; }
        public string Error { get; private set; } = "";
        public bool Running => TestSource != null || clip != null;

        // 送信の音量そろえ
        float agcGain = 2f;
        ImaAdpcm.State state;

        public bool Start()
        {
            if (TestSource != null) return true;
            if (clip != null) return true;
            if (Microphone.devices.Length == 0) { Error = "マイクがありません"; return false; }
            device = System.Array.IndexOf(Microphone.devices, Device) >= 0 ? Device : null;
            Microphone.GetDeviceCaps(device, out int min, out int max);
            rate = min == 0 && max == 0 ? 16000 : Mathf.Clamp(16000, min, max);
            clip = Microphone.Start(device, true, 1, rate);
            if (clip == null) { Error = "マイクを開けません"; return false; }
            read = Microphone.GetPosition(device);
            Error = "";
            return true;
        }

        public void Stop()
        {
            if (clip != null) Microphone.End(device);
            clip = null;
            Pending.Clear();
        }

        /// <summary>届いた分を Pending(8kHz)に足す</summary>
        public void Pull()
        {
            if (TestSource != null)
            {
                int want = Mathf.Max(0, Mathf.RoundToInt(Time.unscaledDeltaTime * RATE));
                float[] s = TestSource(want);
                Pending.AddRange(s);
                Meter(s, s.Length);
                return;
            }
            if (clip == null) return;
            int pos = Microphone.GetPosition(device);
            int n = pos - read;
            if (n < 0) n += clip.samples;
            if (n <= 0) return;
            if (chunk.Length < n) chunk = new float[n];
            clip.GetData(chunk, read);   // 1 周すると先頭に戻って読む
            read = pos;
            float g = Gain;
            double step = (double)rate / RATE;
            // 3.4kHz より上を落としてから間引く
            float a = Mathf.Exp(-2f * Mathf.PI * 3400f / rate);
            int start = Pending.Count;
            for (int i = 0; i < n; i++)
            {
                lp1 = chunk[i] * g * (1 - a) + lp1 * a;
                lp2 = lp1 * (1 - a) + lp2 * a;
                phase += 1.0;
                if (phase >= step) { phase -= step; Pending.Add(lp2); }
            }
            Meter(Pending, start);
            if (Pending.Count > RATE * 2) Pending.RemoveRange(0, Pending.Count - RATE);   // 送っていない間にたまりすぎない
        }

        void Meter(IList<float> s, int from)
        {
            float peak = 0f;
            for (int i = from; i < s.Count; i++) peak = Mathf.Max(peak, Mathf.Abs(s[i]));
            Level = Mathf.Max(peak, Level * 0.85f);
        }

        public void Restart() { state = default; agcGain = 2f; }

        /// <summary>40ms 分たまっていれば 1 つ作る</summary>
        public byte[] NextFrame(bool flush = false)
        {
            if (Pending.Count < FRAME && !(flush && Pending.Count > 0)) return null;
            var pcm = new short[FRAME];
            int n = Mathf.Min(FRAME, Pending.Count);
            float sum = 0f;
            for (int i = 0; i < n; i++) sum += Pending[i] * Pending[i];
            float rms = Mathf.Sqrt(sum / FRAME);
            if (Agc && rms > 0.003f) agcGain = Mathf.Lerp(agcGain, Mathf.Clamp(0.16f / rms, 0.5f, 10f), rms * agcGain > 0.16f ? 0.6f : 0.08f);
            float g = Agc ? agcGain : 1f;
            for (int i = 0; i < n; i++)
            {
                float v = Pending[i] * g;
                v = v / (1f + Mathf.Abs(v) * 0.6f) * 1.6f;   // 割れないように丸める
                pcm[i] = (short)Mathf.Clamp(v * 32767f, -32768f, 32767f);
            }
            Pending.RemoveRange(0, n);
            return ImaAdpcm.Encode(pcm, FRAME, ref state);
        }
    }
}
