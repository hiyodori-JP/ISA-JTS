using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class MagazineHud : MonoBehaviour
{
    [Header("参照設定")]
    [SerializeField] private WeaponSystem weaponManager;
    [SerializeField] private GameObject magazineIconPrefab;
    [SerializeField] private Transform iconParent;
    [SerializeField] private float iconSpacing = 5f;

    private List<Image> iconImages = new List<Image>();

    void Start()
    {
        if (weaponManager == null)
            weaponManager = FindFirstObjectByType<WeaponSystem>();

        if (magazineIconPrefab == null)
        {
            Debug.LogError("MagazineIconPrefab が設定されていません！");
            return;
        }

        if (iconParent == null)
            iconParent = transform;

        if (iconParent.GetComponent<HorizontalLayoutGroup>() == null)
        {
            var layout = iconParent.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = iconSpacing;
            layout.childAlignment = TextAnchor.MiddleRight;  // 右寄せ
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
        }
        else
        {
            var layout = iconParent.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = iconSpacing;
            layout.childAlignment = TextAnchor.MiddleRight;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
        }
    }

    void Update()
    {
        if (weaponManager == null || weaponManager.CurrentWeaponData == null)
        {
            ClearIcons();
            return;
        }

        // リロード中は、アイコンを更新しない(マガジンが入れ替わる途中の状態を見せず、リロードが終わってから更新する)
        if (weaponManager.State == WeaponSystem.WeaponState.Reloading && iconImages.Count > 0) return;

        UpdateMagazineIcons();
    }

    void UpdateMagazineIcons()
    {
        var sortedMags = weaponManager.GetSortedMagazines();

        if (sortedMags.Count == 0)
        {
            ClearIcons();
            return;
        }

        // ★ Reverse() を削除（カレントが先頭＝左端になる）

        if (iconImages.Count != sortedMags.Count)
        {
            ClearIcons();

            foreach (var mag in sortedMags)
            {
                GameObject obj = Instantiate(magazineIconPrefab, iconParent);

                LayoutElement layoutElem = obj.GetComponent<LayoutElement>();
                if (layoutElem == null)
                    layoutElem = obj.AddComponent<LayoutElement>();
                layoutElem.preferredWidth = 30;
                layoutElem.preferredHeight = 40;

                RectTransform rect = obj.GetComponent<RectTransform>();
                if (rect != null)
                    rect.sizeDelta = new Vector2(30, 40);

                Image img = obj.GetComponent<Image>();
                if (img != null)
                    iconImages.Add(img);
            }
        }

        for (int i = 0; i < sortedMags.Count && i < iconImages.Count; i++)
        {
            iconImages[i].color = sortedMags[i].GetMagazineColor();

            // カレントマガジン（一番左）を強調
            if (i == 0)
                iconImages[i].transform.localScale = Vector3.one * 1.2f;
            else
                iconImages[i].transform.localScale = Vector3.one;
        }
    }

    void ClearIcons()
    {
        foreach (var img in iconImages)
        {
            if (img != null && img.gameObject != null)
                Destroy(img.gameObject);
        }
        iconImages.Clear();
    }
}