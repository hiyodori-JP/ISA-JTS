using System;
using UnityEngine;

/// <summary>
/// 弾薬の設定(データアセット: ISA/Data/AmmoData)。弾が体に、どれだけ強く当たるかを決める。
/// 弾薬のレベル(1 = いちばん弱い 〜 10 = いちばん強い。武器データの Ammo Level)ごとの「傷の重さ」(5.56mm の胴体 = 1)。
/// 体(体のデータ)は、その重さで、失血・出血・骨折・よろめき・気絶・胸の致命的な損傷を決める。部位の倍率(HitZone)も掛ける。
/// 即死は、どのレベルでも頭だけ。再生中に書き換えると、次に撃った弾から効く。
/// </summary>
[CreateAssetMenu(menuName = "FPS/Ammo Data", fileName = "AmmoData")]
public class AmmoDef : ScriptableObject
{
    [Serializable]
    public struct Level
    {
        [Tooltip("目安の弾(表示用)")]
        public string example;
        [Tooltip("傷の重さ(5.56mm の胴体 = 1)。失血は 2 乗で増える")]
        [Min(0f)] public float severity;

        public Level(string example, float severity) { this.example = example; this.severity = severity; }
    }

    [Header("=== レベルごとの強さ(上から 1〜10)===")]
    public Level[] levels =
    {
        new Level(".22LR などの小さな拳銃弾", 0.25f),
        new Level(".380 ACP などの弱い拳銃弾", 0.45f),
        new Level("9mm・.45 ACP・5.7mm", 0.6f),
        new Level("5.45×39mm", 0.85f),
        new Level("5.56×45mm", 1.0f),
        new Level("7.62×39mm", 1.2f),
        new Level("7.62×51mm・7.62×54mmR", 1.6f),
        new Level(".300 Win Mag・.338 Lapua", 2.6f),
        new Level(".50 BMG", 6.0f),
        new Level("14.5mm などの対物弾", 9.0f),
    };

    [Header("=== 貫通しなかった弾 ===")]
    [Tooltip("貫通しなかったとき、体へ伝わる重さの割合(防具がエネルギーを受け止める)")]
    [Range(0f, 1f)] public float bluntTransfer = 0.25f;

    /// <summary>そのレベルの、傷の重さ</summary>
    public float Severity(int level) => levels == null || levels.Length == 0 ? 1f : levels[Mathf.Clamp(level, 1, levels.Length) - 1].severity;

    /// <summary>そのレベルの、目安の弾</summary>
    public string Example(int level) => levels == null || levels.Length == 0 ? "" : levels[Mathf.Clamp(level, 1, levels.Length) - 1].example;

    /// <summary>プロジェクトの弾薬データ(ISA/Data)。無ければ、初めの値の仮のデータ(警告を出す)</summary>
    public static AmmoDef Find() => DataAssets.Find<AmmoDef>("弾薬データ(AmmoData)");
}
