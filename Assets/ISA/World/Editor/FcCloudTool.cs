// 雲のエディタ: 雲の種類(9 種)と天気のプリセット(雲層の重なり)を編集する。雲は実行時に GPU で作るので焼くものは無い
using System.IO;
using ISA.Air;
using UnityEditor;
using UnityEngine;

namespace ISA.World.Editor
{
    public class FcCloudTool : EditorWindow
    {
        const string FOLDER = "Assets/ISA/Air/Resources/Clouds";
        static string LibraryPath => FOLDER + "/FcCloudLibrary.asset";

        FcCloudLibrary library;
        UnityEditor.Editor inspector;
        FcWeatherPreset selected = FcWeatherPreset.Clear;
        Vector2 scroll;

        [MenuItem("ISA/Clouds/Cloud Editor")]
        static void Open() => GetWindow<FcCloudTool>("Clouds");

        /// <summary>雲の種類とプリセットを初期値に戻す(バッチ用)</summary>
        [MenuItem("ISA/Clouds/Reset To Defaults")]
        public static void ResetDefaults()
        {
            var lib = Library();
            lib.Defaults();
            EditorUtility.SetDirty(lib);
            AssetDatabase.SaveAssets();
            Debug.Log("[CLOUDS] defaults: " + lib.profiles.Length + " kinds, " + lib.presets.Length + " presets");
        }

        /// <summary>ライブラリを読む。無ければ初期値で作る</summary>
        public static FcCloudLibrary Library()
        {
            var lib = AssetDatabase.LoadAssetAtPath<FcCloudLibrary>(LibraryPath);
            if (lib != null) return lib;
            Directory.CreateDirectory(FOLDER);
            lib = CreateInstance<FcCloudLibrary>();
            lib.Defaults();
            AssetDatabase.CreateAsset(lib, LibraryPath);
            AssetDatabase.SaveAssets();
            return lib;
        }

        void OnEnable() => library = AssetDatabase.LoadAssetAtPath<FcCloudLibrary>(LibraryPath);

        void OnDisable()
        {
            if (inspector != null) DestroyImmediate(inspector);
        }

        void OnGUI()
        {
            EditorGUILayout.BeginHorizontal();
            library = (FcCloudLibrary)EditorGUILayout.ObjectField("Library", library, typeof(FcCloudLibrary), false);
            if (library == null && GUILayout.Button("作る", GUILayout.Width(60))) library = Library();
            EditorGUILayout.EndHorizontal();
            if (library == null) return;

            EditorGUILayout.BeginHorizontal();
            selected = (FcWeatherPreset)EditorGUILayout.EnumPopup("Preset", selected);
            GUI.enabled = Application.isPlaying;
            if (GUILayout.Button("この天気にする", GUILayout.Width(110)))
            {
                FcWeather.Preset = (int)selected;
                if (FcSky.Instance != null) FcSky.Instance.Refresh();
            }
            GUI.enabled = true;
            if (GUILayout.Button("初期値", GUILayout.Width(60)) && EditorUtility.DisplayDialog("Clouds", "雲の種類とプリセットを初期値に戻す?", "戻す", "やめる"))
            {
                Undo.RecordObject(library, "Cloud defaults");
                library.Defaults();
                EditorUtility.SetDirty(library);
            }
            EditorGUILayout.EndHorizontal();

            var w = library.Preset(selected);
            if (w != null)
                foreach (var l in w.layers)
                {
                    var p = library.Profile(l.kind);
                    if (p == null) continue;
                    library.Heights(l, out float b, out float t);
                    EditorGUILayout.LabelField($"{p.label}: 雲量 {l.coverage:P0}, {b:F0}〜{t:F0} m");
                }

            scroll = EditorGUILayout.BeginScrollView(scroll);
            UnityEditor.Editor.CreateCachedEditor(library, null, ref inspector);
            inspector.OnInspectorGUI();
            EditorGUILayout.EndScrollView();
        }
    }
}
