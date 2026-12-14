using TMPro;
using UnityEngine;

public class FireModeHud : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI modeText;
    [SerializeField] private WeaponSystem weaponManager;

    void Start()
    {
        if (modeText == null)
            modeText = GetComponent<TextMeshProUGUI>();

        if (weaponManager == null)
            weaponManager = FindFirstObjectByType<WeaponSystem>();
    }

    void Update()
    {
        if (weaponManager == null || weaponManager.CurrentWeaponData == null)
        {
            modeText.text = "";
            return;
        }

        switch (weaponManager.CurrentFireMode)
        {
            case FireMode.SemiAuto:
                modeText.text = "SEMI";      // ★ 英語
                break;
            case FireMode.Burst:
                modeText.text = "BURST";     // ★ 英語
                break;
            case FireMode.FullAuto:
                modeText.text = "AUTO";      // ★ 英語（フル→AUTO）
                break;
            default:
                modeText.text = "";
                break;
        }
    }
}