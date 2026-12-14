using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.UI;

/// <summary>
/// インベントリの画面の 1 ページ目: 銃のカスタム。
///  ・真ん中に、今の銃(アタッチメント付き)を立体で見せる。ドラッグで回し、ホイールで寄る
///  ・下に、アタッチメントの場所の枠(上のレール・銃口・下のレール・左右のレール)。押すと、インベントリにある、付けられるものの一覧が出る。
///    外したものは、インベントリに戻る。ソケットが無い場所は「NONE」で、押せない。上のレールは、スライダーで前後にずらせる(位置は銃の立体で見る)
/// </summary>
public partial class InventoryScreen
{
    private TextMeshProUGUI weaponTitle, weaponSubtitle;
    private RawImage previewImage;
    private RectTransform popup;
    private readonly Dictionary<AttachmentSlot, SlotView> slotViews = new Dictionary<AttachmentSlot, SlotView>();
    private string weaponSignature;

    // 立体の銃
    private GameObject previewRoot, previewModel;
    private Camera previewCamera;
    private RenderTexture previewTexture;
    private float yaw = 90f, pitch = 8f, zoom = 1f;
    private Bounds previewBounds;

    private class SlotView
    {
        public AttachmentSlot slot;
        public Image background;
        public TextMeshProUGUI label, item;
        public Button button;
        public Slider rail;
        public TextMeshProUGUI railText;
    }

    private void BuildWeaponPage(RectTransform page)
    {
        weaponTitle = Label(Rect("Title", page, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -50f), new Vector2(0f, 0f)),
            "", 32, Text, TextAlignmentOptions.TopLeft, FontStyles.Bold);
        weaponSubtitle = Label(Rect("Sub", page, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -50f), new Vector2(0f, 0f)),
            "", 16, TextDim, TextAlignmentOptions.TopRight);

        var view = Rect("Preview", page, Vector2.zero, Vector2.one, new Vector2(0f, 260f), new Vector2(0f, -60f));
        Panel_(view, Panel);
        previewImage = Rect("Image", view, Vector2.zero, Vector2.one, new Vector2(3f, 3f), new Vector2(-3f, -3f)).gameObject.AddComponent<RawImage>();
        var input = previewImage.gameObject.AddComponent<PointerInput>();
        input.onDrag = d => { yaw += d.x * 0.3f; pitch = Mathf.Clamp(pitch - d.y * 0.3f, -60f, 60f); };
        input.onScroll = s => { zoom = Mathf.Clamp(zoom * (s > 0f ? 0.9f : 1.1f), 0.4f, 2.5f); };
        input.onClick = ClosePopup;
        Label(Rect("PreviewHint", view, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(14f, 8f), new Vector2(-14f, 34f)),
            "ドラッグで回転", 15, TextDim, TextAlignmentOptions.BottomRight);

        var slots = Rect("Slots", page, Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 240f));
        var layout = slots.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 14f;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = true;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        foreach (AttachmentSlot s in WeaponSystem.AllSlots) slotViews[s] = BuildSlot(slots, s);
    }

    private SlotView BuildSlot(RectTransform parent, AttachmentSlot slot)
    {
        var v = new SlotView { slot = slot };
        var box = Rect(slot.ToString(), parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        v.background = Panel_(box, Slot);
        v.button = box.gameObject.AddComponent<Button>();
        var colors = v.button.colors;
        colors.highlightedColor = new Color(1.3f, 1.3f, 1.3f, 1f);
        colors.disabledColor = Color.white;
        v.button.colors = colors;
        v.button.onClick.AddListener(() => OpenAttachmentPopup(v));

        v.label = Label(Rect("Label", box, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(14f, -42f), new Vector2(-14f, -10f)),
            SlotLabel(slot), 16, TextDim, TextAlignmentOptions.TopLeft, FontStyles.Bold);
        v.item = Label(Rect("Item", box, Vector2.zero, Vector2.one, new Vector2(12f, 52f), new Vector2(-12f, -44f)),
            "", 22, Text, TextAlignmentOptions.Center, FontStyles.Bold, true);

        if (slot == AttachmentSlot.TopRail)
        {
            v.rail = RailSlider(box);
            v.railText = Label(Rect("RailText", box, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(14f, -42f), new Vector2(-14f, -10f)),
                "", 15, TextDim, TextAlignmentOptions.TopRight);
        }
        return v;
    }

    /// <summary>上のレールの位置のスライダー(左 = 後ろ、右 = 前。溝ごとに止まる)</summary>
    private Slider RailSlider(RectTransform box)
    {
        var root = Rect("Rail", box, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(16f, 12f), new Vector2(-16f, 40f));
        var track = Rect("Track", root, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0f, -2f), new Vector2(0f, 2f));
        Img(track.gameObject, Line);
        var area = Rect("HandleArea", root, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-8f, 0f));
        var handle = Rect("Handle", area, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(-8f, 2f), new Vector2(8f, -2f));
        var handleImg = Img(handle.gameObject, Text);
        handleImg.sprite = RoundedSprite();
        handleImg.type = Image.Type.Sliced;
        var slider = root.gameObject.AddComponent<Slider>();
        // 推奨の位置の印(細い縦線)
        var mark = Rect("Mark", area, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(-1f, 4f), new Vector2(1f, -4f));
        Img(mark.gameObject, TextDim).raycastTarget = false;
        mark.SetAsFirstSibling();   // つまみの下に描く
        slider.handleRect = handle;
        slider.targetGraphic = handleImg;
        slider.direction = Slider.Direction.LeftToRight;
        slider.wholeNumbers = false;   // 無段階
        slider.minValue = 0f;
        slider.onValueChanged.AddListener(value =>
        {
            if (!weapons.SetTopRailPosition(value)) return;
            railPreviewPending = true;   // 立体は、少し間を空けて作り直す(ドラッグ中に毎回作り直すと重い)
            RefreshRailText();
        });
        return slider;
    }

    private static string SlotLabel(AttachmentSlot s) => s switch
    {
        AttachmentSlot.TopRail => "上レール",
        AttachmentSlot.Muzzle => "銃口",
        AttachmentSlot.UnderRail => "下レール",
        AttachmentSlot.SideRailLeft => "左レール",
        _ => "右レール",
    };

    // ================================================================
    // 書き直す
    // ================================================================

    private bool railPreviewPending;
    private float railPreviewAt;

    /// <summary>上のレールの位置の表示(後端から何 mm。位置の調整の前のずれも含む)</summary>
    private void RefreshRailText()
    {
        if (slotViews.TryGetValue(AttachmentSlot.TopRail, out SlotView v) && v.railText != null)
        {
            v.railText.text = $"後端から {weapons.TopRailDisplayPosition * 1000f:0} mm(推奨 {weapons.TopRailRecommendedDisplayPosition * 1000f:0} mm)";
            // 推奨の位置の印を、スライダーの上の同じ割合の所へ
            var mark = v.rail.handleRect != null ? v.rail.handleRect.parent.Find("Mark") as RectTransform : null;
            float length = weapons.TopRailLength;
            if (mark != null && length > 0f)
            {
                float t = Mathf.Clamp01(weapons.TopRailRecommendedPosition / length);
                mark.anchorMin = new Vector2(t, 0f);
                mark.anchorMax = new Vector2(t, 1f);
            }
        }
    }

    private void RefreshWeaponPageIfChanged()
    {
        if (railPreviewPending && Time.unscaledTime >= railPreviewAt)
        {
            railPreviewPending = false;
            railPreviewAt = Time.unscaledTime + 0.1f;
            RebuildPreview();
        }
        if (seenAttachmentVersion != weapons.AttachmentVersion)
        {
            seenAttachmentVersion = weapons.AttachmentVersion;   // 付け外しの動作が済んだ: 立体の銃を作り直す
            RebuildPreview();
            dirty = true;
        }
        string sig = $"{weapons.CurrentIndex}|{weapons.CanModify}|{weapons.State}";
        if (dirty || sig != weaponSignature) RefreshWeaponPage();
    }

    private int seenAttachmentVersion;

    private void RefreshWeaponPage()
    {
        weaponSignature = $"{weapons.CurrentIndex}|{weapons.CanModify}|{weapons.State}";
        WeaponDef b = weapons.BaseWeaponData;
        if (b == null) return;
        weaponTitle.text = string.IsNullOrEmpty(b.weaponName) ? b.name : b.weaponName;
        weaponSubtitle.text = weapons.CanModify ? "" : $"<color=#c2443b>{weapons.ModifyBlockedReason}</color>";

        foreach (SlotView v in slotViews.Values)
        {
            bool available = weapons.CurrentSlotAvailable(v.slot);
            AttachmentDef a = weapons.GetAttachment(v.slot);
            v.button.interactable = available && weapons.CanModify;
            v.background.color = !available ? SlotDisabled : a != null ? SlotFilled : Slot;
            v.label.color = available ? TextDim : new Color(0.3f, 0.3f, 0.3f, 1f);
            v.item.text = !available ? "<color=#444444>なし</color>" : a != null ? a.displayName : "<color=#707070>空き</color>";
            if (v.slot == AttachmentSlot.TopRail)
            {
                bool movable = available && a != null && weapons.CanModify;
                v.rail.gameObject.SetActive(movable);
                if (movable)
                {
                    v.rail.maxValue = Mathf.Max(weapons.TopRailLength, 0.001f);
                    v.rail.SetValueWithoutNotify(weapons.TopRailPosition);
                }
                v.railText.gameObject.SetActive(available && a != null);
                RefreshRailText();
            }
        }
    }

    // ================================================================
    // 一覧(インベントリにある、付けられるもの)
    // ================================================================

    private void BuildPopup()
    {
        popup = Rect("Popup", root, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
        popup.pivot = new Vector2(0f, 0f);
        Panel_(popup, new Color(0.08f, 0.08f, 0.08f, 1f)).raycastTarget = true;
        var pl = popup.gameObject.AddComponent<VerticalLayoutGroup>();
        pl.padding = new RectOffset(8, 8, 8, 8);
        pl.spacing = 4f;
        pl.childControlHeight = true;
        pl.childControlWidth = true;
        pl.childForceExpandHeight = false;
        popup.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        popup.gameObject.SetActive(false);
    }

    private void OpenAttachmentPopup(SlotView v)
    {
        ClosePopup();
        if (!weapons.CurrentSlotAvailable(v.slot) || !weapons.CanModify) return;
        ClearChildren(popup);

        Label(PopupRow(34f), SlotLabel(v.slot), 15, TextDim, TextAlignmentOptions.Left, FontStyles.Bold);
        AttachmentDef current = weapons.GetAttachment(v.slot);
        if (current != null) PopupButton(current.displayName + " を外す", Bad, () => ChooseAttachment(v.slot, null));
        int shown = 0;
        var seen = new HashSet<ItemDef>();
        PlayerInventory inv = Inventory;
        if (inv != null)
            foreach (PlayerInventory.Stack s in inv.Slots)
            {
                if (!(s.item is AttachmentDef a) || a.slot != v.slot || !seen.Add(a)) continue;
                int count = inv.Count(a);
                PopupButton(count > 1 ? $"{a.displayName}　×{count}" : a.displayName, Text, () => ChooseAttachment(v.slot, a));
                shown++;
            }
        if (shown == 0 && current == null) Label(PopupRow(34f), "付けられるアイテムがありません", 18, TextDim, TextAlignmentOptions.Left);

        // 枠の上に出す
        var slotRect = (RectTransform)v.background.transform;
        Vector3[] corners = new Vector3[4];
        slotRect.GetWorldCorners(corners);
        popup.gameObject.SetActive(true);
        popup.SetAsLastSibling();
        RectTransformUtility.ScreenPointToLocalPointInRectangle(root, corners[1], null, out Vector2 local);
        popup.anchorMin = popup.anchorMax = new Vector2(0.5f, 0.5f);
        popup.anchoredPosition = local + new Vector2(0f, 8f);
        popup.sizeDelta = new Vector2(Mathf.Max(slotRect.rect.width, 320f), popup.sizeDelta.y);
    }

    private RectTransform PopupRow(float height)
    {
        var r = Rect("Row", popup, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        r.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
        return r;
    }

    private void PopupButton(string text, Color color, UnityEngine.Events.UnityAction onClick)
    {
        RectTransform r = PopupRow(40f);
        Panel_(r, Slot);
        var b = r.gameObject.AddComponent<Button>();
        var colors = b.colors;
        colors.highlightedColor = new Color(1.4f, 1.4f, 1.4f, 1f);
        b.colors = colors;
        b.onClick.AddListener(onClick);
        Label(Rect("Text", r, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f)), text, 19, color, TextAlignmentOptions.Left);
    }

    private void ChooseAttachment(AttachmentSlot slot, AttachmentDef def)
    {
        ClosePopup();
        if (weapons.SetAttachment(slot, def)) RebuildPreview();
        RefreshWeaponPage();
    }

    private void ClosePopup()
    {
        if (popup != null) popup.gameObject.SetActive(false);
    }

    // ================================================================
    // 立体の銃
    // ================================================================

    private void SetPreviewActive(bool on)
    {
        if (previewRoot != null) previewRoot.SetActive(on);
    }

    private void DestroyPreview()
    {
        if (previewTexture != null) { previewTexture.Release(); Destroy(previewTexture); }
        if (previewRoot != null) Destroy(previewRoot);
    }

    private void RebuildPreview()
    {
        if (previewRoot == null)
        {
            previewRoot = new GameObject("InventoryWeaponPreview");
            previewRoot.transform.position = previewPosition;
            var camGo = new GameObject("PreviewCamera");
            camGo.transform.SetParent(previewRoot.transform, false);
            previewCamera = camGo.AddComponent<Camera>();
            previewCamera.cullingMask = 1 << previewLayer;
            previewCamera.nearClipPlane = 0.02f;
            previewCamera.farClipPlane = 20f;
            previewCamera.fieldOfView = 25f;
            var hd = camGo.AddComponent<HDAdditionalCameraData>();
            hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
            hd.backgroundColorHDR = new Color(0.09f, 0.09f, 0.09f, 1f);
            hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            hd.customRenderingSettings = true;
            void Off(FrameSettingsField f)
            {
                hd.renderingPathCustomFrameSettings.SetEnabled(f, false);
                hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)f] = true;
            }
            Off(FrameSettingsField.MotionBlur);
            Off(FrameSettingsField.DepthOfField);
            Off(FrameSettingsField.Volumetrics);
            Off(FrameSettingsField.AtmosphericScattering);
            Off(FrameSettingsField.ChromaticAberration);
            Off(FrameSettingsField.Vignette);
            Off(FrameSettingsField.FilmGrain);
            Off(FrameSettingsField.LensDistortion);

            // 銃を照らす明かり(近くだけ。遠い地面には届かない)
            var lightGo = new GameObject("PreviewLight");
            lightGo.transform.SetParent(previewRoot.transform, false);
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = 6f;
            l.lightUnit = LightUnit.Lumen;
            l.intensity = 20000f;
            l.shadows = LightShadows.None;
            lightGo.transform.localPosition = new Vector3(1.2f, 1.2f, -0.6f);
        }
        previewRoot.SetActive(true);
        if (previewModel != null) Destroy(previewModel);
        previewModel = weapons.BuildPreviewModel(previewRoot.transform, previewLayer);
        previewBounds = new Bounds(previewRoot.transform.position, Vector3.one * 0.5f);
        if (previewModel != null)
        {
            bool first = true;
            foreach (Renderer r in previewModel.GetComponentsInChildren<Renderer>())
            {
                if (r.name == "ScopeLens") continue;
                if (first) { previewBounds = r.bounds; first = false; }
                else previewBounds.Encapsulate(r.bounds);
            }
        }
        Canvas.ForceUpdateCanvases();
        EnsureTexture();
        previewCamera.targetTexture = previewTexture;
        previewImage.texture = previewTexture;
        UpdatePreviewCamera();
    }

    private void EnsureTexture()
    {
        UnityEngine.Rect rect = previewImage.rectTransform.rect;
        float scale = canvas.scaleFactor;
        int w = Mathf.Clamp(Mathf.RoundToInt(rect.width * scale), 256, 4096);
        int h = Mathf.Clamp(Mathf.RoundToInt(rect.height * scale), 256, 4096);
        if (previewTexture != null && previewTexture.width == w && previewTexture.height == h) return;
        if (previewTexture != null) { previewTexture.Release(); Destroy(previewTexture); }
        previewTexture = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "InventoryWeaponPreview", antiAliasing = 1 };
        previewTexture.Create();
    }

    private void UpdatePreviewCamera()
    {
        if (previewCamera == null) return;
        Vector3 center = previewBounds.center;
        float radius = Mathf.Max(previewBounds.extents.magnitude, 0.1f);
        float aspect = previewTexture != null ? previewTexture.width / (float)previewTexture.height : 2f;
        previewCamera.aspect = aspect;
        // 銃の全体が、画面の幅に入る距離
        float halfFovH = Mathf.Atan(Mathf.Tan(previewCamera.fieldOfView * 0.5f * Mathf.Deg2Rad) * aspect);
        float halfFov = Mathf.Min(previewCamera.fieldOfView * 0.5f * Mathf.Deg2Rad, halfFovH);
        float dist = radius / Mathf.Sin(halfFov) * 0.9f * zoom;
        Transform model = previewModel != null ? previewModel.transform : previewRoot.transform;
        Quaternion q = model.rotation * Quaternion.Euler(pitch, -yaw, 0f);
        Vector3 pos = center + q * (Vector3.forward * -dist);
        previewCamera.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(center - pos, model.up));
        previewCamera.farClipPlane = dist + radius * 2f + 1f;
    }
}
