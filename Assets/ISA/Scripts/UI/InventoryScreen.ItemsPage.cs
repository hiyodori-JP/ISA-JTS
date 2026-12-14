using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// インベントリの画面の 2 ページ目: インベントリ。
///  ・左: 持っているアイテムの一覧(名前の無い 1 つの入れ物。あとで、バックパックなどの名前・複数の入れ物にする予定)。
///    1 行に 1 種類(名前・種類・数)。予備のマガジンは 1 本ずつ並ぶ。多いときはスクロールする
///  ・右: 選んだアイテムの説明と、できること(アタッチメントは今の銃に付ける、医療アイテムは使う)
/// </summary>
public partial class InventoryScreen
{
    const float ListRowHeight = 44f;

    private RectTransform listContent;
    private readonly List<RowView> rows = new List<RowView>();
    private TextMeshProUGUI detailTitle, detailBody;
    private Button detailAction;
    private TextMeshProUGUI detailActionText;
    private Button detailDrop;
    private ItemDef selectedItem;
    private int selectedMagazine = -1;
    private string itemsSignature;

    private class RowView
    {
        public Image background;
        public TextMeshProUGUI name, kind, count;
        public Button button;
    }

    /// <summary>一覧の 1 行(アイテム 1 種類、または予備のマガジン 1 本)</summary>
    private struct CellContent
    {
        public ItemDef item;
        public int count;
        public Magazine magazine;
    }
    private readonly List<CellContent> contents = new List<CellContent>();

    private void BuildItemsPage(RectTransform page)
    {
        // ---- 左: 名前の無い入れ物(アイテムの一覧)----
        var area = Rect("Container", page, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-460f, 0f));
        Panel_(area, Panel);
        // 見出し(押せない。ただの文字)
        var header = Rect("Header", area, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -48f), new Vector2(-16f, -12f));
        Label(Rect("Name", header, Vector2.zero, new Vector2(0.6f, 1f), new Vector2(14f, 0f), Vector2.zero), "名前", 16, TextDim, TextAlignmentOptions.Left);
        Label(Rect("Kind", header, new Vector2(0.6f, 0f), new Vector2(0.85f, 1f), Vector2.zero, Vector2.zero), "種類", 16, TextDim, TextAlignmentOptions.Left);
        Label(Rect("Count", header, new Vector2(0.85f, 0f), Vector2.one, Vector2.zero, new Vector2(-14f, 0f)), "数", 16, TextDim, TextAlignmentOptions.Right);
        Img(Rect("Line", area, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -50f), new Vector2(-16f, -49f)).gameObject, Line);

        // 一覧(多いときはスクロール)
        var viewport = Rect("Viewport", area, Vector2.zero, Vector2.one, new Vector2(16f, 16f), new Vector2(-16f, -56f));
        Img(viewport.gameObject, Color.clear);
        viewport.gameObject.AddComponent<RectMask2D>();
        listContent = Rect("Content", viewport, new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
        listContent.pivot = new Vector2(0.5f, 1f);
        var vl = listContent.gameObject.AddComponent<VerticalLayoutGroup>();
        vl.spacing = 2f;
        vl.childControlHeight = true;
        vl.childControlWidth = true;
        vl.childForceExpandHeight = false;
        listContent.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.content = listContent;
        scroll.viewport = viewport;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 30f;

        // ---- 右: 選んだアイテム ----
        var detail = Rect("Detail", page, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-440f, 0f), Vector2.zero);
        Panel_(detail, Panel);
        detailTitle = Label(Rect("Title", detail, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(22f, -80f), new Vector2(-22f, -18f)),
            "", 26, Text, TextAlignmentOptions.TopLeft, FontStyles.Bold, true);
        detailBody = Label(Rect("Body", detail, Vector2.zero, Vector2.one, new Vector2(22f, 140f), new Vector2(-22f, -90f)),
            "", 18, TextDim, TextAlignmentOptions.TopLeft, FontStyles.Normal, true);
        var actionRect = Rect("Action", detail, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(22f, 22f), new Vector2(-22f, 72f));
        Panel_(actionRect, new Color(0.22f, 0.22f, 0.22f, 1f));
        detailAction = actionRect.gameObject.AddComponent<Button>();
        detailAction.onClick.AddListener(OnDetailAction);
        detailActionText = Label(actionRect, "", 20, Text, TextAlignmentOptions.Center, FontStyles.Bold);
        // 捨てる(1 つ、真下の地面・床に置く)
        var dropRect = Rect("Drop", detail, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(22f, 80f), new Vector2(-22f, 124f));
        Panel_(dropRect, new Color(0.16f, 0.16f, 0.16f, 1f));
        detailDrop = dropRect.gameObject.AddComponent<Button>();
        detailDrop.onClick.AddListener(OnDropItem);
        Label(dropRect, "捨てる", 18, Text, TextAlignmentOptions.Center);
    }

    private RowView BuildRow()
    {
        var v = new RowView();
        var r = Rect("Row", listContent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        r.gameObject.AddComponent<LayoutElement>().preferredHeight = ListRowHeight;
        v.background = Img(r.gameObject, Slot);
        v.button = r.gameObject.AddComponent<Button>();
        var colors = v.button.colors;
        colors.highlightedColor = new Color(1.35f, 1.35f, 1.35f, 1f);
        v.button.colors = colors;
        int index = rows.Count;
        v.button.onClick.AddListener(() => SelectCell(index));
        v.name = Label(Rect("Name", r, Vector2.zero, new Vector2(0.6f, 1f), new Vector2(14f, 0f), Vector2.zero), "", 19, Text, TextAlignmentOptions.Left);
        v.kind = Label(Rect("Kind", r, new Vector2(0.6f, 0f), new Vector2(0.85f, 1f), Vector2.zero, Vector2.zero), "", 17, TextDim, TextAlignmentOptions.Left);
        v.count = Label(Rect("Count", r, new Vector2(0.85f, 0f), Vector2.one, Vector2.zero, new Vector2(-14f, 0f)), "", 18, Text, TextAlignmentOptions.Right);
        rows.Add(v);
        return v;
    }

    private static string CategoryName(ItemCategory c) => c switch
    {
        ItemCategory.Attachment => "アタッチメント",
        ItemCategory.Medical => "医療",
        _ => "その他",
    };

    private static Color CategoryColor(ItemCategory c) => c switch
    {
        _ => TextDim,   // 種類で色を分けない(色は、危ないことだけに使う)
    };

    // ================================================================
    // 書き直す
    // ================================================================

    private string ItemsSignature()
    {
        var sb = new System.Text.StringBuilder();
        foreach (Magazine m in weapons.GetSortedMagazines()) sb.Append(m.FillLevel).Append(',');
        sb.Append(weapons.InsertedMagazine != null ? weapons.InsertedMagazine.GetHashCode() : 0).Append('|').Append(medic != null && medic.IsUsing).Append('|').Append(weapons.State).Append(weapons.AttachmentVersion);
        return sb.ToString();
    }

    private void RefreshItemsPageIfChanged()
    {
        if (dirty || ItemsSignature() != itemsSignature) RefreshItemsPage();
    }

    private void RefreshItemsPage()
    {
        itemsSignature = ItemsSignature();
        PlayerInventory inv = Inventory;
        contents.Clear();
        // 同じアイテムは 1 行にまとめる(並びは、初めて拾った順)
        if (inv != null)
        {
            var seen = new HashSet<ItemDef>();
            foreach (PlayerInventory.Stack s in inv.Slots)
                if (s.item != null && seen.Add(s.item)) contents.Add(new CellContent { item = s.item, count = inv.Count(s.item) });
        }
        // 予備のマガジン(銃に差さっているものは除く)。弾の量の目安が同じものは 1 行にまとめ、違うものは別の行にする(正確な数は分からない)
        foreach (Magazine m in weapons.GetSortedMagazines())
        {
            if (m == weapons.InsertedMagazine) continue;
            int same = contents.FindIndex(c => c.magazine != null && c.magazine.FillLevel == m.FillLevel && c.magazine.maxCapacity == m.maxCapacity);
            if (same >= 0) { CellContent c = contents[same]; c.count++; contents[same] = c; }
            else contents.Add(new CellContent { magazine = m, count = 1 });
        }

        while (rows.Count < contents.Count) BuildRow();
        for (int i = 0; i < rows.Count; i++)
        {
            RowView v = rows[i];
            bool has = i < contents.Count;
            v.button.gameObject.SetActive(has);
            if (!has) continue;
            CellContent c = contents[i];
            bool selected = c.magazine != null ? selectedMagazine == i : c.item == selectedItem;
            v.background.color = selected ? SlotFilled : Slot;
            if (c.magazine != null)
            {
                v.name.text = $"マガジン({c.magazine.maxCapacity} 発・{c.magazine.FillText})";
                v.kind.text = "弾薬";
                v.count.text = "×" + c.count;
            }
            else
            {
                v.name.text = c.item.displayName;
                v.kind.text = CategoryName(c.item.Category);
                v.count.text = "×" + c.count;
            }
        }
        RefreshDetail();
    }

    private void SelectCell(int index)
    {
        if (index < 0 || index >= contents.Count) return;
        CellContent c = contents[index];
        selectedItem = c.item;
        selectedMagazine = c.magazine != null ? index : -1;
        RefreshItemsPage();
    }

    private void RefreshDetail()
    {
        PlayerInventory inv = Inventory;
        // 選んでいたアイテムが無くなったら、選びを外す
        if (selectedItem != null && (inv == null || inv.Count(selectedItem) == 0)) selectedItem = null;
        if (selectedMagazine >= contents.Count || (selectedMagazine >= 0 && contents[selectedMagazine].magazine == null)) selectedMagazine = -1;

        detailAction.gameObject.SetActive(false);
        detailDrop.gameObject.SetActive(selectedMagazine < 0 && selectedItem != null);
        if (selectedMagazine >= 0)
        {
            Magazine m = contents[selectedMagazine].magazine;
            detailTitle.text = "マガジン";
            detailBody.text = $"弾薬　{contents[selectedMagazine].count} 個\n\n{m.maxCapacity} 発入り　<color={Hex(Text)}>{m.FillText}</color>";
            return;
        }
        if (selectedItem == null)
        {
            detailTitle.text = "";
            detailBody.text = "アイテムを選んでください";
            return;
        }

        int count = inv != null ? inv.Count(selectedItem) : 0;
        detailTitle.text = selectedItem.displayName;
        var sb = new System.Text.StringBuilder();
        sb.Append($"<color={Hex(CategoryColor(selectedItem.Category))}>{CategoryName(selectedItem.Category)}</color>　{count} 個\n\n");
        if (selectedItem is AttachmentDef a)
        {
            sb.Append($"取り付け位置　<color={Hex(Text)}>{SlotLabel(a.slot)}</color>\n");
            sb.Append($"重さ　<color={Hex(Text)}>{a.weight:0.00} kg</color>\n");
            if (!Mathf.Approximately(a.recoilMultiplier, 1f)) sb.Append($"反動　<color={Hex(Text)}>{a.recoilMultiplier * 100f:0}%</color>\n");
            if (!Mathf.Approximately(a.loudnessMultiplier, 1f)) sb.Append($"銃声の大きさ　<color={Hex(Text)}>{a.loudnessMultiplier * 100f:0}%</color>\n");
            if (a.Optic != null && a.Optic.usePipScope) sb.Append($"倍率　<color={Hex(Text)}>{a.Optic.scopeMagnification:0.#} 倍</color>\n");
            // 押せるときだけボタンを出す。押せない理由は、ボタンではなく文字で出す
            bool can = weapons.CanModify && weapons.CurrentSlotAvailable(a.slot);
            detailAction.gameObject.SetActive(can);
            detailAction.interactable = can;
            detailActionText.text = "今の銃に付ける";
            if (!weapons.CurrentSlotAvailable(a.slot)) sb.Append($"\n付ける場所がありません\n");
            else if (!weapons.CanModify) sb.Append($"\n{weapons.ModifyBlockedReason}\n");
            else if (a.attachTime > 0f) sb.Append($"付けるのにかかる時間　<color={Hex(Text)}>{a.attachTime:0.#} 秒</color>\n");
        }
        else if (selectedItem is MedicalItemDef med)
        {
            sb.Append($"<color={Hex(Text)}>{med.EffectText}</color>\n");
            sb.Append($"使う時間　<color={Hex(Text)}>{med.UseTime:0.#} 秒</color>\n");
            if (med.kind == MedicalKind.BloodBag) sb.Append($"血液が入るまで　<color={Hex(Text)}>{med.InfusionTime:0} 秒</color>\n");
            if (med.NeedsTarget) sb.Append("部位は自動(体のページで選べます)\n");
            bool canUse = medic != null && medic.CanUse(med);
            detailAction.gameObject.SetActive(canUse);
            detailAction.interactable = canUse;
            detailActionText.text = "使う";
            if (medic != null && medic.IsUsing) sb.Append($"\n使用中\n");
        }
        if (!string.IsNullOrEmpty(selectedItem.description)) sb.Append("\n").Append(selectedItem.description);
        detailBody.text = sb.ToString();
    }

    /// <summary>選んだアイテムを 1 つ、真下の地面・床に置く</summary>
    private void OnDropItem()
    {
        PlayerInventory inv = Inventory;
        if (selectedItem == null || inv == null || !inv.Remove(selectedItem)) return;
        WorldItem.Drop(selectedItem, 1, transform);
        dirty = true;
    }

    private void OnDetailAction()
    {
        if (selectedItem is AttachmentDef a)
        {
            weapons.SetAttachment(a.slot, a);   // 立体の銃は、銃のページを開くときに作り直す
        }
        else if (selectedItem is MedicalItemDef med && medic != null)
        {
            medic.TryUse(med);
        }
        dirty = true;
    }
}
