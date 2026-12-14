using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// インベントリの画面の 3 ページ目: 体。
///  ・左: 体のイラスト(正面。画面の左が体の右)。部位を押すと、手当てする部位を選べる(もう一度押すと、選びを外す = 自動)。
///    部位の色: 異常なし / 被弾 / 骨折・止血帯 / 出血。部位の横に、出血(軽い・重い・動脈・包帯済み)・骨折・止血帯を出す
///  ・右上: 血液の量・出血・痛み・心拍・ショック・意識。鎮痛剤・輸血・アイテムを使っている途中なら、その進み具合
///  ・右下: インベントリの医療アイテム。「使う」は、選んだ部位(選んでいなければ、いちばん必要な部位)に効くときだけ出る
/// </summary>
public partial class InventoryScreen
{
    static readonly Color BodyHealthy = new Color(0.24f, 0.24f, 0.24f, 1f);
    static readonly Color BodyHit = new Color(0.45f, 0.45f, 0.45f, 1f);
    static readonly Color BodyInjured = new Color(0.55f, 0.42f, 0.24f, 1f);

    private readonly Dictionary<BodyRegion, List<Image>> regionImages = new Dictionary<BodyRegion, List<Image>>();
    private readonly Dictionary<BodyRegion, Outline> regionOutlines = new Dictionary<BodyRegion, Outline>();
    private readonly Dictionary<BodyRegion, TextMeshProUGUI> regionLabels = new Dictionary<BodyRegion, TextMeshProUGUI>();
    private TextMeshProUGUI healthText, statusText, usingText, targetText;
    private RectTransform healthFill, usingFill, usingBar;
    private RectTransform medicalList;
    private string medicalSignature;
    private BodyRegion? selectedRegion;

    private void BuildHealthPage(RectTransform page)
    {
        // ---- 左: 体のイラスト ----
        var left = Rect("BodyArea", page, Vector2.zero, new Vector2(0.6f, 1f), Vector2.zero, new Vector2(-10f, 0f));
        Panel_(left, Panel);
        var body = Rect("Body", left, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-180f, -330f), new Vector2(180f, 330f));

        Part(body, BodyRegion.Head, new Vector2(180f, 595f), new Vector2(84f, 84f), 0f, true);
        Part(body, BodyRegion.Head, new Vector2(180f, 543f), new Vector2(34f, 24f), 0f);
        Part(body, BodyRegion.Thorax, new Vector2(180f, 465f), new Vector2(156f, 134f), 0f);
        Part(body, BodyRegion.Stomach, new Vector2(180f, 344f), new Vector2(140f, 100f), 0f);
        Part(body, BodyRegion.RightArm, new Vector2(72f, 412f), new Vector2(42f, 236f), -8f);
        Part(body, BodyRegion.LeftArm, new Vector2(288f, 412f), new Vector2(42f, 236f), 8f);
        Part(body, BodyRegion.RightLeg, new Vector2(146f, 150f), new Vector2(60f, 276f), 0f);
        Part(body, BodyRegion.LeftLeg, new Vector2(214f, 150f), new Vector2(60f, 276f), 0f);

        RegionLabel(body, BodyRegion.RightArm, false, 455f);
        RegionLabel(body, BodyRegion.Stomach, false, 320f);
        RegionLabel(body, BodyRegion.RightLeg, false, 150f);
        RegionLabel(body, BodyRegion.Head, true, 595f);
        RegionLabel(body, BodyRegion.Thorax, true, 470f);
        RegionLabel(body, BodyRegion.LeftArm, true, 345f);
        RegionLabel(body, BodyRegion.LeftLeg, true, 150f);
        Label(Rect("Front", left, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(16f, 10f), new Vector2(-16f, 36f)),
            "正面", 14, TextDim, TextAlignmentOptions.BottomLeft);

        // ---- 右上: 体の状態 ----
        var status = Rect("Status", page, new Vector2(0.6f, 0.45f), new Vector2(1f, 1f), new Vector2(10f, 8f), Vector2.zero);
        Panel_(status, Panel);
        Label(Rect("Title", status, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(22f, -48f), new Vector2(-22f, -14f)),
            "状態", 18, TextDim, TextAlignmentOptions.Left, FontStyles.Bold);
        healthText = Label(Rect("Blood", status, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(22f, -104f), new Vector2(-22f, -52f)),
            "", 32, Text, TextAlignmentOptions.Left, FontStyles.Bold);
        var bar = Rect("BloodBar", status, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(22f, -124f), new Vector2(-22f, -114f));
        Panel_(bar, SlotDisabled);
        healthFill = Rect("Fill", bar, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        Panel_(healthFill, Good);
        statusText = Label(Rect("Lines", status, Vector2.zero, Vector2.one, new Vector2(22f, 64f), new Vector2(-22f, -136f)),
            "", 18, TextDim, TextAlignmentOptions.TopLeft);
        usingBar = Rect("Using", status, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(22f, 16f), new Vector2(-22f, 54f));
        Panel_(usingBar, SlotDisabled);
        usingFill = Rect("Fill", usingBar, Vector2.zero, new Vector2(0f, 1f), Vector2.zero, Vector2.zero);
        Panel_(usingFill, new Color(0.32f, 0.32f, 0.32f, 1f));
        usingText = Label(Rect("Text", usingBar, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-12f, 0f)), "", 16, Text, TextAlignmentOptions.Left, FontStyles.Bold);

        // ---- 右下: 医療アイテム ----
        var med = Rect("Medical", page, new Vector2(0.6f, 0f), new Vector2(1f, 0.45f), new Vector2(10f, 0f), new Vector2(0f, -8f));
        Panel_(med, Panel);
        Label(Rect("Title", med, new Vector2(0f, 1f), new Vector2(0.5f, 1f), new Vector2(22f, -48f), new Vector2(0f, -14f)),
            "医療アイテム", 18, TextDim, TextAlignmentOptions.Left, FontStyles.Bold);
        targetText = Label(Rect("Target", med, new Vector2(0.5f, 1f), new Vector2(1f, 1f), new Vector2(0f, -48f), new Vector2(-22f, -14f)),
            "", 16, TextDim, TextAlignmentOptions.Right);
        medicalList = Rect("List", med, Vector2.zero, Vector2.one, new Vector2(16f, 16f), new Vector2(-16f, -54f));
        var vl = medicalList.gameObject.AddComponent<VerticalLayoutGroup>();
        vl.spacing = 6f;
        vl.childControlHeight = true;
        vl.childControlWidth = true;
        vl.childForceExpandHeight = false;
        vl.childAlignment = TextAnchor.UpperLeft;
    }

    private void Part(RectTransform body, BodyRegion region, Vector2 center, Vector2 size, float angle, bool circle = false)
    {
        var r = Rect(region.ToString(), body, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
        r.sizeDelta = size;
        r.anchoredPosition = center;
        r.localRotation = Quaternion.Euler(0f, 0f, angle);
        var img = Img(r.gameObject, BodyHealthy);
        img.sprite = circle ? CircleSprite() : RoundedSprite();
        img.type = circle ? Image.Type.Simple : Image.Type.Sliced;
        // 部位を押すと、手当てする部位を選ぶ
        var button = r.gameObject.AddComponent<Button>();
        var colors = button.colors;
        colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
        button.colors = colors;
        button.onClick.AddListener(() => SelectRegion(region));
        if (!regionImages.TryGetValue(region, out List<Image> list)) regionImages[region] = list = new List<Image>();
        list.Add(img);
        if (regionOutlines.ContainsKey(region)) return;   // 選んだ印の枠は、部位の最初の形(頭は円)だけ
        var outline = r.gameObject.AddComponent<Outline>();
        outline.effectColor = Text;
        outline.effectDistance = new Vector2(2f, -2f);
        outline.enabled = false;
        regionOutlines[region] = outline;
    }

    private void SelectRegion(BodyRegion region)
    {
        selectedRegion = selectedRegion == region ? (BodyRegion?)null : region;
        dirty = true;
    }

    private void RegionLabel(RectTransform body, BodyRegion region, bool rightColumn, float y)
    {
        var r = Rect(region + "Label", body, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
        r.sizeDelta = new Vector2(260f, 110f);
        r.pivot = new Vector2(rightColumn ? 0f : 1f, 0.5f);
        r.anchoredPosition = new Vector2(rightColumn ? 360f + 30f : -30f, y);
        regionLabels[region] = Label(r, "", 16, TextDim, rightColumn ? TextAlignmentOptions.Left : TextAlignmentOptions.Right);
    }

    private static string RegionName(BodyRegion r) => r switch
    {
        BodyRegion.Head => "頭",
        BodyRegion.Thorax => "胸",
        BodyRegion.Stomach => "腹",
        BodyRegion.LeftArm => "左腕",
        BodyRegion.RightArm => "右腕",
        BodyRegion.LeftLeg => "左脚",
        _ => "右脚",
    };

    // ================================================================
    // 書き直す(開いている間、毎フレーム)
    // ================================================================

    private void RefreshHealthPage()
    {
        if (health == null) health = GetComponent<Health>();
        if (medic == null) medic = GetComponent<BandageUser>();
        if (condition == null) condition = GetComponent<CombatCondition>();
        if (health == null)
        {
            healthText.text = "-";
            statusText.text = "体の仕組み(Health)がありません";
            return;
        }

        foreach (KeyValuePair<BodyRegion, List<Image>> kv in regionImages)
        {
            BodyRegion r = kv.Key;
            int hits = health.RegionHits(r);
            int heavy = health.RegionWoundCount(r, WoundKind.Heavy);
            int light = health.RegionWoundCount(r, WoundKind.Light);
            bool bleeding = health.RegionBleedingExternally(r);   // 体の中の出血は、外からは分からない
            bool fracture = health.IsFractured(r);
            bool tq = health.HasTourniquet(r);

            Color c = heavy > 0 && bleeding ? Bad
                    : bleeding ? Warn
                    : fracture || tq ? BodyInjured
                    : hits > 0 ? BodyHit : BodyHealthy;
            if (!health.IsAlive) c = new Color(0.12f, 0.12f, 0.12f, 1f);
            foreach (Image img in kv.Value) img.color = c;
            regionOutlines[r].enabled = selectedRegion == r;

            var sb = new System.Text.StringBuilder();
            sb.Append($"<color={Hex(Text)}><b>{RegionName(r)}</b></color>");
            if (selectedRegion == r) sb.Append($"<color={Hex(Text)}>　(選択中)</color>");
            sb.Append('\n');
            int lines = 0;
            void Line(string text, Color col) { sb.Append($"<color={Hex(col)}>{text}</color>\n"); lines++; }
            if (heavy > 0)
            {
                health.RegionBandageProgress(r, WoundKind.Heavy, out int done, out int need);
                Line($"重い出血{(heavy > 1 ? " ×" + heavy : "")}{(done > 0 ? "(包帯あり)" : "")}", Bad);
            }
            if (light > 0) Line($"軽い出血{(light > 1 ? " ×" + light : "")}", Warn);
            if (fracture) Line(r == BodyRegion.Thorax ? "肋骨の骨折" : health.IsSplinted(r) ? "骨折(固定済み)" : "骨折", health.IsSplinted(r) ? TextDim : Warn);
            if (tq) Line("止血帯(出血が半分)", TextDim);
            if (lines == 0) sb.Append(hits > 0 ? $"被弾 {hits} 回" : "異常なし");
            regionLabels[r].text = sb.ToString();
        }

        // 体の状態
        float ratio = health.Ratio;
        // 血液は、失血レベルで大体だけ(正確な量は、本人には分からない)
        int level = health.BloodLossLevel;
        healthText.text = $"<size=18><color={Hex(TextDim)}>失血レベル　</color></size>{level}<size=18><color={Hex(TextDim)}> / 4</color></size>";
        healthFill.anchorMax = new Vector2(level / 4f, 1f);
        healthFill.GetComponent<Image>().color = level >= 3 ? Bad : level >= 2 ? Warn : Good;
        var st = new System.Text.StringBuilder();

        // 本人に分かることだけ(出血の速さ・体の中の出血・心拍数・診断名・残り時間は出さない)
        if (!health.IsAlive) st.Append($"<color={Hex(Bad)}>死亡</color>\n");
        else if (health.IsUnconscious) st.Append($"<color={Hex(Bad)}>意識がない</color>\n");
        st.Append(health.IsBleedingExternally
            ? $"出血　<color={Hex(Bad)}>あり</color>\n"
            : $"出血　<color={Hex(Text)}>なし</color>\n");

        float pain = health.EffectivePain;
        string painText = pain < 0.05f ? "なし" : pain < 0.35f ? "弱い" : pain < 0.7f ? "強い" : "激しい";
        st.Append($"痛み　<color={Hex(pain >= 0.35f ? Warn : Text)}>{painText}</color>");
        if (health.PainkillerEffect > 0.3f) st.Append("　鎮痛剤が効いている");
        st.Append('\n');
        if (health.TransfusionRemaining > 0f) st.Append($"輸血中　<color={Hex(Text)}>{(health.TransfusionRemaining > M_HalfBag() ? "袋に半分以上" : "袋に少し")}</color>\n");
        statusText.text = st.ToString();

        bool usingItem = medic != null && medic.IsUsing;
        usingBar.gameObject.SetActive(usingItem);
        if (usingItem)
        {
            usingFill.anchorMax = new Vector2(medic.Progress, 1f);
            usingText.text = $"使用中: {medic.CurrentName}{(medic.CurrentTarget.HasValue ? "(" + RegionName(medic.CurrentTarget.Value) + ")" : "")}";
        }
        targetText.text = selectedRegion.HasValue ? $"使う部位: {RegionName(selectedRegion.Value)}" : "使う部位: 自動";

        // 医療アイテムの一覧(使える状態が変わったときだけ、作り直す)
        string sig = MedicalSignature();
        if (dirty || sig != medicalSignature) RebuildMedicalList(sig);
    }

    /// <summary>輸血用血液の袋の半分の量(袋の残りを、見た目で大体だけ出すため)</summary>
    private float M_HalfBag() => health.Medical.bloodBagAmount * 0.5f;

    private string MedicalSignature()
    {
        var sb = new System.Text.StringBuilder();
        PlayerInventory inv = Inventory;
        if (inv != null)
            foreach (PlayerInventory.Stack s in inv.Slots)
                if (s.item is MedicalItemDef m) sb.Append(m.GetInstanceID()).Append(':').Append(inv.Count(m)).Append(':').Append(medic != null && medic.CanUse(m, m.NeedsTarget ? selectedRegion : null)).Append(',');
        sb.Append(medic != null && medic.IsUsing).Append(medic != null ? medic.bandageCount : 0).Append(selectedRegion);
        return sb.ToString();
    }

    private void RebuildMedicalList(string sig)
    {
        medicalSignature = sig;
        ClearChildren(medicalList);
        PlayerInventory inv = Inventory;
        var seen = new HashSet<MedicalItemDef>();
        int rows = 0;
        if (inv != null)
            foreach (PlayerInventory.Stack s in inv.Slots)
            {
                if (!(s.item is MedicalItemDef m) || !seen.Add(m)) continue;
                MedicalRow(m, inv.Count(m));
                rows++;
            }
        // インベントリに医療アイテムが無いときは、前のとおりの包帯の数
        if (rows == 0 && medic != null && medic.bandageCount > 0)
        {
            MedicalRow(null, medic.bandageCount);
            rows++;
        }
        if (rows == 0)
        {
            var r = Rect("Empty", medicalList, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            r.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
            Label(r, "医療アイテムがありません", 18, TextDim, TextAlignmentOptions.Left);
        }
    }

    private void MedicalRow(MedicalItemDef item, int count)
    {
        var r = Rect("Row", medicalList, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        r.gameObject.AddComponent<LayoutElement>().preferredHeight = 58f;
        Panel_(r, Slot);
        string name = item != null ? item.displayName : "包帯";
        string effect = item != null ? item.EffectText : "出血を止める";
        Label(Rect("Name", r, Vector2.zero, Vector2.one, new Vector2(16f, 0f), new Vector2(-140f, 0f)),
            $"<color={Hex(Text)}><b>{name}</b>　×{count}</color>\n<size=15>{effect}</size>", 18, TextDim, TextAlignmentOptions.Left);

        bool canUse;
        if (medic == null || health == null) canUse = false;
        else if (item != null) canUse = medic.CanUse(item, item.NeedsTarget ? selectedRegion : null);
        else canUse = !medic.IsUsing && health.IsAlive && !health.IsUnconscious
                      && (selectedRegion.HasValue ? health.RegionNeedsBandage(selectedRegion.Value) : health.WorstBandageRegion() != null);
        if (!canUse) return;   // 使えないときは、ボタンを出さない(押せない物をボタンに見せない)
        SmallButton(r, "使う", new Vector2(1f, 0.5f), new Vector2(-124f, -20f), new Vector2(108f, 40f), () =>
        {
            if (medic == null) return;
            if (item != null) medic.TryUse(item, item.NeedsTarget ? selectedRegion : null);
            else medic.TryStartBandage();
            dirty = true;
        });
    }
}
