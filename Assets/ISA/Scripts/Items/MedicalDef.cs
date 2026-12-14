using UnityEngine;

/// <summary>
/// 医療の設定(データアセット: ISA/Data/MedicalData)。手当てで何が、どれだけ治るかを決める。
/// 包帯の数・止血帯の効き・添え木・鎮痛剤・医療アイテムの使う時間・輸血。
/// けがそのもの(出血の速さ・骨折・痛み)は、体のデータ(BodyData)。
/// 再生中に書き換えると、すぐ効く。Health の Medical が空なら、エディタでは ISA/Data から自動で探す(ゲームを書き出すときは入れる)。
/// </summary>
[CreateAssetMenu(menuName = "FPS/Medical Data", fileName = "MedicalData")]
public class MedicalDef : ScriptableObject
{
    [Header("=== 包帯・止血帯 ===")]
    [Tooltip("軽い出血 1 つを止めるのに要る包帯の数")]
    [Min(1)] public int lightBandagesNeeded = 1;
    [Tooltip("重い出血 1 つを止めるのに要る包帯の数。1 つ巻くごとに、出血が少しずつ弱まる")]
    [Min(1)] public int heavyBandagesNeeded = 3;
    [Tooltip("止血帯を巻いた腕・脚の出血の倍率(0.5 = 半分の速さ)。止血帯では止まらない(包帯で止める)")]
    [Range(0f, 1f)] public float tourniquetBleedFactor = 0.5f;

    [Header("=== 添え木・止血帯の痛み、鎮痛剤 ===")]
    [Tooltip("添え木で固定した骨折の、痛みの下限")]
    [Range(0f, 1f)] public float splintedPain = 0.2f;
    [Tooltip("止血帯を巻いているときの、痛みの下限")]
    [Range(0f, 1f)] public float tourniquetPain = 0.3f;
    [Tooltip("鎮痛剤が効き始めるまでの時間(秒)")]
    [Min(0f)] public float painkillerOnset = 20f;
    [Tooltip("鎮痛剤が効いている時間(秒)")]
    [Min(1f)] public float painkillerDuration = 300f;
    [Tooltip("鎮痛剤が効いているとき、痛みを抑える割合")]
    [Range(0f, 1f)] public float painkillerStrength = 0.85f;

    [Header("=== 添え木・止血帯: 脚(移動の速さの倍率) ===")]
    [Range(0.2f, 1f)] public float legSplintedSpeed = 0.85f;
    [Range(0.2f, 1f)] public float legTourniquetSpeed = 0.8f;

    [Header("=== 添え木・止血帯: 腕(銃のブレの倍率) ===")]
    public float armSplintedSway = 1.4f;
    public float armTourniquetSway = 1.5f;

    [Header("=== 起こす(ほかの人が、気絶した人を起こす) ===")]
    [Tooltip("起こし終わるまでの時間(秒。キーを押し続ける)")]
    [Min(0.1f)] public float wakeTime = 4f;
    [Tooltip("起こせる距離(m)")]
    [Min(0.5f)] public float wakeRange = 2f;
    [Tooltip("倒れてから、この時間(秒)がたつまでは起こせない")]
    [Min(0f)] public float wakeMinDownTime = 5f;
    [Tooltip("胴への被弾のショック(痛みと衝撃・重い弾・防具ごしの衝撃)で倒れた人を起こせる")]
    public bool wakeFromShock = true;
    [Tooltip("腕・脚への被弾の、痛みと衝撃で倒れた人を起こせる")]
    public bool wakeFromPain = true;
    [Tooltip("脳しんとう(ヘルメットごしの被弾)で気絶した人を起こせる")]
    public bool wakeFromConcussion = false;
    [Tooltip("落下で頭を打って気絶した人を起こせる")]
    public bool wakeFromFall = false;
    // 失血(血液が意識を失う量より少ない)・背骨は、起こせない

    [Header("=== 医療アイテム(種類ごとの標準。アイテムのデータで 0 にしたものに使う)===")]
    [Tooltip("包帯を巻き終わるまでの時間(秒)")]
    [Min(0.1f)] public float bandageUseTime = 7f;
    [Tooltip("止血帯を巻き終わるまでの時間(秒)")]
    [Min(0.1f)] public float tourniquetUseTime = 5f;
    [Tooltip("鎮痛剤を飲み終わるまでの時間(秒)")]
    [Min(0.1f)] public float painkillerUseTime = 3f;
    [Tooltip("添え木を当て終わるまでの時間(秒)")]
    [Min(0.1f)] public float splintUseTime = 8f;
    [Tooltip("輸血の針を刺して、始めるまでの時間(秒)")]
    [Min(0.1f)] public float bloodBagUseTime = 10f;
    [Tooltip("輸血用血液 1 つで戻す血液の量(血液 100 に対して。10 = 約 500 mL)")]
    [Min(0f)] public float bloodBagAmount = 10f;
    [Tooltip("輸血用血液が全部入るまでの時間(秒)。入っている間も動ける")]
    [Min(1f)] public float bloodBagInfusionTime = 60f;

    [Header("=== 医療アイテムの一覧(参照用。持ち物は PlayerInventory)===")]
    [Tooltip("このゲームの医療アイテム。Tools → FPS → 医療データを作る で、5 種類を作って入れる")]
    public MedicalItemDef[] items;

    /// <summary>種類ごとの、使い終わるまでの標準の時間(秒)</summary>
    public float DefaultUseTime(MedicalKind kind) => kind switch
    {
        MedicalKind.Bandage => bandageUseTime,
        MedicalKind.Tourniquet => tourniquetUseTime,
        MedicalKind.Painkiller => painkillerUseTime,
        MedicalKind.Splint => splintUseTime,
        _ => bloodBagUseTime,
    };

    /// <summary>プロジェクトの医療データ(ISA/Data)。無ければ、初めの値の仮のデータ(警告を出す)</summary>
    public static MedicalDef Find() => DataAssets.Find<MedicalDef>("医療データ(MedicalData)");
}
