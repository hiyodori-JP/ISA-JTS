using UnityEngine;

/// <summary>
/// 弾種(通常弾・曳光弾・徹甲弾など)。マガジンの中の弾 1 発 1 発が、この弾種を持つ。
/// 置き場所: ISA/Data/Ammo(Resources は使わない)。
/// 今は、弾種を区別して持つ・撃つ順(後ろから入れた弾が先に出る)だけを扱う。
/// 倍率は、撃つ処理(Projectile)が使い始めたときに効く(段階 1 では未使用)。
/// </summary>
[CreateAssetMenu(menuName = "FPS/Ammo Type", fileName = "Ammo_New")]
public class AmmoTypeDef : ScriptableObject
{
    [Tooltip("表示名")]
    public string displayName = "FMJ";
    [Tooltip("マガジンの見た目・UI で使う色")]
    public Color tint = new Color(0.8f, 0.7f, 0.3f);

    [Header("=== 弾の性能(銃の値にかける倍率) ===")]
    [Tooltip("ダメージの倍率")]
    public float damageMultiplier = 1f;
    [Tooltip("初速の倍率")]
    public float velocityMultiplier = 1f;
    [Tooltip("貫通力の倍率")]
    public float penetrationMultiplier = 1f;

    [Header("=== 見た目 ===")]
    [Tooltip("曳光弾(光の筋が出る)。通常弾は false")]
    public bool tracer = false;
}
