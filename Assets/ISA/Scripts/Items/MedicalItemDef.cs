using UnityEngine;

/// <summary>医療アイテムの種類</summary>
public enum MedicalKind
{
    /// <summary>包帯: 1 つで、軽い出血を 1 つ止める。重い出血は 3 つで止まる</summary>
    Bandage,
    /// <summary>止血帯: 腕・脚の出血を半分の速さにする(その腕・脚は、ぶれる・遅くなる。痛い)</summary>
    Tourniquet,
    /// <summary>鎮痛剤: 少しあとから、しばらく痛みを抑える</summary>
    Painkiller,
    /// <summary>添え木: 骨折した腕・脚を固定する</summary>
    Splint,
    /// <summary>輸血用血液: 失った血液を、時間をかけて戻す</summary>
    BloodBag,
}

/// <summary>
/// 医療アイテム 1 種類ぶんの設定。プロジェクトの右クリック → Create → FPS → Medical Item で作る。
/// 使うと、Use Time 秒かかって(その間は、走れない・伏せられない・移動が遅い)、種類ごとの手当てをする(Health)。
/// 部位を選んで使うもの(包帯・止血帯・添え木)は、インベントリの体の画面で部位を選ぶ。選ばなければ、いちばん必要な部位に使う。
/// H キーは、出血の手当て(腕・脚の重い出血に、まだ止血帯が無ければ止血帯、それ以外は包帯)を、インベントリから探して使う
/// </summary>
[CreateAssetMenu(menuName = "FPS/Medical Item", fileName = "NewMedicalItem")]
public class MedicalItemDef : ItemDef
{
    [Header("■ 医療")]
    [Tooltip("種類")]
    public MedicalKind kind = MedicalKind.Bandage;
    [Tooltip("使い終わるまでの時間(秒)。0 なら医療データ(MedicalData)の種類ごとの標準。" +
             "輸血は、針を刺して始めるまでの時間(血液は、その後、時間をかけて入る)")]
    [Min(0f)] public float useTime = 0f;
    [Tooltip("輸血: 1 つで戻す血液の量(血液 100 に対して)。0 なら医療データの標準")]
    [Min(0f)] public float bloodAmount = 0f;
    [Tooltip("輸血: 血液が全部入るまでの時間(秒)。0 なら医療データの標準")]
    [Min(0f)] public float infusionTime = 0f;

    /// <summary>使い終わるまでの時間(秒)</summary>
    public float UseTime => useTime > 0f ? useTime : MedicalDef.Find().DefaultUseTime(kind);
    /// <summary>輸血: 1 つで戻す血液の量(血液 100 に対して)</summary>
    public float BloodAmount => bloodAmount > 0f ? bloodAmount : MedicalDef.Find().bloodBagAmount;
    /// <summary>輸血: 血液が全部入るまでの時間(秒)</summary>
    public float InfusionTime => infusionTime > 0f ? infusionTime : MedicalDef.Find().bloodBagInfusionTime;

    public override ItemCategory Category => ItemCategory.Medical;

    /// <summary>部位を選んで使うアイテムか(包帯・止血帯・添え木)</summary>
    public bool NeedsTarget => kind == MedicalKind.Bandage || kind == MedicalKind.Tourniquet || kind == MedicalKind.Splint;

    /// <summary>効き目の短い説明(画面用)</summary>
    public string EffectText => kind switch
    {
        MedicalKind.Bandage => $"出血を止める(重い出血は {MedicalDef.Find().heavyBandagesNeeded} つ)",
        MedicalKind.Tourniquet => $"腕・脚の出血を {(1f - MedicalDef.Find().tourniquetBleedFactor) * 100f:0}% 遅くする",
        MedicalKind.Painkiller => "痛みを抑える",
        MedicalKind.Splint => "骨折を固定する",
        _ => $"血液を {BloodAmount:0} 戻す",
    };
}
