using UnityEngine;

/// <summary>アイテムの種類(インベントリの絞り込み・並び順に使う)</summary>
public enum ItemCategory
{
    Attachment,
    Medical,
    Other,
}

/// <summary>
/// アイテム 1 種類ぶんの設定のもと。アタッチメント(AttachmentDef)、医療アイテム(MedicalItemDef)などが、これを受け継ぐ。
/// 持っている数は、プレイヤーの PlayerInventory が覚える
/// </summary>
public abstract class ItemDef : ScriptableObject
{
    [Header("■ アイテム")]
    [Tooltip("インベントリに出る名前")]
    public string displayName = "New Item";
    [Tooltip("インベントリの枠に出る短い名前")]
    public string shortName = "ITEM";
    [Tooltip("インベントリの枠に出る絵(任意。無ければ短い名前だけ)")]
    public Sprite icon;
    [Tooltip("説明(インベントリで選んだときに出る)")]
    [TextArea(2, 5)] public string description;
    [Tooltip("1 つの枠に重ねて持てる数")]
    [Min(1)] public int maxStack = 1;
    [Tooltip("地面に置いたときの見た目(任意。無ければ、アタッチメントは Prefab、それ以外は小さな箱)")]
    public GameObject worldModel;

    /// <summary>アイテムの種類</summary>
    public abstract ItemCategory Category { get; }
}
