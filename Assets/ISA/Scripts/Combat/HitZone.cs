using UnityEngine;

public enum BodyPart
{
    Head, Neck, Chest, Stomach, Pelvis, UpperArm, LowerArm, Hand, UpperLeg, LowerLeg, Foot
}

/// <summary>体の大きな区分(インベントリの体の画面に使う)。腕と脚は、左右を分ける</summary>
public enum BodyRegion
{
    Head, Thorax, Stomach, LeftArm, RightArm, LeftLeg, RightLeg
}

/// <summary>
/// 体の部位ごとの当たり判定。コライダーのある骨に付ける(ラグドールのツールが、自動で付ける)。
/// 弾が当たったとき、このコンポーネントを調べて、damageMultiplier をダメージに掛ける。
/// </summary>
public class HitZone : MonoBehaviour
{
    public BodyPart part = BodyPart.Chest;
    [Tooltip("傷の重さの倍率(胸 1、手足 0.5〜0.8 などが目安。頭は、どの弾でも即死)")]
    public float damageMultiplier = 1f;

    /// <summary>部位の標準の倍率</summary>
    public static float DefaultMultiplier(BodyPart part)
    {
        switch (part)
        {
            case BodyPart.Head: return 3.0f;   // 5.56mm(45)×3 = 135 で、体力 100 を一撃で超える
            case BodyPart.Neck: return 1.5f;
            case BodyPart.Chest: return 1.0f;
            case BodyPart.Stomach: return 0.9f;
            case BodyPart.Pelvis: return 0.9f;
            case BodyPart.UpperArm: return 0.7f;
            case BodyPart.LowerArm: return 0.6f;
            case BodyPart.Hand: return 0.5f;
            case BodyPart.UpperLeg: return 0.8f;
            case BodyPart.LowerLeg: return 0.6f;
            case BodyPart.Foot: return 0.5f;
            default: return 1f;
        }
    }
}
