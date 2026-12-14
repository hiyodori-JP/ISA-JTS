using UnityEditor;
using UnityEngine;

/// <summary>
/// 体のデータ(BodyData)・弾薬データ(AmmoData)・医療データ(MedicalData)と、医療アイテム 5 種類(ISA/Data/Medical)が無ければ作る。
/// エディタを開いたとき・スクリプトを読み直したときに自動。Tools → FPS → 医療データを作る でも作れる。
/// すでにあるものは、上書きしない(値はそのまま)
/// </summary>
[InitializeOnLoad]
public static class MedicalDataSetup
{
    private const string DataFolder = "Assets/ISA/Data";
    private const string ItemFolder = DataFolder + "/Medical";
    private const string DataPath = DataFolder + "/MedicalData.asset";

    static MedicalDataSetup()
    {
        EditorApplication.delayCall += () => Create(false);
    }

    [MenuItem("Tools/FPS/医療データを作る")]
    private static void CreateFromMenu() => Create(true);

    private static void Create(bool select)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!AssetDatabase.IsValidFolder(DataFolder)) return;
        CreateIfMissing<BodyDef>("BodyData");
        CreateIfMissing<AmmoDef>("AmmoData");

        MedicalDef data = AssetDatabase.LoadAssetAtPath<MedicalDef>(DataPath);
        if (data == null && AssetDatabase.FindAssets("t:MedicalDef").Length > 0 && !select) return;   // 別の場所にある
        bool changed = false;
        if (data == null)
        {
            data = ScriptableObject.CreateInstance<MedicalDef>();
            AssetDatabase.CreateAsset(data, DataPath);
            changed = true;
        }

        if (data.items == null || data.items.Length == 0)
        {
            if (!AssetDatabase.IsValidFolder(ItemFolder)) AssetDatabase.CreateFolder(DataFolder, "Medical");
            data.items = new[]
            {
                Item("Bandage", MedicalKind.Bandage, "包帯", "包帯", "傷を押さえて巻き、出血を止める。重い出血には 3 つ要る。", 10),
                Item("Tourniquet", MedicalKind.Tourniquet, "止血帯", "止血帯", "腕・脚の付け根を締めて、その腕・脚の出血を遅くする。締めた腕・脚は動かしにくく、痛む。", 4),
                Item("Painkiller", MedicalKind.Painkiller, "鎮痛剤", "鎮痛剤", "飲んで少したつと、しばらく痛みが抑えられる。", 10),
                Item("Splint", MedicalKind.Splint, "添え木", "添え木", "骨折した腕・脚を固定する。", 4),
                Item("BloodBag", MedicalKind.BloodBag, "輸血用血液", "輸血", "失った血液を、時間をかけて戻す。", 2),
            };
            changed = true;
        }

        if (changed)
        {
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
            Debug.Log($"[MedicalDataSetup] 医療データを作った: {DataPath}");
        }
        if (select) { Selection.activeObject = data; EditorGUIUtility.PingObject(data); }
    }

    /// <summary>そのデータが、プロジェクトのどこにも無ければ、Data に作る</summary>
    private static void CreateIfMissing<T>(string file) where T : ScriptableObject
    {
        if (AssetDatabase.FindAssets("t:" + typeof(T).Name).Length > 0) return;
        AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<T>(), $"{DataFolder}/{file}.asset");
        AssetDatabase.SaveAssets();
        Debug.Log($"[MedicalDataSetup] データを作った: {DataFolder}/{file}.asset");
    }

    private static MedicalItemDef Item(string file, MedicalKind kind, string name, string shortName, string desc, int maxStack)
    {
        string path = $"{ItemFolder}/{file}.asset";
        MedicalItemDef item = AssetDatabase.LoadAssetAtPath<MedicalItemDef>(path);
        if (item != null) return item;
        item = ScriptableObject.CreateInstance<MedicalItemDef>();
        item.kind = kind;
        item.displayName = name;
        item.shortName = shortName;
        item.description = desc;
        item.maxStack = maxStack;
        AssetDatabase.CreateAsset(item, path);
        return item;
    }
}
