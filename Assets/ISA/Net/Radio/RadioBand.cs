using System.Globalization;
using UnityEngine;

namespace ISA.Net
{
    /// <summary>無線機の種類。乗っている間は機上無線、降りたら携帯無線機</summary>
    public enum RadioKind : byte { Handheld, Aircraft }

    /// <summary>周波数(kHz の整数)、プリセット、帯域</summary>
    public static class RadioBand
    {
        public const int STEP = 25;                     // 25 kHz 刻み
        public const int UHF_LOW = 225000, UHF_HIGH = 399975;
        public const int VHF_LOW = 30000, VHF_HIGH = 173975;
        public const int HAND_LOW = 30000, HAND_HIGH = 511975;

        /// <summary>UHF プリセット n(1〜20) = 251.000〜270.000</summary>
        public static int Uhf(int preset) => 250000 + Mathf.Clamp(preset, 1, 20) * 1000;
        /// <summary>VHF プリセット n(1〜20) = 130.250〜135.000</summary>
        public static int Vhf(int preset) => 130000 + Mathf.Clamp(preset, 1, 20) * 250;

        public static int TeamChannel(byte team) => Uhf(team == 2 ? 2 : 1);
        public static int Common => Uhf(3);

        public static string Name(int khz)
        {
            if (khz == Uhf(1)) return "青 共通";
            if (khz == Uhf(2)) return "赤 共通";
            if (khz == Uhf(3)) return "全体";
            for (int i = 4; i <= 20; i++) if (khz == Uhf(i)) return "UHF " + i;
            for (int i = 1; i <= 20; i++) if (khz == Vhf(i)) return "VHF " + i;
            return "";
        }

        public static string Format(int khz) => $"{khz / 1000}.{khz % 1000:000}";

        /// <summary>"251"、"251.5"、"251.025" を kHz に。25 kHz に丸める</summary>
        public static bool TryParse(string text, out int khz)
        {
            khz = 0;
            if (!double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz)) return false;
            khz = (int)System.Math.Round(mhz * 1000.0 / STEP) * STEP;
            return khz >= HAND_LOW && khz <= HAND_HIGH;
        }

        /// <summary>その無線機で出せる周波数か。機上は 1 番が UHF、2 番が VHF(88〜108 MHz の放送帯は除く)</summary>
        public static bool Allowed(RadioKind kind, int index, int khz)
        {
            if (khz % STEP != 0) return false;
            if (kind == RadioKind.Handheld) return khz >= HAND_LOW && khz <= HAND_HIGH;
            if (index == 0) return khz >= UHF_LOW && khz <= UHF_HIGH;
            return khz >= VHF_LOW && khz <= VHF_HIGH && (khz < 88000 || khz >= 108000);
        }

        public static string Label(RadioKind kind, int index) => kind == RadioKind.Aircraft ? (index == 0 ? "UHF" : "VHF") : $"携帯 {index + 1}";

        /// <summary>低い VHF(FM)は山の陰にも少し回り込む</summary>
        public static bool LowBand(int khz) => khz < 88000;
    }
}
