using UnityEngine;

/// <summary>
/// 体の設定(データアセット: ISA/Data/BodyData)。当たった弾の強さ(弾薬データ)で、体がどうなるかを決める。
/// 血液・出血の速さ・重い弾の衝撃・防具ごしの衝撃・骨折・痛み・落下と、けがによる体の動き(遅くなる・ぶれる・よろめく)。
/// 手当て(包帯・止血帯・添え木・鎮痛剤・輸血)の効き目は、医療データ(MedicalData)。
/// 再生中に書き換えると、すぐ効く。Health の Body が空なら、エディタでは ISA/Data から自動で探す(ゲームを書き出すときは入れる)。
/// プレイヤーとボットで、別のデータを入れてもよい。
/// </summary>
[CreateAssetMenu(menuName = "FPS/Body Data", fileName = "BodyData")]
public class BodyDef : ScriptableObject
{
    [Header("=== 血液 ===")]
    [Tooltip("血液の量。100 = 満タン(大人の約 5000 mL)。ほかの血液・出血の値は、この量に対しての値")]
    [Min(1f)] public float bloodVolume = 100f;
    [Tooltip("血液がこの割合以下で、ショック(走れない・遅い・ぶれる・視界が暗い)。30% を失った状態")]
    [Range(0.3f, 0.95f)] public float shockRatio = 0.7f;
    [Tooltip("血液がこの割合以下で、意識を失う。40% を失った状態")]
    [Range(0.2f, 0.9f)] public float unconsciousRatio = 0.6f;
    [Tooltip("血液がこの割合以下で、死亡。60% を失った状態")]
    [Range(0.1f, 0.8f)] public float deathRatio = 0.4f;
    [Tooltip("当たった瞬間に失う血液(5.56mm の胸のとき)。実際の銃創では少ない。倒れるかどうかは、下の「当たった場所で倒れる」で決まる。" +
             "弱い弾(重さ 1 未満)は重さに比例、強い弾は下の Impact Severity Power 乗で増える")]
    [Min(0f)] public float impactBloodLoss = 0.8f;
    [Tooltip("強い弾(重さ 1 以上)で、当たった瞬間に失う血液が増える速さ(重さの何乗か)。2 にすると強い弾がとても強くなる")]
    [Range(1f, 2f)] public float impactSeverityPower = 1.5f;
    [Tooltip("1 発で、当たった瞬間に失う血液の上限。即死は頭だけにするため、死亡(血液の 60% を失う)より少なくする")]
    [Min(0f)] public float impactBloodLossMax = 50f;

    [Header("=== 出血(1 秒あたりに失う血液。血液 100 に対して) ===")]
    public bool bleedingEnabled = true;
    [Tooltip("軽い出血")]
    [Min(0f)] public float lightBleedRate = 0.03f;
    [Tooltip("胴体(胸・腹)の重い出血")]
    [Min(0f)] public float heavyBleedRate = 0.14f;
    [Tooltip("脚の重い出血(太ももの動脈など)。手当てしないと、2 分ほどで意識を失う")]
    [Min(0f)] public float legArterialRate = 0.36f;
    [Tooltip("腕の重い出血")]
    [Min(0f)] public float armArterialRate = 0.2f;
    [Tooltip("首の重い出血(止血帯は使えない)")]
    [Min(0f)] public float neckArterialRate = 0.4f;
    [Tooltip("軽い出血が、自然に止まるまでの時間(秒)")]
    [Min(1f)] public float lightBleedDuration = 90f;
    [Tooltip("出血が起きる確率の全体の倍率")]
    [Min(0f)] public float bleedChanceScale = 1f;

    [Header("=== 重い弾(衝撃) ===")]
    [Tooltip("この重さから、胴・首への被弾で、意識を失うことがある(1 = 5.56mm の胴体)")]
    [Min(0.5f)] public float traumaKnockoutStart = 1.8f;
    [Tooltip("この重さで、胴・首への被弾で、ほぼ必ず意識を失う")]
    [Min(0.5f)] public float traumaKnockoutCertain = 4f;
    [Tooltip("胴(胸・腹・首)への被弾のショックで倒れている時間(秒)。重い弾の衝撃・防具ごしの衝撃・痛みと衝撃で倒れたとき。" +
             "重症度で x(軽い)〜 y(重い)の間になる")]
    public Vector2 traumaKnockoutDuration = new Vector2(30f, 120f);
    [Tooltip("重症度: この弾の重さが x で軽い、y で重い(5.56mm の胸 = 1)")]
    public Vector2 torsoShockSeverity = new Vector2(0.5f, 3f);
    [Tooltip("重症度のうち、失った血液の量で決まる割合(0〜1)。血液が減っているほど、長く倒れる(意識を失う量で最大)")]
    [Range(0f, 1f)] public float torsoShockBloodWeight = 0.4f;
    [Tooltip("胸への被弾で、心臓・大きな血管が壊れる(手当てできない大出血)ことが起き始める重さ")]
    [Min(0.5f)] public float fatalTraumaStart = 3f;
    [Tooltip("胸への被弾で、ほぼ必ず心臓・大きな血管が壊れる重さ")]
    [Min(0.5f)] public float fatalTraumaCertain = 6f;
    [Tooltip("心臓・大きな血管が壊れたときの出血(1 秒あたり)。手当てでは止まらない")]
    [Min(0f)] public float fatalTraumaBleedRate = 1.2f;
    [Tooltip("腕・脚への被弾で、骨折が必ず起きる重さ")]
    [Min(0.5f)] public float limbShatterSeverity = 2.5f;

    [Header("=== 当たった場所で倒れる(確率は 5.56mm 1 発あたり) ===")]
    [Tooltip("ここの確率は、弾薬のレベル(傷の重さ)で上がる: 1 −(1 − 確率)^重さ。" +
             "例: 確率 10% なら、9mm(0.6)6%・5.56mm 10%・7.62×51mm(1.6)16%・.338(2.6)24%・.50(6)47%")]
    public bool vitalHitsEnabled = true;
    [Tooltip("胸: 心臓に当たる確率。血圧が一気に下がり、十数秒で意識を失う")]
    [Range(0f, 1f)] public float heartChance = 0.1f;
    [Tooltip("心臓の出血(1 秒あたり。手当てでは止まらない)。2.6 で、約 15 秒で意識を失い、さらに 8 秒ほどで死亡")]
    [Min(0f)] public float heartBleedRate = 2.6f;
    [Tooltip("胸・腹: 大きな血管(大動脈・肺の付け根など)に当たる確率")]
    [Range(0f, 1f)] public float majorVesselChance = 0.12f;
    [Tooltip("大きな血管の出血(1 秒あたり。手当てでは止まらない)。1 で、約 40 秒で意識を失う")]
    [Min(0f)] public float majorVesselBleedRate = 1f;
    [Tooltip("胸・腹: 肺・肝臓などの臓器が傷つき、体の中で出血する確率")]
    [Range(0f, 1f)] public float organChance = 0.35f;
    [Tooltip("臓器の出血(1 秒あたり。手当てでは止まらない。輸血で持たせる)")]
    [Min(0f)] public float organBleedRate = 0.16f;
    [Tooltip("胸・腹: 背骨に当たる確率。その場で倒れて、動けなくなる(意識はあるが、戦えない)")]
    [Range(0f, 1f)] public float spineChance = 0.05f;
    [Tooltip("首: 背骨に当たる確率")]
    [Range(0f, 1f)] public float neckSpineChance = 0.25f;
    [Tooltip("痛みと衝撃で倒れる確率(痛みが最大のとき。痛みが 60% から上がり始める)。少しすると起き上がる")]
    [Range(0f, 1f)] public float painCollapseChance = 0.25f;
    [Tooltip("腕・脚への被弾で、痛みと衝撃で倒れている時間(秒)。x〜y の間でランダム。胴は上の Trauma Knockout Duration")]
    public Vector2 painCollapseDuration = new Vector2(8f, 25f);

    [Header("=== 貫通しなかった弾(防具ごしの衝撃) ===")]
    [Tooltip("胸: 伝わった重さが、この範囲で、肋骨が折れやすくなる(x = 起き始め、y = ほぼ確実)")]
    public Vector2 bluntRibFracture = new Vector2(0.3f, 1.2f);
    [Tooltip("頭(ヘルメット): 伝わった重さが、この範囲で、脳しんとうで気絶しやすくなる")]
    public Vector2 bluntConcussion = new Vector2(0.3f, 1.0f);
    [Tooltip("胴: 伝わった重さが、この範囲で、衝撃で気絶しやすくなる")]
    public Vector2 bluntKnockout = new Vector2(0.8f, 1.6f);
    [Tooltip("胴: 伝わった重さが、この範囲で、体の中の出血が起きやすくなる(内臓の損傷)")]
    public Vector2 bluntInternal = new Vector2(0.7f, 2f);
    [Tooltip("脳しんとうで気絶したときの時間(秒)。x〜y の間でランダム")]
    public Vector2 concussionDuration = new Vector2(5f, 20f);

    [Header("=== 骨折 ===")]
    [Tooltip("腕・脚に当たったとき、骨が折れる確率の倍率(部位ごとの確率に掛ける)")]
    [Min(0f)] public float fractureChanceScale = 1f;

    [Header("=== 痛み ===")]
    [Tooltip("5.56mm の胴体への被弾 1 発で増える痛み(0〜1)")]
    [Range(0f, 1f)] public float painPerHit = 0.35f;
    [Tooltip("痛みが引く速さ(1/秒)")]
    [Min(0f)] public float painDecay = 0.01f;
    [Tooltip("固定していない骨折があるとき、痛みが引ききらない下限")]
    [Range(0f, 1f)] public float fracturePain = 0.5f;

    [Header("=== 落下(落ちた高さ m) ===")]
    [Tooltip("これ以下の高さでは、けがをしない")]
    [Min(0f)] public float fallSafeHeight = 2f;
    [Tooltip("この高さで、脚の骨折がほぼ確実(片脚あたり 85%)。安全な高さから、だんだん起きやすくなる")]
    [Min(0.1f)] public float fallFractureHeight = 7f;
    [Tooltip("死亡が起き始める高さ")]
    [Min(0f)] public float fallDeathStartHeight = 6f;
    [Tooltip("半分の確率で死亡する高さ")]
    [Min(0.1f)] public float fallDeathHalfHeight = 15f;
    [Tooltip("ほぼ確実に死亡する高さ")]
    [Min(0.1f)] public float fallDeathCertainHeight = 25f;
    [Tooltip("この高さで、体の中の出血と、気絶(頭を打つ)が起きやすくなる(4m から、だんだん起きやすい)")]
    [Min(0.1f)] public float fallSevereHeight = 12f;
    [Tooltip("気絶したときに、意識が戻るまでの時間(秒)。x〜y の間でランダム")]
    public Vector2 knockoutDuration = new Vector2(10f, 40f);

    [Header("=== 骨折: 脚(移動の速さの倍率) ===")]
    [Range(0.2f, 1f)] public float legFractureSpeed = 0.55f;

    [Header("=== 骨折: 腕(銃のブレの倍率) ===")]
    public float armFractureSway = 2.2f;

    [Header("=== 被弾の衝撃(よろめき) ===")]
    [Tooltip("ダメージ 45 を超えた分の、よろめく時間(秒。ダメージ 45 あたり)。重い弾ほど長い")]
    public float stunPerDamage = 0.5f;
    [Tooltip("よろめく時間の上限(秒)")]
    public float stunMax = 2.5f;
    [Tooltip("よろめいている間の、銃のブレの倍率")]
    public float stunSway = 4f;
    [Tooltip("よろめいている間の、移動の速さの倍率")]
    [Range(0.1f, 1f)] public float stunSpeed = 0.4f;

    [Header("=== 肋骨の骨折(防具ごしの衝撃) ===")]
    [Tooltip("肋骨が折れているときの、スタミナの最大の割合(深く息ができない)")]
    [Range(0.2f, 1f)] public float ribFractureStaminaCap = 0.75f;
    [Tooltip("肋骨が折れているときの、呼吸ブレの倍率")]
    public float ribFractureBreathSway = 1.4f;

    [Header("=== 痛みの影響(体の動き) ===")]
    [Tooltip("痛み 1 のときの、銃のブレが増える割合(1 = 2 倍)")]
    public float painSwayBoost = 1f;
    [Tooltip("痛み 1 のとき、緊張が下がらない下限")]
    [Range(0f, 1f)] public float painStress = 0.6f;
    [Tooltip("血液を 15% 失ったときの、スタミナの最大の割合")]
    [Range(0.2f, 1f)] public float bloodLossStaminaCap = 0.85f;

    [Header("=== ショック(失血) ===")]
    [Range(0.2f, 1f)] public float criticalSpeedMultiplier = 0.85f;
    [Tooltip("ショックのとき、スタミナの最大が、何割になるか")]
    [Range(0.2f, 1f)] public float criticalStaminaCap = 0.7f;
    [Tooltip("ショックのときの、銃のブレの倍率")]
    public float criticalSwayMultiplier = 1.5f;
    [Tooltip("ショックのとき、ダッシュできない")]
    public bool criticalBlocksSprint = true;

    /// <summary>プロジェクトの体のデータ(ISA/Data)。無ければ、初めの値の仮のデータ(警告を出す)</summary>
    public static BodyDef Find() => DataAssets.Find<BodyDef>("体のデータ(BodyData)");
}
