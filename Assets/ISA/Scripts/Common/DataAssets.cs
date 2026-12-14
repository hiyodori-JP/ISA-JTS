using UnityEngine;

/// <summary>
/// ISA/Data のデータアセットを探す(Resources フォルダは使わない)。
/// エディタでは AssetDatabase で探す。見つからないとき(書き出したゲームで、参照を入れていないときも)は、
/// 初めの値の仮のデータを作って、警告を出す
/// </summary>
public static class DataAssets
{
    private static class Cache<T> where T : ScriptableObject
    {
        public static T found, fallback;
    }

    public static T Find<T>(string label) where T : ScriptableObject
    {
        if (Cache<T>.found != null) return Cache<T>.found;
#if UNITY_EDITOR
        string type = "t:" + typeof(T).Name;
        string[] guids = UnityEditor.AssetDatabase.FindAssets(type, new[] { "Assets/ISA/Data" });
        if (guids.Length == 0) guids = UnityEditor.AssetDatabase.FindAssets(type);
        if (guids.Length > 0) Cache<T>.found = UnityEditor.AssetDatabase.LoadAssetAtPath<T>(UnityEditor.AssetDatabase.GUIDToAssetPath(guids[0]));
        if (Cache<T>.found != null) return Cache<T>.found;
#endif
        if (Cache<T>.fallback == null)
        {
            Cache<T>.fallback = ScriptableObject.CreateInstance<T>();
            Debug.LogWarning($"[DataAssets] {label} が見つからないので、初めの値で動かしている。ISA/Data に作るか、参照に入れる");
        }
        return Cache<T>.fallback;
    }
}
