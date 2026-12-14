using System;

/// <summary>
/// 「まとめて調整」のつまみに入れる項目の印。同じグループ・同じつまみの項目は、データアセットのインスペクターの
/// 「まとめて調整」で、倍率をかけて、一緒に増減できる(例: グループ「反動」のつまみ「強さ」に、反動の項目を全部入れる)。
/// 1 つの項目を、複数のつまみに入れてもよい。値の持ち方・動きは何も変わらない(押したときに、値が倍率で書き換わるだけ)。
/// 表示は、SectionedDefEditor(Editor フォルダ)が行う。
/// </summary>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = true)]
public class KnobAttribute : Attribute
{
    public readonly string group, knob;
    public KnobAttribute(string group, string knob) { this.group = group; this.knob = knob; }
}
