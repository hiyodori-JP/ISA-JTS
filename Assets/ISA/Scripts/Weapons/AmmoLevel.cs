using UnityEngine;

/// <summary>
/// 弾薬のレベル(1 = いちばん弱い 〜 10 = いちばん強い)。強さの値は、弾薬データ(ISA/Data/AmmoData)で決める。
///
///  レベル  重さ   目安の弾(初めの値)
///   1     0.25  .22LR などの小さな拳銃弾
///   2     0.45  .380 ACP・.32 ACP などの弱い拳銃弾
///   3     0.6   9mm・.45 ACP・5.7mm などの拳銃弾・PDW 弾
///   4     0.85  5.45×39mm などの小口径ライフル弾
///   5     1.0   5.56×45mm(M4・M16)
///   6     1.2   7.62×39mm(AK-47)
///   7     1.6   7.62×51mm・7.62×54mmR などのフルサイズのライフル弾
///   8     2.6   .300 Win Mag・.338 Lapua などの狙撃用マグナム弾
///   9     6.0   .50 BMG(12.7×99mm)
///  10     9.0   14.5mm などの対物ライフル・機関砲弾
/// </summary>
public static class AmmoLevel
{
    public const int Min = 1;
    public const int Max = 10;

    /// <summary>そのレベルの、傷の重さ(5.56mm の胴体 = 1)</summary>
    public static float Severity(int level) => AmmoDef.Find().Severity(level);

    /// <summary>そのレベルの、目安の弾</summary>
    public static string Example(int level) => AmmoDef.Find().Example(level);

    /// <summary>貫通しなかったとき、体へ伝わる重さの割合</summary>
    public static float BluntTransfer => AmmoDef.Find().bluntTransfer;
}
