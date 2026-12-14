using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 項目の多いデータアセット(武器・プレイヤー・ボットなど)の、調整しやすいインスペクター。
///   ・かんたん / くわしい: [Basic] を付けた項目(普段触るもの)だけを出す「かんたん」と、全部を出す「くわしい」の切り替え
///     ([Basic] が 1 つも無いデータは、「くわしい」だけ)
///   ・説明: 各項目の下に、何の調整かの説明(ツールチップ)を、いつも出す(「かんたん」は全文、「くわしい」は最初の 1 文)
///   ・検索: 名前・説明・見出しに、入れた言葉を含む項目だけを出す(「かんたん」でも、全部の項目から探す)
///   ・区分ごとの折りたたみ([Header] ごと。開いているかは覚えている)と、「この区分を初期値に戻す」(参照は残す)
/// 項目の名前・型・保存される値は、何も変わらない(見せ方だけ)。再生中に変えた値は、これまでどおり、すぐ反映される。
/// </summary>
[CustomEditor(typeof(WeaponDef), true)]
public class SectionedDefEditor : Editor
{
    private class Entry
    {
        public SerializedProperty prop;
        public bool basic;
        public string tip = "";
        public string searchText = "";
    }

    private class Section
    {
        public string title;
        public readonly List<Entry> entries = new List<Entry>();
    }

    private readonly List<Section> sections = new List<Section>();
    private string search = "";
    private GUIStyle descStyle;
    private string KeyPrefix => "SectionedDef." + target.GetType().Name + ".";

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        BuildSections();
        bool hasBasic = false;
        foreach (Section s in sections) foreach (Entry e in s.entries) if (e.basic) hasBasic = true;

        if (descStyle == null)
        {
            descStyle = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
            descStyle.normal.textColor = EditorGUIUtility.isProSkin ? new Color(0.62f, 0.62f, 0.62f) : new Color(0.38f, 0.38f, 0.38f);
        }

        // ---- かんたん / くわしい ----
        int mode = hasBasic ? SessionState.GetInt(KeyPrefix + "mode", 0) : 1;
        if (hasBasic)
        {
            int next = GUILayout.Toolbar(mode, new[] { "かんたん", "くわしい" });
            if (next != mode) { mode = next; SessionState.SetInt(KeyPrefix + "mode", mode); }
        }

        // ---- 検索・一括の開閉 ----
        EditorGUILayout.BeginHorizontal();
        search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
        if (mode == 1)
        {
            if (GUILayout.Button("すべて開く", EditorStyles.miniButtonLeft, GUILayout.Width(70))) SetAll(true);
            if (GUILayout.Button("すべて閉じる", EditorStyles.miniButtonRight, GUILayout.Width(80))) SetAll(false);
        }
        EditorGUILayout.EndHorizontal();

        bool searching = !string.IsNullOrWhiteSpace(search);
        string[] words = searching ? search.ToLowerInvariant().Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries) : null;

        if (searching) DrawSearch(words);
        else if (mode == 0) DrawBasic();
        else DrawAdvanced();

        serializedObject.ApplyModifiedProperties();
    }

    // ---- 検索: 合う項目だけを、区分の見出しの下に出す(「かんたん」でも、全部の項目から探す) ----
    private void DrawSearch(string[] words)
    {
        int shown = 0;
        foreach (Section s in sections)
        {
            var hits = new List<Entry>();
            string title = s.title.ToLowerInvariant();
            foreach (Entry e in s.entries) if (Matches(e.searchText + " " + title, words)) hits.Add(e);
            if (hits.Count == 0) continue;
            EditorGUILayout.LabelField(s.title, EditorStyles.boldLabel);
            foreach (Entry e in hits) { DrawEntry(e, false); shown++; }
        }
        if (shown == 0) EditorGUILayout.HelpBox("合う項目がありません。", MessageType.None);
    }

    // ---- かんたん: [Basic] の項目だけ。区分ごとに、いつも開いて、説明を全文で出す ----
    private void DrawBasic()
    {
        DrawKnobs();
        foreach (Section s in sections)
        {
            bool any = false;
            foreach (Entry e in s.entries) if (e.basic) { any = true; break; }
            if (!any) continue;
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField(s.title, EditorStyles.boldLabel);
            foreach (Entry e in s.entries) if (e.basic) DrawEntry(e, true);
        }
        EditorGUILayout.Space(6);
        EditorGUILayout.HelpBox("よく使う項目だけを出しています。細かい調整(揺れ・反動の細部・音・部品の動きなど)は、「くわしい」に切り替えてください。", MessageType.None);
    }

    // ---- まとめて調整: [Knob] の項目に、倍率をかけて、一緒に増減する ----
    private readonly Dictionary<string, float> knobFactors = new Dictionary<string, float>();

    private void DrawKnobs()
    {
        // グループ → つまみ → 項目名(定義の順)
        var groups = new List<(string group, List<(string knob, List<string> fields)> knobs)>();
        foreach (FieldInfo f in target.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            foreach (KnobAttribute k in f.GetCustomAttributes<KnobAttribute>())
            {
                int gi = groups.FindIndex(g => g.group == k.group);
                if (gi < 0) { groups.Add((k.group, new List<(string, List<string>)>())); gi = groups.Count - 1; }
                var knobs = groups[gi].knobs;
                int ki = knobs.FindIndex(x => x.knob == k.knob);
                if (ki < 0) { knobs.Add((k.knob, new List<string>())); ki = knobs.Count - 1; }
                knobs[ki].fields.Add(f.Name);
            }
        }
        if (groups.Count == 0) return;

        EditorGUILayout.LabelField("まとめて調整", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("つまみで倍率を決めて「かける」を押すと、関係する値が、一緒に増減します(Ctrl+Z で戻せます)。", descStyle);
        foreach (var g in groups)
        {
            EditorGUILayout.LabelField(g.group, EditorStyles.miniBoldLabel);
            foreach (var k in g.knobs)
            {
                string key = g.group + "/" + k.knob;
                knobFactors.TryGetValue(key, out float factor);
                if (factor <= 0f) factor = 1f;
                EditorGUILayout.BeginHorizontal();
                factor = EditorGUILayout.Slider(new GUIContent($"{k.knob} ({k.fields.Count})", string.Join("\n", k.fields)), factor, 0.25f, 2f);
                if (GUILayout.Button("かける", GUILayout.Width(52)) && !Mathf.Approximately(factor, 1f))
                {
                    ApplyKnob(k.fields, factor);
                    factor = 1f;
                    GUIUtility.keyboardControl = 0;
                }
                EditorGUILayout.EndHorizontal();
                knobFactors[key] = factor;
            }
        }
        EditorGUILayout.Space(6);
    }

    private void ApplyKnob(List<string> fieldNames, float factor)
    {
        foreach (string name in fieldNames)
        {
            SerializedProperty p = serializedObject.FindProperty(name);
            if (p == null) continue;
            switch (p.propertyType)
            {
                case SerializedPropertyType.Float: p.floatValue *= factor; break;
                case SerializedPropertyType.Vector2: p.vector2Value *= factor; break;
                case SerializedPropertyType.Vector3: p.vector3Value *= factor; break;
            }
        }
    }

    // ---- くわしい: 全部の項目。区分ごとの折りたたみ ----
    private void DrawAdvanced()
    {
        foreach (Section s in sections)
        {
            string key = KeyPrefix + s.title;
            bool open = SessionState.GetBool(key, false);
            bool now = EditorGUILayout.BeginFoldoutHeaderGroup(open, $"{s.title}  ({s.entries.Count})", null, menuPosition => ShowSectionMenu(menuPosition, s));
            if (now != open) SessionState.SetBool(key, now);
            if (now) foreach (Entry e in s.entries) DrawEntry(e, false);
            EditorGUILayout.EndFoldoutHeaderGroup();
        }
    }

    // 項目と、その下の説明(「かんたん」は全文、そのほかは最初の 1 文)
    private void DrawEntry(Entry e, bool fullDescription)
    {
        EditorGUILayout.PropertyField(e.prop, true);
        if (string.IsNullOrEmpty(e.tip)) return;
        string text = fullDescription ? e.tip : FirstSentence(e.tip);
        EditorGUILayout.LabelField(text, descStyle);
    }

    private static string FirstSentence(string tip)
    {
        int end = tip.IndexOf('。');
        string s = end > 0 ? tip.Substring(0, end + 1) : tip;
        return s.Length > 70 ? s.Substring(0, 70) + "…" : s;
    }

    // ---- 区分に分ける([Header] ごと) ----
    private void BuildSections()
    {
        sections.Clear();
        Section current = null;
        SerializedProperty it = serializedObject.GetIterator();
        bool enter = true;
        while (it.NextVisible(enter))
        {
            enter = false;
            if (it.name == "m_Script") continue;
            SerializedProperty p = it.Copy();
            FieldInfo field = FindField(target.GetType(), p.name);
            string header = null;
            var entry = new Entry { prop = p };
            if (field != null)
            {
                var h = field.GetCustomAttribute<HeaderAttribute>();
                if (h != null) header = CleanTitle(h.header);
                var t = field.GetCustomAttribute<TooltipAttribute>();
                if (t != null) entry.tip = t.tooltip;
                entry.basic = field.GetCustomAttribute<BasicAttribute>() != null;
            }
            entry.searchText = (p.displayName + " " + p.name + " " + entry.tip).ToLowerInvariant();
            if (current == null || header != null)
            {
                current = new Section { title = header ?? "基本" };
                sections.Add(current);
            }
            current.entries.Add(entry);
        }
    }

    private static string CleanTitle(string header)
    {
        return header.Replace("■", "").Replace("=", "").Trim().Trim('　', ' ');
    }

    private static FieldInfo FindField(Type type, string name)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        for (Type t = type; t != null && t != typeof(object); t = t.BaseType)
        {
            FieldInfo f = t.GetField(name, flags);
            if (f != null) return f;
        }
        return null;
    }

    private static bool Matches(string text, string[] words)
    {
        foreach (string w in words) if (!text.Contains(w)) return false;
        return true;
    }

    private void SetAll(bool open)
    {
        foreach (Section s in sections) SessionState.SetBool(KeyPrefix + s.title, open);
    }

    // ---- 区分のメニュー(初期値に戻す) ----
    private void ShowSectionMenu(Rect position, Section section)
    {
        var menu = new GenericMenu();
        menu.AddItem(new GUIContent("この区分を初期値に戻す(参照は残す)"), false, () => ResetSection(section));
        menu.DropDown(position);
    }

    private void ResetSection(Section section)
    {
        if (!EditorUtility.DisplayDialog("初期値に戻す",
                $"「{section.title}」の {section.entries.Count} 項目を、初期値に戻します(プレハブ・音・画像などの参照は、そのまま残ります)。元に戻すには、Ctrl+Z。",
                "戻す", "やめる")) return;

        ScriptableObject defaults = ScriptableObject.CreateInstance(target.GetType());
        try
        {
            var src = new SerializedObject(defaults);
            Undo.RecordObject(target, "区分を初期値に戻す");
            serializedObject.Update();
            foreach (Entry e in section.entries)
            {
                SerializedProperty from = src.FindProperty(e.prop.name);
                SerializedProperty to = serializedObject.FindProperty(e.prop.name);
                if (from != null && to != null) ResetProperty(to, from);
            }
            serializedObject.ApplyModifiedProperties();
            EditorUtility.SetDirty(target);
        }
        finally { DestroyImmediate(defaults); }
    }

    // 参照(Object)と、配列は、残す。入れ子は、中の 1 つずつを、初期値にする
    private static void ResetProperty(SerializedProperty to, SerializedProperty from)
    {
        if (to.isArray && to.propertyType == SerializedPropertyType.Generic) return;
        if (to.propertyType == SerializedPropertyType.ObjectReference) return;
        if (to.propertyType == SerializedPropertyType.Generic)
        {
            SerializedProperty end = to.GetEndProperty();
            SerializedProperty d = to.Copy(), s = from.Copy();
            if (!d.NextVisible(true) || !s.NextVisible(true)) return;
            do
            {
                if (SerializedProperty.EqualContents(d, end)) break;
                ResetProperty(d, s);
            } while (d.NextVisible(false) && s.NextVisible(false));
            return;
        }
        try { to.boxedValue = from.boxedValue; } catch (Exception) { /* 対応していない型は、そのまま */ }
    }
}

// CustomEditor は、1 つのクラスに 1 つしか付けられないので、型ごとに、空の子クラスを作る
[CustomEditor(typeof(AttachmentDef), true)] public class AttachmentDefSectionedEditor : SectionedDefEditor { }
[CustomEditor(typeof(PlayerDef), true)] public class PlayerDefSectionedEditor : SectionedDefEditor { }
[CustomEditor(typeof(BotDef), true)] public class BotDefSectionedEditor : SectionedDefEditor { }
[CustomEditor(typeof(BotSkillDef), true)] public class BotSkillDefSectionedEditor : SectionedDefEditor { }
[CustomEditor(typeof(SoundDef), true)] public class SoundDefSectionedEditor : SectionedDefEditor { }
[CustomEditor(typeof(BodyDef), true)] public class BodyDefSectionedEditor : SectionedDefEditor { }
