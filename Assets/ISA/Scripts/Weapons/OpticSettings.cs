using System;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 光学機器(スコープ・ドットサイトなど)の設定。アタッチメントのデータ(AttachmentDef)の「光学機器」に入れる。
/// 付けると、武器データの写しの同じ名前の値を、これで置き換える(PIP スコープ・レティクル・明るさ・アイレリーフ・軽量化・スコープの中のボケ・ADS の FOV と感度)。
/// 光学機器を付けていない武器は、PIP スコープを使わない(アイアンサイト)。ADS の FOV と感度は、武器データの値
/// </summary>
[Serializable]
public class OpticSettings
{
    [Header("■ ADS(この照準器で構えたとき)")]
    [Tooltip("ADS中の視野角(度)")]
    public float adsFOV = 30f;
    [Tooltip("ADS中のマウス感度の倍率")]
    public float adsSensitivityMultiplier = 0.5f;

    [Header("■ PIPスコープ")]
    public bool usePipScope = false;
    [Tooltip("体感倍率(肉眼で見た大きさの何倍に見えるか)。0 より大きいと、レンズの見かけの大きさと目の距離から、スコープの視野角を自動で決める。プレイヤーのFOV設定に左右されない。0 なら下の pipScopeFOV を直接使う")]
    public float scopeMagnification = 4f;
    [Tooltip("倍率が 0 のときだけ使う、スコープ内の視野角(度)。小さいほど高倍率")]
    public float pipScopeFOV = 0f;
    [Tooltip("目がズレたときの映像のずれ。1 なら目と同じ向き(奥の円と一緒に動く)、-1 なら反対向き、0 なら動かない。奥の円や筒の内壁の動きは変わらない")]
    public float scopeImageShiftGain = 0.3f;
    [Tooltip("レンズの中で映像を見せる円の半径(レンズの幅に対する割合。0.5 = いっぱい)")]
    [Range(0.1f, 0.5f)] public float maskRadius = 0.5f;
    [Tooltip("スコープカメラの余白倍率(通常1.0)")]
    [Range(1f, 2f)] public float scopeOverscan = 1f;
    [Header("■ レティクル")]
    [Tooltip("未設定なら赤い十字を描く")]
    public Texture2D reticleTexture;
    [Tooltip("レティクルテクスチャの大きさ(1=マスク全体)")]
    public float reticleScale = 0.5f;
    [Tooltip("レティクルの明るさ")]
    public float reticleBrightness = 1f;
    [Tooltip("レティクルの位置を手動でずらす(UV。左右)")]
    public float reticleOffsetX = 0f;
    [Tooltip("レティクルの位置を手動でずらす(UV。上下)")]
    public float reticleOffsetY = 0f;
    [Header("■ スコープの明るさ")]
    [Tooltip("スコープ映像全体の明るさ。1.0=そのまま")]
    [Range(0f, 1.5f)] public float scopeBrightness = 0.9f;
    [Tooltip("周辺をどれだけ暗くするか(0=なし、1=縁が真っ黒)")]
    [Range(0f, 1f)] public float scopeEdgeDarkness = 1f;
    [Tooltip("周辺の暗がりが始まる位置(マスク半径比)")]
    [Range(0f, 1f)] public float scopeEdgeDarkStart = 0.5f;
    [Header("■ アイレリーフ・アイボックス・ケラレ")]
    [Tooltip("アイレリーフ(cm)。この照準器を覗くときの、目から照準の目印(SightPoint)までの距離。銃の位置は変えず、頭(カメラ)が前後して、この距離に合わせる" +
             "(照準器をどこに付けても、頭は必ずこの距離まで動く)。" +
             "目安: アイアンサイト 5〜8、ACOG 約 4〜5、ドットサイト 10〜20。スコープでは、見える円がいちばん大きくなる距離・倍率の基準にもなる")]
    [FormerlySerializedAs("adsSightDistance")]
    [Unit(UnitAttribute.Cm, "cm")] public float eyeRelief = 0.05f;
    [Tooltip("目が、上の Eye Relief からこの距離(cm)ズレると、見える円が最小になる")]
    [Unit(UnitAttribute.Cm, "cm")] public float scopeEyeReliefTolerance = 0.1f;
    [Tooltip("アイレリーフが最大にズレたときの、見える円の大きさ(割合)")]
    [Range(0.1f, 1f)] public float scopeEyeReliefMinScale = 0.4f;
    [Tooltip("ケラレが最大になる、目の横ズレ量(mm)")]
    [Unit(UnitAttribute.Mm, "mm")] public float scopeEyeBox = 0.01f;
    [Tooltip("目がずれたとき、影が広がる範囲の倍率。大きいほど、少しのずれでもレンズの広い範囲が黒くなる(1=従来、2=約2倍、4=ほぼ全面)")]
    [Range(0.5f, 4f)] public float scopeVignetteShiftGain = 2f;
    [Tooltip("ケラレの縁のぼかし")]
    [Range(0.01f, 0.5f)] public float scopeVignetteSoftness = 0.1f;
    [Tooltip("ケラレの濃さ")]
    [Range(0f, 1f)] public float scopeVignetteStrength = 1f;
    [Tooltip("射撃の反動による目のズレを、ケラレ・筒・アイレリーフにどれだけ反映するか。0=反動は影響しない、1=反動もそのまま影響する。連射でケラレが出すぎるときは下げる")]
    [Range(0f, 1f)] public float scopeRecoilEyeInfluence = 1f;
    [Header("■ 筒の奥行き(斜めから覗くと内壁に隠れる)")]
    [Tooltip("映像がレンズ板の奥にある距離(cm)")]
    [Unit(UnitAttribute.Cm, "cm")] public float scopeTubeDepth = 0.15f;
    [Tooltip("筒の内側(内壁)の色。初期値は真っ黒")]
    public Color scopeTubeColor = Color.black;
    [Tooltip("ケラレ(目が寄った側の縁の影)の色。筒の内側の色とは別。初期値は真っ黒。影は、この色へ向かって暗くなる")]
    public Color scopeVignetteColor = Color.black;
    [Header("■ 視差(任意。0ならレティクルは映像に固定)")]
    [Tooltip("視差の強さの倍率。0=無効(実物の多くのスコープと同じく、レティクルは映像に固定)。上げるとレティクルが映像に対してずれる。向きが逆なら負の値")]
    public float scopeParallaxGain = 0f;
    [Tooltip("視差がゼロになる距離(m)")]
    public float scopeParallaxFreeDistance = 100f;
    [Tooltip("視差によるレティクルのずれの上限(UV)。斜めから見たときに、レティクルが大きくずれすぎない")]
    public float scopeParallaxMax = 1f;
    [Header("■ スコープの映像の軽量化(スコープの映像は、世界をもう一度描くので、重い)")]
    [Tooltip("スコープのカメラが描く距離(m)。短いほど軽い。見える範囲より長くする(狙う最長距離)。草原など、遠くまで物が多い場所で効く")]
    public float scopeFarClip = 400f;
    [Tooltip("スコープの映像に、影をつけるか。切ると、とても軽くなるが、スコープの中の影が消える。草原などで重いときは、切る")]
    public bool scopeShadows = false;
    [Tooltip("オンなら、スコープの映像では、重い効果(SSAO・SSR・SSGI・ボリュームの霧と雲・コンタクトシャドウ・モーションブラー・サブサーフェス・デカール・屈折・ゆがみ・レンズフレア・色収差・フィルムグレイン・周辺減光など)を切る。スコープの中は小さいので、見た目の差は少ない")]
    public bool scopeLightEffects = true;
    [Tooltip("スコープの映像の解像度の倍率。1 なら、レンズが画面に映る大きさ(ピクセル)と同じ解像度で描く。上げるとくっきり・重い、下げるとぼやける・軽い")]
    [Range(0.25f, 2f)] public float scopeResolutionScale = 1f;
    [Tooltip("スコープの映像の解像度の上限(ピクセル。正方形の一辺)")]
    [Min(128)] public int scopeMaxResolution = 1024;
    [Tooltip("オンなら、スコープの映像のアンチエイリアスを、軽い FXAA にする(TAA と、そのための動きの情報を描かない)。オフなら、メインのカメラと同じ")]
    public bool scopeFastAntialiasing = true;
    [Tooltip("オンなら、スコープの映像のアンチエイリアスを切る(上の FXAA より優先)。映像の縁はギザギザになるが、TAA・FXAA による細かい揺れ・にじみは出ない")]
    public bool scopeNoAntialiasing = false;
    [Tooltip("スコープのカメラだけの LOD の倍率(Unity の LOD と、Foliage の草・木)。1 より小さいと、遠くの物を粗い形で描く(軽い)。拡大して見るので、下げすぎると粗さが目立つ")]
    [Range(0.3f, 2f)] public float scopeLodBias = 1f;
    [Tooltip("スコープのカメラだけの、地面の形の細かさ(FoliageSystem の Terrain Pixel Error)の倍率。1 より大きいと粗い(軽い)。" +
             "拡大して見るので、形のずれは画面の上では目立ちにくい")]
    [Range(0.5f, 4f)] public float scopeTerrainPixelErrorScale = 1.5f;

    [Header("■ スコープの映像(スコープカメラ)のボケ。スコープの中に映る、手前のもの(フロントサイトなど)がぼける")]
    [Tooltip("ぼけの強さ。0 でぼかさない、1 で最大。照準器がない武器では、関係ない")]
    [Range(0f, 1f)] public float adsBlurScopeStrength = 1f;
    [Tooltip("スコープのカメラからこの距離(m)より近いものは、最大のぼけ")]
    public float adsBlurScopeFullDistance = 0.5f;
    [Tooltip("スコープのカメラからこの距離(m)より遠いものは、ぼけない。上の距離より大きくする")]
    public float adsBlurScopeEndDistance = 0.8f;
}
