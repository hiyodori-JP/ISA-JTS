using System;

/// <summary>
/// データアセットの「かんたん」表示に出す項目の印。普段、触る項目だけに付ける。
/// 付けていない項目は、「くわしい」表示だけに出る(値や動きは、何も変わらない。見せ方だけ)。
/// 表示は、SectionedDefEditor(Editor フォルダ)が行う。
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public class BasicAttribute : Attribute { }
