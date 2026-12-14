/// <summary>
/// 武器 1 丁の、付けているアタッチメント(場所ごと)と、上のレールの位置。
/// 付け外しは、WeaponSystem の動作(時間がかかる)を通して行う
/// </summary>
public class WeaponLoadout
{
    public readonly AttachmentDef[] attached = new AttachmentDef[WeaponSystem.AllSlots.Length];
    public float railPosition = -1f;   // 上のレールの位置(後端からの距離 m。−1 = 初めの位置)

    public AttachmentDef Get(AttachmentSlot slot) => attached[(int)slot];
    public void Set(AttachmentSlot slot, AttachmentDef def) => attached[(int)slot] = def;
}
