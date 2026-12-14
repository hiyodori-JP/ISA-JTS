using UnityEngine;

/// <summary>
/// インスペクターでの「表示の単位」だけを変える。保存される値は変わらない(m のまま保存し、cm や mm で表示・入力する)。
/// 例: [Unit(100f, "cm")] public float swayAmount = 0.01f;  → インスペクターでは「1 cm」と表示され、
///     1.5 と入力すると 0.015 が保存される。
/// float / Vector2 / Vector3 に使える。値を書き換えるのは、インスペクターで入力したときだけ。
/// </summary>
public class UnitAttribute : PropertyAttribute
{
    /// <summary>保存値 × scale = 表示値</summary>
    public readonly float scale;
    public readonly string unit;

    public UnitAttribute(float scale, string unit)
    {
        this.scale = scale;
        this.unit = unit;
    }

    // よく使う単位
    public const float Cm = 100f;     // m → cm
    public const float Mm = 1000f;    // m → mm
    public const float Ms = 1000f;    // 秒 → ミリ秒
}
