using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// インベントリの画面(Tab で開く・閉じる。Esc でも閉じる)。3 ページある(上のタブ、または 1・2・3 キーで切り替える):
///  1. 銃のカスタム(InventoryScreen.WeaponPage.cs): 立体の銃と、アタッチメントの枠。インベントリにあるアタッチメントを付け外しする
///  2. インベントリ(InventoryScreen.ItemsPage.cs): 持っているアイテムの枠と、選んだアイテムの説明。マガジン
///  3. 体(InventoryScreen.HealthPage.cs): 体のイラストに、部位ごとのけが・出血を出す。体力・心拍。医療アイテムを使える
/// 開いている間は、移動・視点・射撃などの操作が止まり、マウスのカーソルが出る(ゲームは止まらない)。
/// プレイヤー(WeaponSystem と同じオブジェクト)に付ける。無ければ WeaponSystem が付ける。画面は、実行時に自分で作る。
/// 画面の文字は日本語。TextMeshPro の初めのフォントには日本語の文字が無いので、Windows のフォント(游ゴシック UI など)から、実行時にフォントを作って使う
/// </summary>
public partial class InventoryScreen : MonoBehaviour
{
    [Tooltip("銃を映すためのレイヤー(ほかで使っていない番号。ViewmodelBlur は 29・30 を使う)")]
    [Range(8, 31)] public int previewLayer = 31;
    [Tooltip("銃を映す場所(ワールド座標)。地形や建物から離れた、空の高い所")]
    public Vector3 previewPosition = new Vector3(0f, 3000f, 0f);

    public bool IsOpen { get; private set; }
    /// <summary>今のページ(0 = 銃、1 = インベントリ、2 = 体)</summary>
    public int Page { get; private set; }

    // 色: 無彩色(灰色)だけ。色を付けるのは、危ないこと(出血・瀕死)だけ
    static readonly Color Bg = new Color(0.055f, 0.055f, 0.055f, 0.96f);
    static readonly Color Panel = new Color(0.09f, 0.09f, 0.09f, 1f);
    static readonly Color Slot = new Color(0.13f, 0.13f, 0.13f, 1f);
    static readonly Color SlotFilled = new Color(0.17f, 0.17f, 0.17f, 1f);
    static readonly Color SlotDisabled = new Color(0.07f, 0.07f, 0.07f, 1f);
    static readonly Color Line = new Color(0.2f, 0.2f, 0.2f, 1f);
    static readonly Color Text = new Color(0.88f, 0.88f, 0.88f, 1f);
    static readonly Color TextDim = new Color(0.55f, 0.55f, 0.55f, 1f);
    static readonly Color Accent = Text;
    static readonly Color Good = new Color(0.72f, 0.72f, 0.72f, 1f);
    static readonly Color Bad = new Color(0.76f, 0.26f, 0.23f, 1f);
    static readonly Color Warn = new Color(0.78f, 0.55f, 0.28f, 1f);

    static readonly string[] PageNames = { "銃", "インベントリ", "体" };

    private WeaponSystem weapons;
    private Health health;
    private BandageUser medic;
    private CombatCondition condition;
    private Canvas canvas;
    private RectTransform root;
    private readonly RectTransform[] pages = new RectTransform[3];
    private readonly Image[] tabImages = new Image[3];
    private readonly TextMeshProUGUI[] tabTexts = new TextMeshProUGUI[3];

    private CursorLockMode savedLock;
    private bool savedVisible;
    private bool dirty = true;
    private PlayerInventory subscribed;

    private PlayerInventory Inventory => weapons != null ? weapons.Inventory : GetComponent<PlayerInventory>();

    void Awake()
    {
        weapons = GetComponent<WeaponSystem>();
        health = GetComponent<Health>();
        medic = GetComponent<BandageUser>();
        condition = GetComponent<CombatCondition>();
    }

    void Update()
    {
        if (IsOpen && FpsInput.Unconscious) { SetOpen(false); return; }   // 意識を失ったら、閉じる
        bool toggle = FpsInput.InventoryPressed;
        Keyboard kb = Keyboard.current;
        if (IsOpen && kb != null && kb.escapeKey.wasPressedThisFrame) toggle = true;
        if (toggle) SetOpen(!IsOpen);
        if (!IsOpen) return;

        if (kb != null)
        {
            if (kb.digit1Key.wasPressedThisFrame) ShowPage(0);
            if (kb.digit2Key.wasPressedThisFrame) ShowPage(1);
            if (kb.digit3Key.wasPressedThisFrame) ShowPage(2);
        }

        if (Page == 0) { RefreshWeaponPageIfChanged(); UpdatePreviewCamera(); }
        else if (Page == 1) RefreshItemsPageIfChanged();
        else RefreshHealthPage();
        dirty = false;
    }

    void OnDisable()
    {
        if (IsOpen) SetOpen(false);
        if (subscribed != null) subscribed.Changed -= OnInventoryChanged;
    }

    void OnDestroy()
    {
        DestroyPreview();
        if (canvas != null) Destroy(canvas.gameObject);
    }

    private void OnInventoryChanged() => dirty = true;

    // ================================================================
    // 開く・閉じる・ページ
    // ================================================================

    public void SetOpen(bool open)
    {
        if (open == IsOpen) return;
        if (open && (weapons == null || weapons.CurrentWeaponData == null)) return;
        IsOpen = open;
        FpsInput.Blocked = open;
        if (open)
        {
            if (TryGetComponent(out FpsPlayer fpsPlayer)) fpsPlayer.ForceStopAiming();   // 開くときは、構えをやめる
            if (canvas == null) BuildUi();
            EnsureEventSystem();
            PlayerInventory inv = Inventory;
            if (inv != subscribed)
            {
                if (subscribed != null) subscribed.Changed -= OnInventoryChanged;
                subscribed = inv;
                if (inv != null) inv.Changed += OnInventoryChanged;
            }
            savedLock = Cursor.lockState;
            savedVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            canvas.gameObject.SetActive(true);
            dirty = true;
            ShowPage(Page, true);
        }
        else
        {
            ClosePopup();
            if (canvas != null) canvas.gameObject.SetActive(false);
            SetPreviewActive(false);
            Cursor.lockState = savedLock == CursorLockMode.None ? CursorLockMode.Locked : savedLock;
            Cursor.visible = savedVisible;
        }
    }

    public void ShowPage(int page, bool force = false)
    {
        page = Mathf.Clamp(page, 0, pages.Length - 1);
        if (page == Page && !force) return;
        Page = page;
        ClosePopup();
        for (int i = 0; i < pages.Length; i++)
        {
            pages[i].gameObject.SetActive(i == page);
            tabImages[i].color = i == page ? SlotFilled : Panel;
            tabTexts[i].color = i == page ? Accent : TextDim;
        }
        SetPreviewActive(page == 0);
        dirty = true;
        if (page == 0) { RebuildPreview(); RefreshWeaponPage(); }
        else if (page == 1) RefreshItemsPage();
        else RefreshHealthPage();
    }

    private static void EnsureEventSystem()
    {
        if (EventSystem.current != null) return;
        var go = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        DontDestroyOnLoad(go);
    }

    // ================================================================
    // 画面を作る
    // ================================================================

    private void BuildUi()
    {
        var cgo = new GameObject("InventoryScreen", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas = cgo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = cgo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        root = Rect("Root", cgo.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        Img(root.gameObject, Bg);

        // ---- 上: ページのタブ ----
        for (int i = 0; i < PageNames.Length; i++)
        {
            int index = i;
            var tab = Rect("Tab" + i, root, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(40f + i * 250f, -96f), new Vector2(270f + i * 250f, -36f));
            tabImages[i] = Img(tab.gameObject, Slot);
            tabImages[i].sprite = RoundedSprite();
            tabImages[i].type = Image.Type.Sliced;
            tab.gameObject.AddComponent<Button>().onClick.AddListener(() => ShowPage(index));
            tabTexts[i] = Label(Rect("Text", tab, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero),
                $"<size=16><color=#707070>{i + 1}</color></size>   {PageNames[i]}", 22, TextDim, TextAlignmentOptions.Center, FontStyles.Bold);
        }
        Label(Rect("Hint", root, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(40f, -96f), new Vector2(-40f, -36f)),
            "Tab: 閉じる", 16, TextDim, TextAlignmentOptions.Right);
        Img(Rect("Line", root, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(40f, -114f), new Vector2(-40f, -112f)).gameObject, Line);

        // ---- ページ ----
        for (int i = 0; i < pages.Length; i++)
            pages[i] = Rect(PageNames[i], root, Vector2.zero, Vector2.one, new Vector2(40f, 40f), new Vector2(-40f, -130f));
        BuildWeaponPage(pages[0]);
        BuildItemsPage(pages[1]);
        BuildHealthPage(pages[2]);
        BuildPopup();

        canvas.gameObject.SetActive(false);
    }

    // ================================================================
    // 部品を作る(全部のページで使う)
    // ================================================================

    private static RectTransform Rect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var r = (RectTransform)go.transform;
        r.SetParent(parent, false);
        r.anchorMin = anchorMin;
        r.anchorMax = anchorMax;
        r.offsetMin = offsetMin;
        r.offsetMax = offsetMax;
        return r;
    }

    private static Image Img(GameObject go, Color color)
    {
        var img = go.AddComponent<Image>();
        img.color = color;
        return img;
    }

    /// <summary>
    /// 文字。parent が空の(子も絵も文字も無い)枠なら、その枠に付ける。そうでなければ、中に枠を作って付ける。
    /// 初めは折り返さず、枠からはみ出す分は「…」にする(wrap = true なら、枠の幅で折り返す)
    /// </summary>
    private static TextMeshProUGUI Label(RectTransform parent, string text, float size, Color color, TextAlignmentOptions align, FontStyles style = FontStyles.Normal, bool wrap = false)
    {
        var r = parent.GetComponent<TextMeshProUGUI>() == null && parent.childCount == 0 && parent.GetComponent<Graphic>() == null
            ? parent : Rect("Text", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        var t = r.gameObject.AddComponent<TextMeshProUGUI>();
        TMP_FontAsset jp = JapaneseFont();
        if (jp != null) t.font = jp;
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.fontStyle = style;
        t.raycastTarget = false;
        t.richText = true;
        t.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        t.overflowMode = wrap ? TextOverflowModes.Truncate : TextOverflowModes.Ellipsis;
        return t;
    }

    private Button SmallButton(RectTransform parent, string text, Vector2 anchor, Vector2 offset, Vector2 size, UnityEngine.Events.UnityAction onClick)
    {
        var r = Rect("Btn" + text, parent, anchor, anchor, offset, offset + size);
        var img = Img(r.gameObject, new Color(0.22f, 0.23f, 0.22f, 1f));
        img.sprite = RoundedSprite();
        img.type = Image.Type.Sliced;
        var b = r.gameObject.AddComponent<Button>();
        var colors = b.colors;
        colors.highlightedColor = new Color(1.35f, 1.35f, 1.35f, 1f);
        colors.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.45f);   // 押せないときは、はっきり暗く
        b.colors = colors;
        b.onClick.AddListener(onClick);
        Label(r, text, 18, Text, TextAlignmentOptions.Center, FontStyles.Bold);
        return b;
    }

    private static Image Panel_(RectTransform r, Color color)
    {
        var img = Img(r.gameObject, color);
        img.sprite = RoundedSprite();
        img.type = Image.Type.Sliced;
        return img;
    }

    // ---- 日本語のフォント(Windows のフォントから、実行時に作る)----
    private static TMP_FontAsset japaneseFont;
    private static bool japaneseFontTried;
    private static readonly string[] JapaneseFontFamilies = { "Yu Gothic UI", "Meiryo UI", "Meiryo", "MS Gothic" };

    /// <summary>日本語の文字が出せるフォント。見つからなければ null(TextMeshPro の初めのフォントのまま。日本語は □ になる)</summary>
    private static TMP_FontAsset JapaneseFont()
    {
        if (japaneseFontTried) return japaneseFont;
        japaneseFontTried = true;
        foreach (string family in JapaneseFontFamilies)
        {
            try { japaneseFont = TMP_FontAsset.CreateFontAsset(family, "Regular"); }
            catch (System.Exception) { japaneseFont = null; }
            if (japaneseFont != null) { japaneseFont.name = family + " (InventoryScreen)"; break; }
        }
        if (japaneseFont == null) Debug.LogWarning("[InventoryScreen] 日本語のフォント(游ゴシック UI・メイリオなど)が見つからないので、日本語の文字が出ない");
        return japaneseFont;
    }

    // ---- 角の丸い四角と、円の絵(実行時に作る)----
    private static Sprite roundedSprite, circleSprite;

    private static Sprite RoundedSprite()
    {
        if (roundedSprite != null) return roundedSprite;
        const int size = 32, radius = 8;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "RoundedRect" };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(radius - x - 0.5f, x + 0.5f - (size - radius), 0f);
                float dy = Mathf.Max(radius - y - 0.5f, y + 0.5f - (size - radius), 0f);
                float a = Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        tex.Apply();
        roundedSprite = Sprite.Create(tex, new UnityEngine.Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        return roundedSprite;
    }

    private static Sprite CircleSprite()
    {
        if (circleSprite != null) return circleSprite;
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Circle" };
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(r - d)));
            }
        tex.Apply();
        circleSprite = Sprite.Create(tex, new UnityEngine.Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        return circleSprite;
    }

    /// <summary>子を全部消す。消す前に親から外す(Destroy はフレームの終わりなので、外さないと、同じフレームで作った新しい行と並んでしまう)</summary>
    private static void ClearChildren(Transform parent)
    {
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            Transform c = parent.GetChild(i);
            c.SetParent(null, false);
            Destroy(c.gameObject);
        }
    }

    private static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);

    /// <summary>マウス操作を受ける(ドラッグ・ホイール・クリック)</summary>
    private class PointerInput : MonoBehaviour, IDragHandler, IScrollHandler, IPointerClickHandler
    {
        public System.Action<Vector2> onDrag;
        public System.Action<float> onScroll;
        public System.Action onClick;
        public void OnDrag(PointerEventData e) => onDrag?.Invoke(e.delta);
        public void OnScroll(PointerEventData e) => onScroll?.Invoke(e.scrollDelta.y);
        public void OnPointerClick(PointerEventData e) { if (!e.dragging) onClick?.Invoke(); }
    }
}
