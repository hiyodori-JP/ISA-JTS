using UnityEngine;

/// <summary>アタッチメントを付ける場所。武器のプレハブに、場所ごとのソケット(目印)があるときだけ付けられる</summary>
public enum AttachmentSlot
{
    /// <summary>上のレール(スコープ・ドットサイトなど)。ソケット Socket_TopRail_Front(前端)と Socket_TopRail_Back(後端)の間の、好きな溝に付ける</summary>
    TopRail,
    /// <summary>銃口(サプレッサー・フラッシュハイダーなど)。ソケット Socket_Muzzle</summary>
    Muzzle,
    /// <summary>下のレール(フォアグリップなど)。ソケット Socket_UnderRail</summary>
    UnderRail,
    /// <summary>左のレール(ライト・レーザーなど)。ソケット Socket_SideRail_Left</summary>
    SideRailLeft,
    /// <summary>右のレール(ライト・レーザーなど)。ソケット Socket_SideRail_Right</summary>
    SideRailRight,
}

/// <summary>
/// アタッチメント 1 つぶんの設定。プロジェクトの右クリック → Create → FPS → Attachment で作る。
/// 付けると、モデルを武器のソケットに付け、性能の倍率を武器の値に掛ける(武器データそのものは書き換えない)。
/// </summary>
[CreateAssetMenu(menuName = "FPS/Attachment", fileName = "NewAttachment")]
public class AttachmentDef : ItemDef
{
    public override ItemCategory Category => ItemCategory.Attachment;

    [Header("■ 1. 基本")]
    [Tooltip("付ける場所")]
    public AttachmentSlot slot = AttachmentSlot.TopRail;
    [Tooltip("アタッチメントのモデル(プレハブ)")]
    public GameObject prefab;
    [Tooltip("アタッチメントのプレハブの中の、付け根の目印の名前。この目印を、武器のソケットに重ねる(位置と向き)。" +
             "無ければ、プレハブの原点を重ねる。目印の向き: 青(Z)= 銃口の向き、緑(Y)= レールの面から外へ")]
    public string mountPointName = "Socket_MountPoint";
    [Tooltip("モデルの大きさの倍率(武器の大きさには、自動で合わせる)")]
    [Min(0.001f)] public float scale = 1f;

    [Header("■ 1a. 付け外し(時間のかかる動作)")]
    [Tooltip("付ける・外すのにかかる時間(秒)。0 なら、すぐ付く。途中で持ち替えたりダッシュしたりすると中断される(付ける手順の前なら、何も変わらない)")]
    [Min(0f)] public float attachTime = 1.5f;
    [Tooltip("付けるときの音(任意)")]
    public AudioClip attachSound;
    [Tooltip("外すときの音(任意)")]
    public AudioClip detachSound;

    [Header("■ 1b. 位置の調整(再生中に変えると、すぐ動く)")]
    [Tooltip("付ける位置のずれ。ソケットから見た 右・上・前(mm)。付け根の目印(Socket_MountPoint)が無いモデルや、少しずれるときに使う。" +
             "上のレールでは、前のずれも「後端から何 mm」に含めて見せる")]
    [Unit(UnitAttribute.Mm, "mm")] public Vector3 positionOffset = Vector3.zero;
    [Tooltip("付ける向きのずれ(度)。ソケットの位置を中心に回す。X = 上下に傾ける、Y = 左右に振る、Z = ひねる")]
    public Vector3 rotationOffset = Vector3.zero;

    /// <summary>どれかのアタッチメントのデータが書き換えられた回数(再生中の調整を、すぐ反映するため)</summary>
    public static int EditCount { get; private set; }
    void OnValidate() => EditCount++;

    [Header("■ 2. レール(上のレールに付けるもの)")]
    [Tooltip("初めに付ける位置。上のレールの後端(Socket_TopRail_Back)からの距離(mm)。インベントリのスライダーで前後に動かせる。" +
             "照準器は、この位置で銃の構えの位置が決まり、前に付けるほど、頭が前へ出て合わせる(届かなければ遠くから覗く)")]
    [Unit(UnitAttribute.Mm, "mm"), Min(0f)] public float defaultRailPosition = 0.02f;

    [Header("■ 3. 性能(武器の値に掛ける倍率。1 = 変わらない)")]
    [Tooltip("重さ(kg)。武器の重さに足す(重いほど、反動・揺れのバネがゆっくりになる)")]
    public float weight = 0.2f;
    [Tooltip("反動(銃の跳ね上がりと、視点の跳ね上がり)の倍率。マズルブレーキ・フォアグリップなどは 1 より小さい")]
    [Min(0f)] public float recoilMultiplier = 1f;
    [Tooltip("ADS の出入りの時間の倍率。重い・大きいものは 1 より大きい(構えるのが遅い)")]
    [Min(0.1f)] public float adsTimeMultiplier = 1f;
    [Tooltip("揺れ(移動・慣性・呼吸)の倍率")]
    [Min(0f)] public float swayMultiplier = 1f;
    [Tooltip("弾速の倍率")]
    [Min(0.1f)] public float muzzleVelocityMultiplier = 1f;
    [Tooltip("銃声の大きさの倍率(サプレッサーは 1 より小さい)。聞こえる距離・耳へのダメージにも効く")]
    [Min(0f)] public float loudnessMultiplier = 1f;
    [Tooltip("マズルフラッシュ(光)の倍率。0 で光らない(フラッシュハイダー・サプレッサー)")]
    [Min(0f)] public float muzzleFlashMultiplier = 1f;

    [Header("■ 4. 銃声(サプレッサーなど。空なら、武器の銃声のまま)")]
    public AudioClip fireSound;
    public AudioClip fireSoundFar;
    public AudioClip[] fireSoundVariations;
    public AudioClip[] fireSoundFarVariations;

    [Header("■ 5. アイアンサイト(照門など)")]
    [Tooltip("アイアンサイトとして使う。オンなら、覗くとき、頭(カメラ)が前後して、目から照準の目印(SightPoint)までを下の距離にする。" +
             "PIP スコープ・ADS の FOV と感度は、武器データの値のまま。Is Optic と両方オンなら、Is Optic を使う")]
    public bool isIron = false;
    [Tooltip("アイアンサイトを覗くときの、目から照準の目印(SightPoint。照門の穴の中心)までの距離(cm)。" +
             "目安 5〜8")]
    [Unit(UnitAttribute.Cm, "cm"), Min(0f)] public float ironSightDistance = 0.06f;

    /// <summary>この照準器で覗くときの、目から照準の目印までの距離(m)。照準器でなければ −1</summary>
    public float EyeDistance => isOptic && optic != null ? optic.eyeRelief : isIron ? ironSightDistance : -1f;

    [Header("■ 6. 光学機器(スコープ・ドットサイトなど)")]
    [Tooltip("照準器として使う。オンなら、付けたとき、下の設定で構える(PIP スコープ・レティクル・ADS の FOV と感度など)。" +
             "照準の位置は、アタッチメントのプレハブの中の SightPoint(倍率のあるスコープは ScopeCamera と ScopeLens も)")]
    public bool isOptic = false;
    public OpticSettings optic = new OpticSettings();

    /// <summary>今の光学機器の設定(付けたときに使う)。光学機器でなければ null</summary>
    public OpticSettings Optic => isOptic ? optic : null;

    /// <summary>同じ名前のフィールドの値を写す(光学機器の設定 ⇔ 武器データ)</summary>
    public static void CopyByName(object from, object to)
    {
        foreach (System.Reflection.FieldInfo f in typeof(OpticSettings).GetFields())
        {
            System.Reflection.FieldInfo src = from.GetType().GetField(f.Name);
            System.Reflection.FieldInfo dst = to.GetType().GetField(f.Name);
            if (src != null && dst != null && dst.FieldType == src.FieldType) dst.SetValue(to, src.GetValue(from));
        }
    }
}
