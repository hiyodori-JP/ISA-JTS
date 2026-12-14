using UnityEngine;

/// <summary>
/// 武器に付けたアタッチメントのモデルの印(WeaponSystem が付ける)。どのアタッチメントのデータのモデルかを覚える。
/// 照準の目印(SightPoint)が、どの照準器のものかを調べるのに使う
/// </summary>
public class AttachmentInstance : MonoBehaviour
{
    public AttachmentDef def;
}
