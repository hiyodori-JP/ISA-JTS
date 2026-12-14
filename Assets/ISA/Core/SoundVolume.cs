using UnityEngine;

namespace ISA.Core
{
    /// <summary>プレイヤーが決める音量(設定画面)。全体は AudioListener.volume、種類ごとは各音のコードが掛ける</summary>
    public static class SoundVolume
    {
        public static readonly (string id, string label)[] Kinds =
        {
            ("Master", "全体"),
            ("Aircraft", "航空機(エンジン・風・警報)"),
            ("Guns", "銃声・砲声"),
            ("Impacts", "着弾・爆発"),
            ("Footsteps", "足音"),
            ("Foley", "装備の音"),
            ("Player", "自分の体(呼吸など)"),
            ("Ambient", "環境音"),
            ("Voice", "無線・ボイス"),
        };

        static readonly System.Collections.Generic.Dictionary<string, float> cache = new System.Collections.Generic.Dictionary<string, float>();

        public static float Get(string id)
        {
            if (!cache.TryGetValue(id, out float v)) cache[id] = v = PlayerPrefs.GetFloat("ISA.Volume." + id, 1f);
            return v;
        }

        public static void Set(string id, float v)
        {
            v = Mathf.Clamp01(v);
            cache[id] = v;
            PlayerPrefs.SetFloat("ISA.Volume." + id, v);
            if (id == "Master") Apply();
        }

        public static bool MuteInBackground
        {
            get => PlayerPrefs.GetInt("ISA.Volume.MuteBg", 1) == 1;
            set { PlayerPrefs.SetInt("ISA.Volume.MuteBg", value ? 1 : 0); Apply(); }
        }

        public static void Save() => PlayerPrefs.Save();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            Application.focusChanged -= Focus;
            Application.focusChanged += Focus;
            Apply();
        }

        static bool focused = true;
        static void Focus(bool on) { focused = on; Apply(); }

        public static void Apply() => AudioListener.volume = Get("Master") * (focused || !MuteInBackground || Application.isBatchMode ? 1f : 0f);
    }
}
