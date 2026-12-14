using UnityEngine;

public enum FireMode
{
    SemiAuto,
    Burst,
    FullAuto
}

/// <summary>
/// 武器1丁ぶんの設定。インスペクターで上から順に、
///   1. 基本 → 2. 射撃・弾 → 3. ゼロイン → 4. 弾薬・リロード
///   5. 構え(腰だめ / ADS / 照準の目印)→ 6. ダッシュ・壁際 → 7. 手の握り・回転の軸
///   8. 揺れ(移動・呼吸・疲労・マウス・リーン)→ 9. 反動(武器・カメラ・戻り方)→ 10. 着地・姿勢変更の揺れ
///   11. PIPスコープ → 12. 演出(マズル・音・薬莢)
/// の順に並ぶ。腰だめ(HIP)と ADS の値は、隣り合わせに置いてある。
///
/// 注意: 項目の「名前」は変えないこと。名前を変えると、保存済みの武器データ(.asset)の値が失われる。
/// 並び順・見出し・説明(Tooltip)は、自由に変えてよい(値は名前で保存されるので、影響しない)。
/// </summary>
[CreateAssetMenu(fileName = "NewWeapon", menuName = "Weapon/Weapon Data")]
public class WeaponDef : ScriptableObject
{
    // ============================================================
    // 1. 基本
    // ============================================================
    [Header("■ 1. 基本")]
    [Basic]
    [Tooltip("武器の名前。持ち物の画面などに出る")]
    public string weaponName = "New Weapon";
    [Basic]
    [Tooltip("武器のモデル(プレハブ)。照準器・銃口などを付ける場所(Socket_TopRail_Front、Socket_Muzzle など)が、この中に必要")]
    public GameObject weaponPrefab;
    [Tooltip("武器モデルの大きさの倍率")]
    [Basic]
    public float weaponScale = 1f;
    [Tooltip("銃の重さ(kg)。重いほど、反動・着地のバネの動きがゆっくりになる(3.4kg で基準どおり)")]
    [Basic]
    public float weaponWeight = 3.4f;
    [Header("■ 初めから付いているアタッチメント(場所ごと。空 = 何も付けない)")]
    [Tooltip("上のレール(スコープ・ドットサイトなど)。武器のプレハブに Socket_TopRail_Front と Socket_TopRail_Back が無ければ付かない")]
    [Basic]
    public AttachmentDef defaultTopRail;
    [Tooltip("オンなら、上のレールの初めの位置を、下の値にする(この銃だけ)。オフなら、アタッチメントのデータの Default Rail Position")]
    public bool overrideTopRailPosition = false;
    [Tooltip("上のレールの初めの位置。後端(Socket_TopRail_Back)からの距離(mm)。照準器を前に付けるほど、頭が前へ出て合わせる")]
    [Unit(UnitAttribute.Mm, "mm"), Min(0f)] public float defaultTopRailPosition = 0.02f;

    /// <summary>この銃に、そのアタッチメントを上のレールに付けたときの、初めの位置(後端からの距離 m)</summary>
    public float DefaultRailPosition(AttachmentDef a) => overrideTopRailPosition ? defaultTopRailPosition : a != null ? a.defaultRailPosition : 0f;
    [Tooltip("銃口(サプレッサー・フラッシュハイダーなど)。Socket_Muzzle が無ければ付かない")]
    [Basic]
    public AttachmentDef defaultMuzzle;
    [Tooltip("下のレール(フォアグリップなど)。Socket_UnderRail が無ければ付かない")]
    public AttachmentDef defaultUnderRail;
    [Tooltip("左のレール(ライト・レーザーなど)。Socket_SideRail_Left が無ければ付かない")]
    public AttachmentDef defaultSideRailLeft;
    [Tooltip("右のレール(ライト・レーザーなど)。Socket_SideRail_Right が無ければ付かない")]
    public AttachmentDef defaultSideRailRight;

    /// <summary>その場所に、初めから付いているアタッチメント</summary>
    public AttachmentDef DefaultAttachment(AttachmentSlot slot) => slot switch
    {
        AttachmentSlot.TopRail => defaultTopRail,
        AttachmentSlot.Muzzle => defaultMuzzle,
        AttachmentSlot.UnderRail => defaultUnderRail,
        AttachmentSlot.SideRailLeft => defaultSideRailLeft,
        _ => defaultSideRailRight,
    };

    /// <summary>エディタで値を書き換えた回数(再生中の調整を、アタッチメント込みの写しにすぐ反映するため)</summary>
    [System.NonSerialized] public int editVersion;
    void OnValidate() => editVersion++;

    // ============================================================
    // 2. 射撃・弾
    // ============================================================
    [Header("■ 2. 射撃")]
    [Tooltip("切り替えられる射撃モード。先頭が、持ち替えたときのモード")]
    [Basic]
    public FireMode[] availableModes = new FireMode[] { FireMode.SemiAuto, FireMode.Burst, FireMode.FullAuto };
    [Tooltip("バースト1回の発射数")]
    [Basic]
    public int burstCount = 3;
    [Tooltip("連射速度(発/分)")]
    [Basic]
    public float rpm = 670f;
    [Tooltip("弾薬のレベル(1 = いちばん弱い 〜 10 = いちばん強い)。弾の強さは、これで決まる(AmmoLevel)。目安: " +
             "1 .22LR / 2 .380 ACP / 3 9mm・.45 ACP / 4 5.45×39mm / 5 5.56×45mm / 6 7.62×39mm / 7 7.62×51mm / " +
             "8 .338 Lapua / 9 .50 BMG / 10 14.5mm")]
    [Basic]
    [Range(AmmoLevel.Min, AmmoLevel.Max)] public int ammoLevel = 5;

    [Header("■ 2. 弾")]
    public GameObject bulletPrefab;
    [Tooltip("弾速(m/秒)")]
    [Basic]
    public float bulletSpeed = 905f;
    [Tooltip("300m 先での弾の速さ(m/秒)。空気抵抗で遅くなる度合いを、これで決める(M855 弾を M4A1 で撃つと、約 650)。0、または弾速以上なら、遅くならない")]
    [Basic]
    public float bulletSpeedAt300m = 650f;
    [Tooltip("弾が消えるまでの時間(秒)")]
    public float bulletLifeTime = 5f;
    [Tooltip("弾にかかる重力の倍率。1 = 現実と同じ")]
    public float bulletGravityMultiplier = 1f;

    [Header("■ 2. 跳弾")]
    [Tooltip("弾が、浅い角度で面に当たると、跳ね返って飛んでいく。浅いほど跳ねやすい(面の硬さには関係しない)。人の体には跳ねない")]
    public bool ricochet = true;
    [Tooltip("跳ねる、いちばん深い角度(度。面と弾の向きの間の角度)。これより深く当たると跳ねない。この角度に近いほど、跳ねにくい")]
    [Range(0f, 45f)] public float ricochetAngle = 15f;
    [Tooltip("跳ねたあとに残る速さの割合(平均。1 発ごとに ±15% ばらつく)。ダメージは、その 2 乗(運動のエネルギー)だけ残る")]
    [Range(0.05f, 1f)] public float ricochetSpeedKeep = 0.6f;
    [Tooltip("速い弾ほど、跳ねずに面に食い込む・砕けることが多い。弾の速さが 900m/秒(銃口のすぐ先)のときの、跳ねやすさの倍率(300m/秒以下では 1)")]
    [Range(0f, 1f)] public float ricochetChanceAtHighSpeed = 0.35f;
    [Tooltip("跳ねた弾は、つぶれて回転しながら飛ぶので、空気抵抗が大きくなり、すぐ遅くなる。跳ねたあとの空気抵抗の倍率")]
    [Range(1f, 20f)] public float ricochetDragMultiplier = 5f;
    [Tooltip("跳ねる向きのばらつき(度)。弾は当たった所で変形するので、まっすぐには跳ねない")]
    [Range(0f, 45f)] public float ricochetScatter = 10f;
    [Tooltip("1 発が跳ねる回数の上限")]
    [Range(0, 5)] public int ricochetMaxCount = 2;
    [Tooltip("これより遅い弾は跳ねない(m/秒)")]
    [Min(0f)] public float ricochetMinSpeed = 60f;

    // ============================================================
    // 3. ゼロイン
    // ============================================================
    [Header("■ 3. ゼロイン")]
    [Tooltip("オンにすると、銃口の向きを基準に、上下の補正角を自動で足す。ADS のときの照準線の高さで計算した補正角を、腰だめにも同じように使う。補正角は、銃口から見た照準線の高さ(照準の目印があればその高さ。無ければ ADS で撃ったときのカメラの高さ)と、ゼロイン距離での弾の落下から計算する。銃の反動・スウェイは、そのまま弾道に出る。左右やレティクルとのずれは、下のMOAで手動で合わせる(MOAは自動の補正の上に足される。最初は 0 にしておく)")]
    [Basic]
    public bool autoZeroing = true;
    [Tooltip("ゼロイン距離(m)")]
    [Basic]
    public float zeroDistance = 100f;
    [Tooltip("左右の手動補正(MOA。1 MOA = 約1/60度、100m で約3cm)。プラスで右")]
    public float zeroingHorizontalMOA = 0f;
    [Tooltip("上下の手動補正(MOA。1 MOA = 約1/60度、100m で約3cm)。プラスで上")]
    public float zeroingVerticalMOA = 0f;

    // ============================================================
    // 4. 弾薬・リロード
    // ============================================================
    [Header("■ 4. 弾薬・リロード")]
    [Tooltip("マガジン1本の装弾数")]
    [Basic]
    public int magazineSize = 1000;
    [Tooltip("最初に持っているマガジンの本数")]
    [Basic]
    public int startingMagazines = 7;
    [Tooltip("薬室に1発入れる仕様にするか")]
    public bool hasChamber = true;
    [Tooltip("撃ち切ると、空のマガジンのフォロワーがボルトストップを押し上げ、ボルトが後ろで止まる(M4 など)。" +
             "止まったボルトは、リロードでボルトリリースを押すと前へ戻り、弾を薬室へ送る")]
    public bool boltHoldOpen = true;
    [Tooltip("マガジンは替えずに、チャージングハンドルを引いて薬室へ弾を送るだけのときの時間(秒)。" +
             "薬室が空で、ボルトが前にあるとき(マガジンを抜いて撃ち切ったあとなど)")]
    [Knob("構え・リロード", "リロードの遅さ")]
    [Min(0.05f)] public float chargeTime = 0.8f;
    [Tooltip("空のマガジンからのリロード時間(秒)。コッキングあり")]
    [Basic]
    [Knob("構え・リロード", "リロードの遅さ")]
    public float reloadTime = 3f;
    [Tooltip("薬室に弾が残っているときのリロード時間(秒)")]
    [Basic]
    [Knob("構え・リロード", "リロードの遅さ")]
    public float reloadWithChamberTime = 1.8f;
    [Tooltip("満タンのマガジンへの交換(戦術リロード)の時間(秒)")]
    [Basic]
    [Knob("構え・リロード", "リロードの遅さ")]
    public float tacticalReloadTime = 2.2f;

    // ============================================================
    // 5. 構え(腰だめ / ADS / 照準の目印)
    // ============================================================
    [System.Serializable]
    public class AimOffset
    {
        [Header("腰だめ(HIP)")]
        [Tooltip("カメラから見た武器の位置(cm)。X右 Y上 Z前")]
        [Unit(UnitAttribute.Cm, "cm")] public Vector3 hipPosition = new Vector3(0.1f, -0.2f, -0.1f);
        [Tooltip("武器の向きのずれ(度)")]
        public Vector3 hipRotationOffset = new Vector3(0f, -1f, 0f);

        [Header("ADS")]
        [Tooltip("カメラから見た武器の位置(cm)。autoAlignAds がオンで照準の目印があるときは使われない")]
        [Unit(UnitAttribute.Cm, "cm")] public Vector3 adsPosition = new Vector3(0f, -0.0706f, -0.2f);
        [Tooltip("武器の向きのずれ(度)")]
        public Vector3 adsRotationOffset = Vector3.zero;
    }

    [Header("■ 5. 構えの位置")]
    [Basic]
    [Tooltip("カメラから見た、銃の置き場所。腰だめ(HIP)とADS で別々に決める。ADS は、照準の目印があると自動で合うので、使われないことが多い")]
    public AimOffset aimOffset = new AimOffset();

    [Header("■ 5. ADS")]
    [Tooltip("ADS中の視野角(度)")]
    [Basic]
    public float adsFOV = 30f;
    [Tooltip("ADS中のマウス感度の倍率")]
    [Basic]
    public float adsSensitivityMultiplier = 0.5f;
    [Tooltip("ADSの出入り(FOV変化)の速さ。立ち")]
    public float adsSpeedStand = 10f;
    [Tooltip("ADSの出入り(FOV変化)の速さ。しゃがみ")]
    public float adsSpeedCrouch = 8f;
    [Tooltip("ADSの出入り(FOV変化)の速さ。伏せ")]
    public float adsSpeedProne = 6f;

    [Header("■ 5. ADS の頬付け(銃は上げるだけ、頭が銃に合わせに行く)")]
    [Tooltip("腰だめから ADS までの動きのうち、銃が動く割合(0〜1)。残りは、頭(カメラ)が銃のほうへ動いて合わせる。" +
             "x = 左右、y = 上下(前後は、下の Ads Head Forward で決める)。実際の射手は、銃を肩の高さまで上げるだけで、横にはほとんど動かさず、" +
             "頭を銃の上へ寄せて、照準をのぞく。(1, 1) なら、左右・上下は銃だけが動く")]
    public Vector2 adsGunShare = new Vector2(0f, 0.75f);
    [Tooltip("頭(カメラ)が左右・上下に動く量の上限(cm)。これを超える分は、銃が動いて合わせる(頭が大きく動きすぎて、酔わないように)。前後は上限なし(照準器の距離まで必ず動く)")]
    [Unit(UnitAttribute.Cm, "cm")] public float adsHeadMaxMove = 0.15f;
    [Tooltip("頭を動かす時間の倍率。頭は、銃が構え終わるまでの時間(構えるときは Ads In Time、下ろすときは Ads Out Time に、" +
             "Ads Correction Delay と Ads Correction Time を足した時間)をかけて動く(姿勢・サプレッションで遅くなるのも同じ)。" +
             "1 で同じ時間、2 で倍の時間(ゆっくり)")]
    [Min(0.1f)] public float adsHeadTimeScale = 1f;
    [Tooltip("頭の動きの時間のうち、最初のこの割合は、頭を動かさない。構えるときは、銃を上げてから、遅れて頭を銃に寄せる。" +
             "下ろすときは、先に頭を戻してから、銃を下ろす")]
    [Range(0f, 0.95f)] public float adsHeadStart = 0.3f;

    [Header("■ 5. ADS の出入り(大きく動かしたあとの微調整)")]
    [Tooltip("ADS に入る(構える)大きな動きにかかる時間(ミリ秒)。小さいほど速い。人は一発で照準を合わせられない: 大きく動かし、少しずれた位置に着いたあと、短い間をおいて、ゆっくり微調整する。下の項目は、その『着地のずれ』と『微調整』を決める。着地のずれは毎回ランダムに変わる")]
    [Basic]
    [Knob("構え・リロード", "構えの遅さ")]
    [Unit(UnitAttribute.Ms, "ミリ秒")]
    public float adsInTime = 0.12f;
    [Tooltip("ADS をやめる(下ろす)大きな動きにかかる時間(ミリ秒)。小さいほど速い")]
    [Basic]
    [Knob("構え・リロード", "構えの遅さ")]
    [Unit(UnitAttribute.Ms, "ミリ秒")]
    public float adsOutTime = 0.12f;
    [Tooltip("構えるとき、動いてきた向きへ行き過ぎる量(移動距離に対する割合)。0 = 行き過ぎない、5 = 5%。毎回 0.6〜1.4 倍にばらつく。行き過ぎたあと、微調整で戻る")]
    [Unit(100f, "%"), Min(0f)] public float adsInOvershoot = 0.1f;
    [Tooltip("構えるとき、着地の位置のランダムなずれの最大(X右 Y上 Z前)。毎回この範囲でばらつき、微調整で 0 に戻る")]
    [Unit(UnitAttribute.Cm, "cm")] public Vector3 adsInRandomError = new Vector3(0.003f, 0.003f, 0.001f);
    [Tooltip("構えるとき、着地の向きのランダムなずれの最大(度。X=上下 Y=左右 Z=傾き)。微調整で 0 に戻る")]
    public Vector3 adsInRotationError = new Vector3(3f, 3f, 5f);
    [Tooltip("下ろすとき、動いてきた向きへ行き過ぎる量(移動距離に対する割合)")]
    [Unit(100f, "%"), Min(0f)] public float adsOutOvershoot = 0.2f;
    [Tooltip("下ろすとき、着地の位置のランダムなずれの最大(X右 Y上 Z前)")]
    [Unit(UnitAttribute.Cm, "cm")] public Vector3 adsOutRandomError = new Vector3(0.002f, 0.002f, 0.001f);
    [Tooltip("下ろすとき、着地の向きのランダムなずれの最大(度)")]
    public Vector3 adsOutRotationError = new Vector3(2f, 2f, 5f);
    [Tooltip("着いてから微調整を始めるまでの間(ミリ秒)。人の反応の遅れ。50〜120 が目安")]
    [Knob("構え・リロード", "構えの遅さ")]
    [Unit(UnitAttribute.Ms, "ミリ秒")]
    public float adsCorrectionDelay = 0.1f;
    [Tooltip("微調整にかかる時間(ミリ秒)。ゆっくりなめらかに、ずれを 0 に戻す。150〜300 が目安")]
    [Knob("構え・リロード", "構えの遅さ")]
    [Unit(UnitAttribute.Ms, "ミリ秒")]
    public float adsCorrectionTime = 0.3f;

    [Header("■ 5. 照準の目印(ADS位置の自動合わせ)")]
    [Tooltip("オンにすると、ADSの位置を照準の目印から自動で計算する。目印は、照準器(アタッチメント)の SightPoint → 武器モデルの SightPoint →(スコープ付きなら)ScopeLens の順に探す。無ければ手動の Ads Position")]
    public bool autoAlignAds = true;
    [Tooltip("ADS で構えた銃の、前後の位置(cm)。腰だめ(Hip Position)の Z から、どれだけ前へ出すか(後ろなら負)。" +
             "照準器を替えても・レールの前後に動かしても、銃はこの位置のまま。照準器(Is Optic / Is Iron)を付けたときは、" +
             "頭が照準器の距離まで前後して覗く。照準器が無ければ、頭は前後しない。再生中は PageUp / PageDown で変えて試せる")]
    [Unit(UnitAttribute.Cm, "cm")] public float adsForwardPositionOffset = 0f;
    [Tooltip("ADSの目印の位置の微調整(目から見て 右, 上 のcm)。0なら目の正面")]
    [Unit(UnitAttribute.Cm, "cm")] public Vector2 adsSightOffset = new Vector2(0f, 0f);

    // ============================================================
    // 6. ダッシュ
    // ============================================================
    [Header("■ 6. ダッシュ")]
    [Tooltip("ダッシュをやめてから撃てるようになるまでの時間(ミリ秒)。武器を構え直す時間")]
    [Unit(UnitAttribute.Ms, "ミリ秒")]
    public float sprintToFireDelay = 0.3f;

    // ============================================================
    // 7. 手の握り・回転の軸
    // ============================================================
    [Header("■ 7. 手の握り位置(腕のIK用)")]
    [Tooltip("右手(引き金・グリップ)の位置。武器モデルの原点から見た 右・上・前(cm)。武器モデルに『Socket_Hand_Right』という名前の子オブジェクトがあれば、そちらが優先される")]
    [Unit(UnitAttribute.Cm, "cm")] public Vector3 rightHandGripOffset = new Vector3(0f, -0.08f, -0.03f);
    [Tooltip("左手(ハンドガード)の位置。武器モデルに『Socket_Hand_Left』という名前の子オブジェクトがあれば、そちらが優先される")]
    [Unit(UnitAttribute.Cm, "cm")] public Vector3 leftHandGripOffset = new Vector3(0f, -0.04f, 0.28f);

    [Header("■ 7. 回転の軸")]
    [Tooltip("ONなら、銃モデルの一番後ろ(ストックの端)を、回転の軸の基準にする。肩で構えた銃のように、銃口側が大きく振れる。rotationPivot は、そこからの追加のずれ")]
    public bool pivotAtStock = true;
    [Tooltip("ストックの端から、軸を前へずらす量(cm)。肩に当たる位置を、端より少し前にしたいときに上げる")]
    [Unit(UnitAttribute.Cm, "cm")] public float stockPivotInset = 0.05f;
    [Tooltip("スウェイ・反動・リーンなどの回転の軸の追加のずれ(cm。X右 Y上 Z前)。Zをマイナスにすると軸が銃の後ろ(肩・ストック側)へ動き、銃口側が大きく振れる")]
    [Unit(UnitAttribute.Cm, "cm")] public Vector3 rotationPivot = new Vector3(0f, 0f, 0f);

    // ============================================================
    // 8. 反動(撃つたびに、銃の『体』が後ろ・上へ蹴られ、バネで戻る)
    // ============================================================
    // しくみ: 1 発ごとに、銃の体へ『蹴り(力積)』を 1 回だけ与える。あとは、バネと重さが、跳ね上がりと戻りを決める。
    // 連射すると、戻りきる前に次の蹴りが重なって、銃口が上へ登っていく(登り方は、バネの速さと連射の速さで自然に決まる)。
    [Header("■ 8. 反動の大きさ(1 発ぶん)")]
    [Tooltip("1 発撃つたびの、銃口の跳ね上がり(度)。大きいほど、上へ跳ねる。まず、これで、強さを決める")]
    [Basic]
    [Min(0f)] public float recoilPitch = 3f;
    [Tooltip("1 発撃つたびの、銃口の左右のぶれ(度。左右どちらにも出る)。大きいほど、横へ散る。0 でまっすぐ上へだけ跳ねる")]
    [Basic]
    [Min(0f)] public float recoilYaw = 3.5f;
    [Tooltip("1 発撃つたびに、銃が後ろへ下がる量(cm)")]
    [Unit(UnitAttribute.Cm, "cm")] public float recoilBack = 0.01f;
    [Tooltip("反動のうち、視点(カメラ)にも出る割合。1 = 銃口と同じだけ視点も跳ねる、0 = 視点は動かず、銃だけが跳ねる")]
    [Basic]
    [Range(0f, 2f)] public float recoilCameraShare = 0.6f;
    [Tooltip("ADS(構え)のときの反動の倍率。0.4 なら、ADS のときは 4 割。腰だめには効かない")]
    [Basic]
    [Min(0f)] public float adsRecoilScale = 0.25f;

    [Tooltip("ADS のとき、反動の跳ね(上下・左右)のうち、銃自体の回転に残す割合。残りは、視点(カメラ)の跳ねに回る(跳ねの合計は同じ)。小さいほど、連射しても、照星・照準が目の前から外れない。1 = 全部、銃が跳ねる(照準が外れやすい)。腰だめには効かない")]
    [Range(0f, 1f)] public float adsRecoilGunShare = 0.3f;

    [Header("■ 8. 反動のクセ")]
    [Tooltip("0 = 毎回同じ、なめらかに続くパターン(この武器の『クセ』。覚えて抑えられる)。1 = 毎発まったくランダム")]
    [Range(0f, 1f)] public float recoilRandomness = 0.5f;
    [Tooltip("連射を続けたとき、反動が一定になるまでの発数。この発数かけて、1 発ぶんの大きさが、下の『連射で落ち着く大きさ』へ変わる")]
    [Min(1)] public int recoilBuildShots = 20;
    [Tooltip("長く連射したあとの、1 発ぶんの大きさの割合。0.8 なら、連射の終わりには 8 割まで小さくなる")]
    [Range(0f, 1.5f)] public float recoilSustainedScale = 0.8f;
    [Tooltip("姿勢ごとの反動の倍率。立ち")]
    public float stanceRecoilStand = 1f;
    [Tooltip("姿勢ごとの反動の倍率。しゃがみ")]
    public float stanceRecoilCrouch = 0.7f;
    [Tooltip("姿勢ごとの反動の倍率。伏せ")]
    public float stanceRecoilProne = 0.4f;
    [Tooltip("撃たない時間がこれ(秒)を超えると、連射数を 0 に戻す")]
    [Range(0.1f, 1.0f)] public float recoilResetDelay = 0.25f;

    [Header("■ 8. 反動の戻り(バネ)")]
    [Tooltip("反動の立ち上がり(アタック)の鋭さ。0 = 跳ね上がるまで、少し時間がかかる(押し上げられる感じ)。大きいほど、撃った瞬間にガツンと跳ねる。1 = 一瞬で跳ねる(ガクッとなる)。戻りの速さは変わらない")]
    [Range(0f, 1f)] public float recoilAttack = 0f;
    [Tooltip("銃が反動から戻る速さ(Hz)。大きいほど、キビキビ戻る。小さいと、反動が重く、尾を引く。銃が重いほど、自動で遅くなる")]
    [Min(0.1f)] public float recoilSpeed = 2.5f;
    [Tooltip("戻るときの揺れ止まりの強さ。1 = 行き過ぎなしで戻る、小さいほど、行き過ぎて揺れが残る(0.3〜0.7 が目安)")]
    [Range(0.05f, 1.5f)] public float recoilDamping = 0.5f;

    // ============================================================
    // 9. 揺れ(歩き・慣性・視点・呼吸・手の震え・着地)
    // ============================================================
    // しくみ: 揺れの『目標』を、体の動き(歩数・加速度・視点の動き・リーン)から計算し、銃は、バネでそれを追う。
    // 呼吸・手の震えは、ゆっくりした波と、なめらかなノイズで作る。着地・姿勢の変更は、蹴り 1 回で、あとはバネが揺らす。
    [Header("■ 9. 揺れ全体")]
    [Tooltip("揺れ全体の強さの倍率(歩き・慣性・視点・呼吸・震えのすべて)。1 = 基準。アタッチメントの『ブレ』も、これにかかる")]
    [Basic]
    [Min(0f)] public float swayStrength = 1f;
    [Tooltip("0 = 規則正しい機械的な揺れ。1 = 人間らしい揺れ(1歩ごとの大きさのばらつき、左右の足の差、呼吸の深さ・長さのばらつき)")]
    [Basic]
    [Range(0f, 1f)] public float swayHumanness = 0.6f;
    [Tooltip("ADS(構え)のときの、歩き・慣性・視点の揺れの倍率。0.3 なら、構えると 3 割。腰だめには効かない")]
    [Basic]
    [Range(0f, 1f)] public float adsSwayScale = 0.3f;
    [Tooltip("揺れを追う速さ(Hz)。大きいほど、キビキビ動く。小さいと、銃が重く、遅れてついてくる。銃が重いほど、自動で遅くなる")]
    [Min(0.1f)] public float swayResponse = 5f;
    [Tooltip("揺れの揺れ止まりの強さ。1 = 行き過ぎなし、小さいほど、ふらふら行き過ぎる")]
    [Range(0.05f, 1.5f)] public float swayDamping = 0.7f;

    [Header("■ 9. 歩き・慣性")]
    [Tooltip("走ったときの、歩数に合わせた銃の上下の揺れ(cm)。腰だめの値")]
    [Unit(UnitAttribute.Cm, "cm")] public float walkBobPosition = 0.03f;
    [Tooltip("走ったときの、歩数に合わせた銃口の上下の揺れ(度)。腰だめの値")]
    public float walkBobRotation = 7f;
    [Tooltip("動き出し・止まるときに、銃が振られる量(加速度 10m/秒² あたりの度)。動き出しは銃口が後ろ・上へ、止まると前・下へ振られる")]
    public float inertiaDegrees = 3f;

    [Tooltip("ADS(構え)のときの、慣性(動き出し・止まるときの振られ)の倍率。上の ADS の倍率に、さらにかかる。動き出しで照準がビクンとずれるなら、下げる。0 で、ADS 中の慣性なし")]
    [Range(0f, 1f)] public float adsInertiaScale = 0.25f;

    [Header("■ 9. 視点を動かしたときの遅れ")]
    [Tooltip("視点を速く動かしたとき、銃が逆向きに遅れて振れる量(度)。大きいほど、銃が重く、遅れる。0 で、遅れなし")]
    [Basic]
    [Min(0f)] public float lookSway = 10f;
    [Tooltip("視点を回す速さ(度/秒)。この速さのとき、遅れが上の量の約 76% になる(それ以上は頭打ち)。大きいほど、速く動かさないと、振れない。ゆっくり動かしても振れるなら、上げる")]
    [Min(1f)] public float lookSwayFullSpeed = 450f;
    [Tooltip("ADS(構え)のときの、視点の遅れの倍率")]
    [Range(0f, 1f)] public float adsLookSwayScale = 0.5f;

    [Header("■ 9. 呼吸・手の震え")]
    [Tooltip("呼吸で、銃口が上下する量(度)。腰だめの値。吸うと上、吐くと下")]
    public float breathRotation = 0f;
    [Tooltip("呼吸の 1 周期の長さ(秒)。疲れていないとき")]
    [Min(1f)] public float breathPeriod = 5f;
    [Tooltip("ADS(構え)のときの、呼吸・震え・ふらつきの倍率")]
    [Range(0f, 1f)] public float adsBreathScale = 0.2f;
    [Tooltip("ゆっくりしたふらつき(度)。呼吸とは別の、不規則な銃口のさまよい")]
    public float driftRotation = 0f;
    [Tooltip("スタミナ 0 のときの、手の細かな震え(度)。速く、小さい。元気なときは、ほぼ 0(2%)")]
    public float handTremor = 3f;

    [Header("■ 9. 疲労(スタミナが減ると、呼吸・震え・ふらつきが大きく・速くなる)")]
    [Tooltip("スタミナ0のときの、呼吸ブレの大きさの倍率。スタミナ満タンで1倍。呼吸・震え・ふらつきに効く(歩き・視点・反動には効かない)")]
    public float fatigueSwayMultiplier = 3f;
    [Tooltip("スタミナ0のときの、呼吸の速さの倍率")]
    public float fatigueBreathRateMultiplier = 2.5f;
    [Tooltip("疲労の効き方。1=スタミナに比例、大きいほど、スタミナが少なくなってから急に効く")]
    public float fatigueCurve = 1.5f;

    [Header("■ 9. 着地・姿勢の変更(蹴り 1 回 → バネで揺れる)")]
    [Tooltip("着地(落下 5m/秒のとき)に、銃口が下がる量(度)。落下が速いほど大きい")]
    public float landingDipRotation = 2.5f;
    [Tooltip("着地(落下 5m/秒のとき)に、銃が沈む量(cm)")]
    [Unit(UnitAttribute.Cm, "cm")] public float landingDipPosition = 0.02f;
    [Tooltip("立つ・しゃがむ・伏せるの切り替えで、銃口が下がる量(度)")]
    public float stanceDipRotation = 2f;
    [Tooltip("立つ・しゃがむ・伏せるの切り替えで、銃が沈む量(cm)")]
    [Unit(UnitAttribute.Cm, "cm")] public float stanceDipPosition = 0.015f;
    [Tooltip("着地・姿勢の揺れの速さ(Hz)")]
    [Min(0.1f)] public float joltSpeed = 3.5f;
    [Tooltip("着地・姿勢の揺れの揺れ止まり。小さいほど、揺れが残る")]
    [Range(0.05f, 1.5f)] public float joltDamping = 0.4f;
    [Tooltip("ADS(構え)のときの、着地・姿勢の揺れの倍率")]
    [Range(0f, 1f)] public float adsJoltScale = 0.4f;

    [Header("■ 9. リーン")]
    [Tooltip("リーンの速さ(度/秒)。立ち")]
    public float leanSpeedStand = 40f;
    [Tooltip("リーンの速さ(度/秒)。しゃがみ")]
    public float leanSpeedCrouch = 35f;
    [Tooltip("リーンの速さ(度/秒)。伏せ")]
    public float leanSpeedProne = 25f;
    [Tooltip("リーンが動いている間だけ、銃が回る量。リーンの速さ(度/秒)1あたりの度。X=上下 Y=左右 Z=傾き。止まると、バネで揺れながら 0 に戻る")]
    public Vector3 leanMotionRotation = new Vector3(0f, 0.1f, 0.1f);
    [Tooltip("ADS(構え)のときの、リーン中の揺れの倍率。ADS 中は、傾き(Z)だけが効く(上下・左右は、スコープが目から外れるので使わない)")]
    [Range(0f, 1f)] public float adsLeanMotionScale = 0.5f;

    // ============================================================
    // 11. PIPスコープ
    // ============================================================
    // 11. と 13-2. は、光学機器(アタッチメントのデータの「光学機器」)へ移した。ここの値は使わない(写しの中で、光学機器の値か初めの値になる)
    [Header("■ 11. PIPスコープ")]
    [HideInInspector] public bool usePipScope = false;
    [Tooltip("体感倍率(肉眼で見た大きさの何倍に見えるか)。0 より大きいと、レンズの見かけの大きさと目の距離から、スコープの視野角を自動で決める。プレイヤーのFOV設定に左右されない。0 なら下の pipScopeFOV を直接使う")]
    [HideInInspector] public float scopeMagnification = 4f;
    [Tooltip("倍率が 0 のときだけ使う、スコープ内の視野角(度)。小さいほど高倍率")]
    [HideInInspector] public float pipScopeFOV = 0f;
    [Tooltip("目がズレたときの映像のずれ。1 なら目と同じ向き(奥の円と一緒に動く)、-1 なら反対向き、0 なら動かない。奥の円や筒の内壁の動きは変わらない")]
    [HideInInspector] public float scopeImageShiftGain = 0.3f;
    [Tooltip("レンズの中で映像を見せる円の半径(レンズの幅に対する割合。0.5 = いっぱい)")]
    [HideInInspector] [Range(0.1f, 0.5f)] public float maskRadius = 0.5f;
    [Tooltip("スコープカメラの余白倍率(通常1.0)")]
    [HideInInspector] [Range(1f, 2f)] public float scopeOverscan = 1f;

    [Header("■ 11. レティクル")]
    [Tooltip("未設定なら赤い十字を描く")]
    [HideInInspector] public Texture2D reticleTexture;
    [Tooltip("レティクルテクスチャの大きさ(1=マスク全体)")]
    [HideInInspector] public float reticleScale = 0.5f;
    [Tooltip("レティクルの明るさ")]
    [HideInInspector] public float reticleBrightness = 1f;
    [Tooltip("レティクルの位置を手動でずらす(UV。左右)")]
    [HideInInspector] public float reticleOffsetX = 0f;
    [Tooltip("レティクルの位置を手動でずらす(UV。上下)")]
    [HideInInspector] public float reticleOffsetY = 0f;

    [Header("■ 11. スコープの明るさ")]
    [Tooltip("スコープ映像全体の明るさ。1.0=そのまま")]
    [HideInInspector] [Range(0f, 1.5f)] public float scopeBrightness = 0.9f;
    [Tooltip("周辺をどれだけ暗くするか(0=なし、1=縁が真っ黒)")]
    [HideInInspector] [Range(0f, 1f)] public float scopeEdgeDarkness = 1f;
    [Tooltip("周辺の暗がりが始まる位置(マスク半径比)")]
    [HideInInspector] [Range(0f, 1f)] public float scopeEdgeDarkStart = 0.5f;

    [Header("■ 11. アイレリーフ・アイボックス・ケラレ")]
    [HideInInspector] [Unit(UnitAttribute.Cm, "cm")] public float eyeRelief = 0.05f;   // 照準器のアイレリーフ(写し。光学機器から)
    [Tooltip("アイレリーフがこの距離(cm)ズレると、見える円が最小になる")]
    [HideInInspector] [Unit(UnitAttribute.Cm, "cm")] public float scopeEyeReliefTolerance = 0.1f;
    [Tooltip("アイレリーフが最大にズレたときの、見える円の大きさ(割合)")]
    [HideInInspector] [Range(0.1f, 1f)] public float scopeEyeReliefMinScale = 0.4f;
    [Tooltip("ケラレが最大になる、目の横ズレ量(mm)")]
    [HideInInspector] [Unit(UnitAttribute.Mm, "mm")] public float scopeEyeBox = 0.01f;
    [Tooltip("目がずれたとき、影が広がる範囲の倍率。大きいほど、少しのずれでもレンズの広い範囲が黒くなる(1=従来、2=約2倍、4=ほぼ全面)")]
    [HideInInspector] [Range(0.5f, 4f)] public float scopeVignetteShiftGain = 2f;
    [Tooltip("ケラレの縁のぼかし")]
    [HideInInspector] [Range(0.01f, 0.5f)] public float scopeVignetteSoftness = 0.1f;
    [Tooltip("ケラレの濃さ")]
    [HideInInspector] [Range(0f, 1f)] public float scopeVignetteStrength = 1f;
    [Tooltip("射撃の反動による目のズレを、ケラレ・筒・アイレリーフにどれだけ反映するか。0=反動は影響しない、1=反動もそのまま影響する。連射でケラレが出すぎるときは下げる")]
    [HideInInspector] [Range(0f, 1f)] public float scopeRecoilEyeInfluence = 1f;

    [Header("■ 11. 筒の奥行き(斜めから覗くと内壁に隠れる)")]
    [Tooltip("映像がレンズ板の奥にある距離(cm)")]
    [HideInInspector] [Unit(UnitAttribute.Cm, "cm")] public float scopeTubeDepth = 0.15f;
    [Tooltip("筒の内側(内壁)の色。初期値は真っ黒")]
    [HideInInspector] public Color scopeTubeColor = Color.black;
    [Tooltip("ケラレ(目が寄った側の縁の影)の色。筒の内側の色とは別。初期値は真っ黒。影は、この色へ向かって暗くなる")]
    [HideInInspector] public Color scopeVignetteColor = Color.black;

    [Header("■ 11. 視差(任意。0ならレティクルは映像に固定)")]
    [Tooltip("視差の強さの倍率。0=無効(実物の多くのスコープと同じく、レティクルは映像に固定)。上げるとレティクルが映像に対してずれる。向きが逆なら負の値")]
    [HideInInspector] public float scopeParallaxGain = 0f;
    [Tooltip("視差がゼロになる距離(m)")]
    [HideInInspector] public float scopeParallaxFreeDistance = 100f;
    [Tooltip("視差によるレティクルのずれの上限(UV)。斜めから見たときに、レティクルが大きくずれすぎない")]
    [HideInInspector] public float scopeParallaxMax = 1f;

    [Header("■ 11. スコープの映像の軽量化(スコープの映像は、世界をもう一度描くので、重い)")]
    [Tooltip("スコープのカメラが描く距離(m)。短いほど軽い。見える範囲より長くする(狙う最長距離)。草原など、遠くまで物が多い場所で効く")]
    [HideInInspector] public float scopeFarClip = 400f;
    [Tooltip("スコープの映像に、影をつけるか。切ると、とても軽くなるが、スコープの中の影が消える。草原などで重いときは、切る")]
    [HideInInspector] public bool scopeShadows = false;
    [Tooltip("オンなら、スコープの映像では、重い効果(SSAO・SSR・SSGI・ボリュームの霧と雲・コンタクトシャドウ・モーションブラー・サブサーフェス・デカール・屈折・ゆがみ・レンズフレア・色収差・フィルムグレイン・周辺減光など)を切る。スコープの中は小さいので、見た目の差は少ない")]
    [HideInInspector] public bool scopeLightEffects = true;
    [Tooltip("スコープの映像の解像度の倍率。1 なら、レンズが画面に映る大きさ(ピクセル)と同じ解像度で描く。上げるとくっきり・重い、下げるとぼやける・軽い")]
    [HideInInspector] [Range(0.25f, 2f)] public float scopeResolutionScale = 1f;
    [Tooltip("スコープの映像の解像度の上限(ピクセル。正方形の一辺)")]
    [HideInInspector] [Min(128)] public int scopeMaxResolution = 1024;
    [Tooltip("オンなら、スコープの映像のアンチエイリアスを、軽い FXAA にする(TAA と、そのための動きの情報を描かない)。オフなら、メインのカメラと同じ")]
    [HideInInspector] public bool scopeFastAntialiasing = true;
    [HideInInspector] public bool scopeNoAntialiasing = false;
    [Tooltip("スコープのカメラだけの LOD の倍率(Unity の LOD と、Foliage の草・木)。1 より小さいと、遠くの物を粗い形で描く(軽い)。拡大して見るので、下げすぎると粗さが目立つ")]
    [HideInInspector] [Range(0.3f, 2f)] public float scopeLodBias = 1f;
    [Tooltip("スコープのカメラだけの、地面の形の細かさ(FoliageSystem の Terrain Pixel Error)の倍率。1 より大きいと粗い(軽い)。" +
             "拡大して見るので、形のずれは画面の上では目立ちにくい")]
    [HideInInspector] [Range(0.5f, 4f)] public float scopeTerrainPixelErrorScale = 1.5f;

    // ============================================================
    // 12. 演出(マズル・音・薬莢)
    // ============================================================
    [Header("■ 12. マズルフラッシュ・音")]
    [Basic]
    [Tooltip("撃った瞬間に、銃口に出る炎のパーティクル。空なら、炎は出ない(光は、下の「マズルフラッシュの光」)")]
    public ParticleSystem muzzleFlash;
    [Tooltip("銃声(近くで聞いた音)。自分の銃は、いつもこの音")]
    [Basic]
    public AudioClip fireSound;
    [Tooltip("遠くで聞いた銃声(任意)。ほかの人が遠くで撃ったときに、距離で近くの音から切り替える。空なら、近くの音をこもらせて使う")]
    public AudioClip fireSoundFar;
    [Tooltip("ほかの近くの銃声(任意)。Fire Sound と合わせて、1発ごとにランダムに選ぶ(同じ音の繰り返しに聞こえないように)。残響・こだまは、いつも Fire Sound から作る")]
    public AudioClip[] fireSoundVariations;
    [Tooltip("ほかの遠くの銃声(任意)。Fire Sound Far と合わせて、1発ごとにランダムに選ぶ")]
    public AudioClip[] fireSoundFarVariations;
    [Basic]
    [Tooltip("自分の銃の、銃声の大きさ。大きいほど、自分の耳に大きく聞こえる(ほかの人に聞こえる距離は、下の「AI がこの銃声に気づく距離」で決まる)")]
    [Range(0f, 1f)] public float fireVolume = 0.298f;
    [Tooltip("響きの強さ(こだま・スラップバック・残響の大きさの倍率)。強い弾の銃ほど大きく、ハンドガンやサプレッサー付きは小さく")]
    [Basic]
    [Range(0f, 2f)] public float reverbAmount = 1f;
    [Tooltip("弾の衝撃波の音(任意)。この銃の弾が、ほかの人の耳の近くを通ったときに鳴る「パチッ」。空なら、銃声の係が作った音を使う")]
    public AudioClip crackSound;
    [Tooltip("自分の銃の機関部の音(ランダムに選ぶ。任意)。撃つたびに、銃声に重ねて耳元で鳴らす。ボルトが前後する「ガチャッ」という金属音で、撃つ人の耳には、はっきり聞こえる")]
    public AudioClip[] mechanicalSounds;
    [Range(0f, 1f)] public float mechanicalVolume = 0.35f;
    [Tooltip("耳へのダメージを考えるときの、この銃の音の強さ。ライフル 1、ハンドガン 0.7、サプレッサー付きは 0.2 くらい")]
    [Basic]
    [Range(0f, 2f)] public float hearingLoudness = 1f;
    [Tooltip("AI がこの銃声に気づく距離(m)")]
    [Basic]
    [Min(0f)] public float gunshotHearingRadius = 400f;

    [Header("■ 12. 銃の操作音(耳元で鳴る。任意)")]
    [Tooltip("弾が無いときに引き金を引いた「カチッ」")]
    public AudioClip dryFireSound;
    [Tooltip("マガジンを抜く音")]
    public AudioClip magOutSound;
    [Tooltip("マガジンを差す音")]
    public AudioClip magInSound;
    [Tooltip("空のマガジンからのリロードで、最後にボルトを戻す音(ボルトキャッチを押す・チャージングハンドルを引く)")]
    public AudioClip boltReleaseSound;
    [Tooltip("チャージングハンドルを引いて戻す音(空なら、Bolt Release Sound)")]
    public AudioClip chargingHandleSound;
    [Tooltip("最後の 1 発を撃ったとき、ボルトが後ろで止まる音")]
    public AudioClip boltLockSound;
    [Tooltip("セレクター(射撃モード)を切り替える音")]
    public AudioClip selectorSound;
    [Tooltip("銃を取り出す音(持ち替えたとき)")]
    public AudioClip drawSound;
    [Tooltip("銃をしまう音(持ち替えるとき)")]
    public AudioClip holsterSound;
    [Range(0f, 1f)] public float handlingVolume = 0.5f;
    [Tooltip("オンにすると、リロードの音を下の時刻では鳴らさず、アニメーションのイベントで鳴らす(WeaponSystem.PlayHandlingSound に MagOut / MagIn / BoltRelease を渡す)")]
    public bool reloadSoundsFromAnimation = false;
    [Tooltip("リロードの中で、マガジンを抜く音を鳴らす時刻(リロードの時間に対する割合)")]
    [Range(0f, 1f)] public float reloadMagOutAt = 0.15f;
    [Tooltip("マガジンを差す音を鳴らす時刻(割合)")]
    [Range(0f, 1f)] public float reloadMagInAt = 0.55f;
    [Tooltip("ボルトを戻す音を鳴らす時刻(割合。薬室が空のリロードだけ)")]
    [Range(0f, 1f)] public float reloadBoltAt = 0.85f;
    [Tooltip("空のマガジンを抜いたとき、そのマガジンを下へ落とす(物として落ちる)。マガジンのアニメ(Magazine Clip)が無い銃だけで効く")]
    public bool dropEmptyMagazine = true;
    [Tooltip("AI が銃の操作音に気づく距離(m)")]
    [Min(0f)] public float handlingHearingRadius = 10f;

    [Header("■ 12. 銃の部品の動き(トリガー・ボルト・ボルトストップ)")]
    [Tooltip("部品は、武器モデルの中のオブジェクトを名前で探す(大文字小文字は区別しない。同じ名前が無ければ、名前を含むもの)。" +
             "見つかった部品と、モデルの中の名前の一覧は、再生中に武器モデルに付く WeaponParts の確認用の欄に出る。" +
             "動かし方: 武器モデルに Animator があればそのパラメータ、Parts Clip があればそのアニメ、どちらも無ければ下の値で自動に動かす")]
    public string triggerPartName = "trigger";
    public string boltPartName = "bolt";
    [Tooltip("ボルトストップ(ボルトキャッチ)の部品の名前")]
    public string boltStopPartName = "bolt catch";
    [Tooltip("トリガーを引く・戻す時間(ミリ秒)")]
    [Unit(UnitAttribute.Ms, "ミリ秒")]
    [Min(0.005f)] public float triggerPullTime = 0.04f;

    [Header("■ 12. 銃の部品のアニメ(部品ごとに、コードが状況に合わせて組み合わせる)")]
    [Tooltip("部品のアニメの、1 秒あたりのコマ数(下のコマの番号の数え方)。0 なら、それぞれのアニメの設定(Frame Rate)")]
    [Min(0f)] public float partsClipFps = 0f;
    [Tooltip("アニメを書き出したモデルと、武器のモデルで、部品の座標の向きが違うときの回転(度)。" +
             "アニメの部品の位置・向きを、この回転で回してから使う(例: Blender で書き出し直したアニメが、元のモデルと 90 度ずれているとき (90, 0, 0))。" +
             "同じファイルから作ったモデルとアニメなら (0, 0, 0)")]
    public Vector3 partsClipRotation = Vector3.zero;
    [Tooltip("アニメを書き出したモデルと、武器のモデルで、部品の座標の大きさが違うときの倍率。アニメの部品の位置に掛ける" +
             "(例: アニメが cm、モデルが 100 倍の大きさの親の下にあるとき 0.01)。同じファイルから作ったモデルとアニメなら 1")]
    [Min(0.000001f)] public float partsClipScale = 1f;
    [Tooltip("トリガーのアニメ。ほかの部品の動きが入っていてもよい(トリガーと、その子の動きだけを使う)。" +
             "1 つのアニメに、全部の部品の動きを、コマを分けて入れて、どの欄にも同じアニメを入れてもよい")]
    public AnimationClip triggerClip;
    [Tooltip("トリガーのコマの範囲。x = 離している、y = 引ききった。引いている量でコマを選ぶ(連射の間は、引いたまま)")]
    public Vector2Int triggerPullFrames;
    [Tooltip("ボルトのアニメ。ボルトと、その子の動きだけを使う(ほかの部品の動きが入っていてもよい)")]
    public AnimationClip boltClip;
    [Tooltip("1 発ぶん(前 → 後ろ → 前)のコマの範囲。連射の速さ(1 発の時間)に合わせて再生する")]
    public Vector2Int boltCycleFrames;
    [Tooltip("最後の 1 発(前 → 後ろで止まる)のコマの範囲。アニメの速さで再生し、終わりのコマのまま止める(リロードまで)")]
    public Vector2Int boltLockFrames;
    [Tooltip("ボルトリリース(後ろ → 前)のコマの範囲。空のマガジンからのリロードで、ボルトを戻す音と同時に、アニメの速さで再生する")]
    public Vector2Int boltReleaseFrames;
    [Tooltip("ボルトストップのアニメ。ボルトストップと、その子の動きだけを使う(ほかの部品の動きが入っていてもよい)")]
    public AnimationClip boltStopClip;
    [Tooltip("ボルトストップのコマの範囲。x = 外れている、y = 掛かっている。ボルトが後ろで止まると掛かり、ボルトを戻すと外れる")]
    public Vector2Int boltStopFrames;

    [Header("■ 12. ほかの部品のアニメ(1 つのアニメに、ほかの部品の動きが入っていてもよい)")]
    [Tooltip("ほかの部品の名前(武器モデルの中のオブジェクトの名前。探し方はトリガー・ボルトと同じ)。" +
             "アニメに、ほかの部品の動きも入っているとき、その部品(と子)の動きだけを使う。見つからなければ、アニメの全部の動きを使う")]
    public string chargingHandlePartName = "charging handle";
    public string selectorPartName = "selector";
    public string magReleasePartName = "magrelease";
    public string magazinePartName = "magazine";
    public string followerPartName = "follower";
    [Tooltip("チャージングハンドルのアニメ(チャージングハンドルと、ラッチの動き)")]
    public AnimationClip chargingHandleClip;
    [Tooltip("チャージングハンドルを引いて戻す(前 → 後ろ → 前)のコマの範囲。始めと終わりは同じ姿勢にする。" +
             "リロードのアニメのイベント ChargingHandle(WeaponSystem.PlayHandlingSound)で、アニメの速さで再生する。" +
             "引いている間、ボルトも 1 往復する(ボルトが後ろで止まっていれば、前へ戻る)")]
    public Vector2Int chargingHandleFrames;
    [Tooltip("セレクター(射撃モードの切り替えレバー)のアニメ。モードの位置を、コマの順に入れておく(例: 0 = 安全、10 = 単発、20 = 連射)")]
    public AnimationClip selectorClip;
    [Tooltip("単発(Semi Auto)の位置のコマ")]
    [Min(0)] public int selectorSemiFrame;
    [Tooltip("3 点バースト(Burst)の位置のコマ")]
    [Min(0)] public int selectorBurstFrame;
    [Tooltip("連射(Full Auto)の位置のコマ")]
    [Min(0)] public int selectorAutoFrame;
    [Tooltip("マガジンリリース(マガジンを外すボタン)のアニメ")]
    public AnimationClip magReleaseClip;
    [Tooltip("ボタンを押して離す(離している → 押している → 離している)のコマの範囲。始めと終わりは同じ姿勢にする。マガジンを抜くとき(MagOut)に、アニメの速さで再生する")]
    public Vector2Int magReleaseFrames;
    [Tooltip("マガジンのアニメ(マガジンの動きだけ。中のフォロワーと弾は、マガジンの子なので一緒に動く)")]
    public AnimationClip magazineClip;
    [Tooltip("マガジンを抜く(差さっている → 抜けた)のコマの範囲。マガジンを抜くとき(MagOut)に再生し、終わりのコマのまま、差すまで待つ")]
    public Vector2Int magOutFrames;
    [Tooltip("マガジンを差す(抜けた → 差さっている)のコマの範囲。マガジンを差すとき(MagIn)に再生する")]
    public Vector2Int magInFrames;
    [Tooltip("フォロワー(マガジンの中で弾を押し上げる板)のアニメ")]
    public AnimationClip followerClip;
    [Tooltip("フォロワーのコマの範囲。x = 弾がいっぱい(下)、y = 空(上)。マガジンの中の弾の数に合わせて、コマを選ぶ")]
    public Vector2Int followerFrames;

    [Header("■ 12. 銃の部品の自動の動き(アニメが無いときの仮の動き)")]
    [Tooltip("アニメ(Animator・Parts Clip)が無いときに、下の値で、部品を仮に動かす。軸や距離がモデルに合っていないと、部品がおかしな向きへ動くので、合わせてからオンにする")]
    public bool partsAutoMotion = false;
    [Tooltip("トリガーを引いたときに回す軸(部品から見た向き)")]
    public Vector3 triggerAxis = Vector3.right;
    [Tooltip("トリガーを引ききったときの角度(度)")]
    public float triggerPullAngle = 12f;
    [Tooltip("ボルトが下がる向き(部品の親から見た向き)")]
    public Vector3 boltAxis = Vector3.back;
    [Tooltip("ボルトが下がる距離(親の単位)")]
    public float boltTravel = 0.08f;
    [Tooltip("1 発の時間のうち、ボルトが下がりきるまでの割合(残りで戻る)")]
    [Range(0.05f, 0.95f)] public float boltBackFraction = 0.4f;
    [Tooltip("ボルトストップが掛かるときに回す軸(部品から見た向き)")]
    public Vector3 boltStopAxis = Vector3.right;
    [Tooltip("ボルトストップが掛かったときの角度(度)")]
    public float boltStopAngle = 10f;
    [Tooltip("ボルトストップが動く時間(ミリ秒)")]
    [Unit(UnitAttribute.Ms, "ミリ秒")]
    [Min(0.005f)] public float boltStopTime = 0.03f;

    [Header("■ 12. 曳光弾(弾の光の筋)")]
    [Tooltip("撃った弾を、光の筋として見せる。本物の弾は速すぎて見えないが、曳光弾は光りながら飛ぶので、目には筋として見える")]
    [Basic]
    public bool tracer = true;
    [Tooltip("何発に 1 発を曳光弾にするか。1 なら全部が曳光弾(見やすい)。本物は、普通の弾 4 発に曳光弾 1 発(5)の詰め方が多い")]
    [Min(1)] public int tracerInterval = 1;
    [Tooltip("曳光剤が燃え尽きる距離(m)。5.56mm の M856 は、約 800m まで光るように作られている。0 なら燃え尽きない")]
    [Min(0f)] public float tracerBurnoutDistance = 800f;
    [Tooltip("燃え尽きる前に、だんだん暗く・細くなる距離(m)")]
    [Min(0f)] public float tracerBurnoutFade = 60f;
    [Tooltip("光の色")]
    [Basic]
    public Color tracerColor = new Color(1f, 0.35f, 0.12f);
    [Tooltip("光の明るさを、本物と同じ物理の明るさ(輝度 cd/m²)で決める。カメラの露出に合わせて見え方が変わる" +
             "(明るい昼は、かすかな点にしか見えず、夜や暗い所では、まぶしく光る)。オフにすると、露出に関係なく、Tracer Intensity の明るさ(前の動き)")]
    public bool tracerPhysicalBrightness = true;
    [Tooltip("光の輝度(cd/m²)。燃えている曳光剤の明るさ。参考: 昼の空は 5000〜10000、昼の地面は 1000〜3000、月夜の地面は 0.01 くらい。大きいほど、昼でも見える")]
    [Min(0f)] public float tracerLuminance = 20000f;
    [Tooltip("光の強さ(Tracer Physical Brightness がオフのとき)。1 で色そのままの明るさ、上げるほどまぶしく光る(ブルームでにじむ)。カメラの露出に左右されない")]
    [Min(0f)] public float tracerIntensity = 4f;
    [Tooltip("光の筋の長さ(cm)。目に残る時間。長さ = 弾の速さ × この時間(cm速 905m で 0.02 なら 18m)")]
    [Range(0.002f, 0.1f)] public float tracerPersistence = 0.02f;
    [Tooltip("銃口からこの距離(m)までは、光の筋を描かない。0 なら、銃口から出ていくように見える")]
    [Min(0f)] public float tracerStartDistance = 0f;
    [Tooltip("光の筋の先頭の、光る玉の大きさ(直径 m)。光の筋は、この玉を飛ぶ向きへ引き延ばした形(後ろへ細くなる)")]
    [Unit(UnitAttribute.Cm, "cm")]
    [Min(0.001f)] public float tracerHeadSize = 0.04f;
    [Tooltip("光の筋を、画面の上で、このピクセル数より細くしない(遠くの曳光弾が消えないように)")]
    [Range(0f, 8f)] public float tracerHeadMinPixels = 3f;
    [Tooltip("引き延ばした玉の、いちばん後ろの太さ(先頭の太さに対する割合)。先頭は丸い玉で、後ろへいくほど細くなる(光が消えていく)。1 なら同じ太さ")]
    [Range(0f, 1f)] public float tracerTailWidthRatio = 0.25f;
    [Tooltip("曳光弾に、本物のライト(点光源)を付けて、通ったまわりの地面や壁を照らす。夜や暗い所でよく効く(影はつけない)")]
    public bool tracerLight = true;
    [Tooltip("ライトの明るさ(ルーメン)。昼の屋外では、ほとんどわからない。参考: マズルフラッシュの光は 3000")]
    [Min(0f)] public float tracerLightLumens = 2000f;
    [Tooltip("ライトが届く距離(m)")]
    [Min(0.1f)] public float tracerLightRange = 12f;
    [Tooltip("銃口からこの距離(m)より先で、ライトを点ける(手前は、マズルフラッシュの光が照らす。自分の銃や顔が毎回光らないように)")]
    [Min(0f)] public float tracerLightStartDistance = 5f;
    [Header("■ 12. 覗き込みの音(銃の位置から鳴る)")]
    [Tooltip("構えるとき(ADS に入る)の音。銃を肩に当てる・頬を付ける・服がこすれる音")]
    public AudioClip adsStartSound;
    [Tooltip("構えをやめるとき(ADS から出る)の音")]
    public AudioClip adsEndSound;
    [Range(0f, 1f)] public float adsVolume = 0.041f;
    [Tooltip("ほかの構えるときの音(任意)。Ads Start Sound と合わせて、毎回ランダムに選ぶ")]
    public AudioClip[] adsStartVariations;
    [Tooltip("ほかの構えをやめるときの音(任意)。Ads End Sound と合わせて、毎回ランダムに選ぶ")]
    public AudioClip[] adsEndVariations;
    [Tooltip("覗き込みの音を、どれだけ銃の位置から鳴らすか(0 = 頭の真ん中、1 = 銃の位置)。" +
             "銃は右肩のすぐ横にあるので、1 だと右耳だけで鳴って不自然(本物は、近くの音でも両耳に届く)。0.6〜0.8 くらい")]
    [Range(0f, 1f)] public float adsSoundSpatialBlend = 0.7f;
    [Tooltip("覗き込みの音の高さを、毎回この割合だけばらつかせる(0.05 = ±5%)")]
    [Range(0f, 0.2f)] public float adsSoundPitchVariation = 0.05f;
    [Tooltip("覗き込みの音の大きさを、毎回この量(dB)だけばらつかせる")]
    [Range(0f, 6f)] public float adsSoundVolumeVariationDb = 1.5f;
    [Tooltip("構えの途中で切り替えたとき(銃を少ししか動かさないとき)の、音の大きさの下限(倍率)。動かした量が少ないほど、小さく鳴る")]
    [Range(0f, 1f)] public float adsSoundMinTravelVolume = 0.35f;

    [Header("■ 12. マズルフラッシュの光")]
    [Tooltip("撃った瞬間に周囲を照らす")]
    public bool muzzleLight = true;
    public Color muzzleLightColor = new Color(1f, 0.75f, 0.4f, 1f);
    [Tooltip("URP 時代の値。HDRP では使わない(下の「光の強さ(ルーメン)」を使う)")]
    public float muzzleLightIntensity = 3f;
    [Tooltip("HDRP での光の強さ(ルーメン)。昼間の屋外は露出が絞られているので、大きい値が要る。暗い・眩しいときは、ここを調整する")]
    public float muzzleLightLumens = 3000f;
    [Tooltip("光に影をつける。切ると軽いが、部品のつなぎ目やすき間から、光が漏れたように見える")]
    public bool muzzleLightShadows = true;
    [Tooltip("光を、銃口(FirePoint)より、前に出す距離(m)。HDRP の光は距離で急に強くなるので、銃口のすぐ近くに置くと、銃の手前の部品だけが強く光る。0.2〜0.4 くらい")]
    [Unit(UnitAttribute.Cm, "センチ")] public float muzzleLightForwardOffset = 0.3f;
    [Tooltip("光が届く距離(m)")]
    public float muzzleLightRange = 6f;
    [Tooltip("光っている時間(ミリ秒)")]
    [Unit(UnitAttribute.Ms, "ミリ秒")] public float muzzleLightDuration = 0.05f;

    [Header("■ 12. 薬莢")]
    [Tooltip("撃つたびに薬莢を排出する")]
    [Basic]
    public bool ejectShells = true;
    [Tooltip("薬莢のプレハブ。未設定なら真鍮色の簡易な薬莢を自動で作る。出る位置は武器モデル内の『EjectionPort』(なければ銃の右側)")]
    public GameObject shellPrefab;
    [Tooltip("簡易な薬莢の大きさ(mm)。直径・長さ")]
    [Unit(UnitAttribute.Mm, "mm")] public Vector2 shellSize = new Vector2(0.01f, 0.045f);
    [Tooltip("排出の速さ(武器から見た 右・上・前 m/s)")]
    public Vector3 shellEjectVelocity = new Vector3(2.5f, 1.2f, -0.3f);
    [Tooltip("排出の速さのばらつき(割合)")]
    [Range(0f, 1f)] public float shellEjectRandomness = 0.3f;
    [Tooltip("回転の速さ(rad/s)")]
    public float shellSpin = 25f;
    [Tooltip("薬莢が消えるまでの時間(秒)")]
    public float shellLifetime = 8f;
    [Tooltip("地面に残る薬莢の数の上限。超えたら、いちばん古い薬莢を使い回す")]
    [Min(1)] public int shellMaxCount = 100;
    [Tooltip("薬莢が床に落ちたときの音(ランダムに選ぶ)")]
    public AudioClip[] shellDropClips;
    [Range(0f, 1f)] public float shellDropVolume = 0.4f;

    // ============================================================
    // 構えているときの手前のボケ(ViewmodelBlur が読む。武器ごとに、サイトの距離が違うので、武器データで決める)
    // ============================================================
    [Header("■ 13. 構えたときの手前のボケ")]
    [Tooltip("オフにすると、この武器では、手前をぼかさない")]
    [Basic]
    public bool adsBlur = true;

    [Header("　13-1. 目の映像(メインカメラ)のボケ。照準器の外側に見える、銃の本体などがぼける")]
    [Tooltip("ぼけの強さ。0 でぼかさない、1 で最大(HDRP の上限。画面の高さの約 0.7%)。アイアンサイトは 0.1 前後、が目安")]
    [Range(0f, 1f)] public float adsBlurMainStrength = 0.15f;
    [Tooltip("目からこの距離(m)より近いものは、最大のぼけ")]
    public float adsBlurMainFullDistance = 0.7f;
    [Tooltip("目からこの距離(m)より遠いものは、ぼけない。上の距離より大きくする")]
    public float adsBlurMainEndDistance = 1.0f;

    [Header("　13-2. スコープの映像(スコープカメラ)のボケ。スコープの中に映る、手前のもの(フロントサイトなど)がぼける")]
    [Tooltip("ぼけの強さ。0 でぼかさない、1 で最大。照準器がない武器では、関係ない")]
    [HideInInspector] [Range(0f, 1f)] public float adsBlurScopeStrength = 1f;
    [Tooltip("スコープのカメラからこの距離(m)より近いものは、最大のぼけ")]
    [HideInInspector] public float adsBlurScopeFullDistance = 0.5f;
    [Tooltip("スコープのカメラからこの距離(m)より遠いものは、ぼけない。上の距離より大きくする")]
    [HideInInspector] public float adsBlurScopeEndDistance = 0.8f;

    [Header("　13-3. 品質・切り替わり(二つのカメラで共通)")]
    [Tooltip("ぼかしの品質(サンプル数)。大きいほどきれいだが重い")]
    [Range(3, 8)] public int adsBlurSampleCount = 8;
    [Tooltip("構える動き(0〜1)がこの値を超えたら、ぼけ始める。0 でも、腰だめではぼけない")]
    [Range(0f, 0.99f)] public float adsBlurStartAim = 0.7f;
    [Tooltip("ぼけが出きるまでの時間(ミリ秒)。長いほど、ゆっくりぼける")]
    [Unit(UnitAttribute.Ms, "ミリ秒")]
    public float adsBlurFadeInTime = 0.6f;
    [Tooltip("ぼけが消えるまでの時間(ミリ秒)")]
    [Unit(UnitAttribute.Ms, "ミリ秒")]
    public float adsBlurFadeOutTime = 0.25f;

    // ============================================================
    public float FireInterval => 60f / Mathf.Max(rpm, 1f);

    /// <summary>空気抵抗の強さ(1/m)。速さは、距離とともに v = 弾速 × e^(-強さ × 距離) で落ちる(速さの 2 乗に比例する抵抗)</summary>
    public float BulletDragPerMeter => bulletSpeedAt300m > 0f && bulletSpeedAt300m < bulletSpeed ? Mathf.Log(bulletSpeed / bulletSpeedAt300m) / 300f : 0f;

    /// <summary>距離 distance までの、平均の速さ(空気抵抗で遅くなる分を含む。ゼロインの計算用)</summary>
    public float AverageBulletSpeed(float distance)
    {
        float k = BulletDragPerMeter;
        if (k <= 0f || distance <= 0f) return bulletSpeed;
        float time = (Mathf.Exp(k * distance) - 1f) / (k * bulletSpeed);   // その距離まで飛ぶのにかかる時間
        return distance / time;
    }
    public FireMode DefaultFireMode => availableModes != null && availableModes.Length > 0
        ? availableModes[0]
        : FireMode.SemiAuto;
}
