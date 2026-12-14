using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// FpsPlayer のインスペクター。設定データ(PlayerDef)が入っているときは、PlayerDef にある項目を隠す
/// (編集するのは、データアセットのほう。二重に見えて、どちらが効くのか迷わないように)。
/// 未設定のときは、これまでどおり全部の項目が出て、「データアセットに書き出す」ボタンが出る。
/// </summary>
[CustomEditor(typeof(FpsPlayer))]
public class FpsPlayerEditor : Editor
{
    private static string[] defFieldNames;

    private static string[] DefFieldNames
    {
        get
        {
            if (defFieldNames == null)
            {
                var names = new List<string>();
                foreach (FieldInfo f in typeof(PlayerDef).GetFields(BindingFlags.Public | BindingFlags.Instance))
                    names.Add(f.Name);
                defFieldNames = names.ToArray();
            }
            return defFieldNames;
        }
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        SerializedProperty defProp = serializedObject.FindProperty("def");

        EditorGUILayout.PropertyField(defProp, new GUIContent("設定データ (PlayerDef)"));
        if (defProp.objectReferenceValue != null)
        {
            EditorGUILayout.HelpBox("設定は、この PlayerDef のアセットから読み込まれます。数値の編集は、アセットのほうで行ってください" +
                                    "(再生中に編集しても、すぐ反映されます)。", MessageType.Info);
            if (GUILayout.Button("設定データのアセットを開く")) Selection.activeObject = defProp.objectReferenceValue;

            var exclude = new List<string>(DefFieldNames) { "def", "m_Script" };
            DrawPropertiesExcluding(serializedObject, exclude.ToArray());
        }
        else
        {
            EditorGUILayout.HelpBox("設定データが未設定です。下の値が、そのまま使われます。データアセットにすると、設定だけを入れ替え・複製できます。", MessageType.None);
            if (GUILayout.Button("今の設定を、データアセットに書き出す")) ExportToAsset((FpsPlayer)target);
            DrawPropertiesExcluding(serializedObject, "def", "m_Script");
        }
        serializedObject.ApplyModifiedProperties();
    }

    [MenuItem("Tools/Player/FpsPlayer の設定をデータアセットに書き出す")]
    private static void ExportFromMenu()
    {
        FpsPlayer player = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<FpsPlayer>() : null;
        if (player == null) player = Object.FindFirstObjectByType<FpsPlayer>();
        if (player == null)
        {
            Debug.LogError("FpsPlayer が見つかりません。シーンのプレイヤーを選んでから、実行してください。");
            return;
        }
        ExportToAsset(player);
    }

    /// <summary>FpsPlayer の今の値を、PlayerDef のアセットに書き出し、def 欄に入れる(今の設定は、失われない)</summary>
    public static void ExportToAsset(FpsPlayer player)
    {
        string path = AssetDatabase.GenerateUniqueAssetPath("Assets/ISA/Data/PlayerData.asset");
        var def = ScriptableObject.CreateInstance<PlayerDef>();

        int copied = 0;
        foreach (FieldInfo f in typeof(PlayerDef).GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            FieldInfo source = typeof(FpsPlayer).GetField(f.Name, BindingFlags.Public | BindingFlags.Instance);
            if (source == null || source.FieldType != f.FieldType) continue;
            f.SetValue(def, source.GetValue(player));
            copied++;
        }

        AssetDatabase.CreateAsset(def, path);
        AssetDatabase.SaveAssets();

        Undo.RecordObject(player, "FpsPlayer の設定データを設定");
        player.def = def;
        EditorUtility.SetDirty(player);

        Selection.activeObject = def;
        EditorGUIUtility.PingObject(def);
        Debug.Log($"FpsPlayer の設定 {copied} 項目を、{path} に書き出しました。FpsPlayer の def 欄に設定しました。シーンを保存してください(Ctrl+S)。");
    }
}
