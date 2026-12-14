using UnityEngine;

/// <summary>
/// プレイヤーの移動・姿勢・視点・スタミナ・リーン・ADS状態・足音。
/// 人の体らしさ: 向きで変わる速度 / 慣性 / 歩幅に同期した頭の揺れと足音 / 着地の衝撃 /
/// 時間のかかる姿勢変更と天井チェック / 疲労 / 坂道。
/// 武器の挙動は WeaponSystem が担当し、ここの公開プロパティを読む。
/// </summary>
[RequireComponent(typeof(CharacterController))]
public partial class FpsPlayer : MonoBehaviour
{
    public enum PlayerState { Stand, Crouch, Prone, Sprint }

    // ============================================================
    // 設定
    // ============================================================
    [Header("=== 移動速度 ===")]
    public float walkSpeed = 2.8f;
    public float crouchSpeed = 1.0f;
    public float proneSpeed = 0.4f;
    public float sprintSpeed = 5.0f;
    [Tooltip("ADS中の移動速度の倍率")]
    public float adsMoveSpeedMultiplier = 0.4f;
    [Tooltip("横歩きの速度の倍率")]
    [Range(0.1f, 1f)] public float strafeSpeedMultiplier = 0.8f;
    [Tooltip("後ろ歩きの速度の倍率")]
    [Range(0.1f, 1f)] public float backwardSpeedMultiplier = 0.6f;

    [Header("=== 慣性(体の重さ。力で速さを変える) ===")]
    [Tooltip("歩き出し・同じ向きに速くなるときの加速(m/秒²)。大きいほど、キビキビ走り出す。目安: 歩きが最高速に届くまで、約 0.3 秒 = 10")]
    public float acceleration = 10f;
    [Tooltip("ダッシュの加速(m/秒²)。歩きより小さい = 走り出しに時間がかかる")]
    public float sprintAcceleration = 5f;
    [Tooltip("止まる・減速する・逆向きへ切り替えるときの、ブレーキの強さ(m/秒²)。大きいほど、すぐ止まる。向きを変えるときは、今の速さを消してから逆へ進むので、速く動いているほど、切り替えに時間がかかる(力の上限が決める。特別な補正はしない)")]
    public float deceleration = 16f;
    [Tooltip("加速・ブレーキの力が、0 から最大まで立ち上がる時間(秒)。0 = 一瞬で最大(動き出し・停止が、ガクッとなる)。大きいほど、動き出しがなめらかで、立ち上がりに時間がかかる")]
    [Min(0f)] public float accelRampTime = 0f;
    [Tooltip("空中で、向きを変えられる力(m/秒²)。0 = 全く変えられない")]
    [Min(0f)] public float airAcceleration = 2f;

    [Header("=== 坂道 ===")]
    [Tooltip("上り坂(slopeLimit の角度)での速度の倍率")]
    [Range(0.1f, 1f)] public float uphillSpeedMultiplier = 0.6f;
    [Tooltip("下り坂(slopeLimit の角度)での速度の倍率")]
    [Range(1f, 1.5f)] public float downhillSpeedMultiplier = 1.1f;
    [Tooltip("CharacterController の Slope Limit を超える急斜面で滑り落ちる加速度の倍率")]
    public float slideAcceleration = 1.0f;

    [Header("=== カメラ ===")]
    public float mouseSensitivity = 2.0f;
    public float minVerticalAngle = -90f;
    public float maxVerticalAngle = 90f;
    public float standCameraHeight = 1.6f;
    public float crouchCameraHeight = 0.9f;
    public float proneCameraHeight = 0.3f;
    [Tooltip("カメラの高さを、体のモデルの頭の高さ(アニメーションの頭の骨)に合わせる。しゃがんで止まっているときは低く、歩く・走るときはアニメのとおり少し高くなる。" +
             "姿勢の切り替えも、アニメの動きに合わせて上下する。体のモデルが無いときは、Stand / Crouch / Prone Camera Height を使う")]
    public bool cameraHeightFollowsHead = true;
    [Tooltip("頭の骨(首の上の付け根)から、目までの高さ(m)。カメラの高さ = 頭の骨の高さ + これ")]
    public float headBoneToEyeHeight = 0.1f;
    [Tooltip("頭の高さを追う時間(秒)。大きいほど、アニメの細かい上下(歩くときの揺れ)にカメラが引っ張られない(歩くときの揺れは、頭の揺れの設定で出す)")]
    [Range(0.02f, 1f)] public float headHeightFollowTime = 0.25f;
    [Tooltip("立つ・しゃがむ・伏せるの切り替え中だけ使う、頭の高さを追う時間(秒)。小さいほど、カメラがアニメの頭の動きにぴったり付く(上の時間のままだと、カメラが遅れて、アニメとずれる)。切り替えが終わると、上の時間に戻る")]
    [Range(0.01f, 0.5f)] public float stanceHeadFollowTime = 0.05f;
    [Tooltip("姿勢を切り替えてから、上の速い追従を使い続ける時間(秒)。アニメの切り替えと、体が落ち着くまでの時間より、少し長くする")]
    [Range(0.1f, 2f)] public float stanceHeadFollowDuration = 0.8f;
    [Tooltip("立っているときの、カメラの前後の位置(m。ルートから見て、前がプラス)")]
    public float cameraForwardOffset = 0.0f;
    [Tooltip("しゃがんでいるときの、カメラの前後の位置(m)。切り替えのときは、姿勢の切り替えの時間をかけて、なめらかに動く。銃はカメラの子なので、一緒に動く")]
    public float crouchCameraForwardOffset = 0.0f;
    [Tooltip("伏せているときの、カメラの前後の位置(m)。銃はカメラの子なので、一緒に動く")]
    public float proneCameraForwardOffset = 0.0f;
    [Tooltip("下を向くと、背骨と首が曲がって、頭(カメラ)は前下へ、上を向くと後ろへ動く。体の傾き(FirstPersonBody の Spine Pitch Follow)と同じ曲げ方をする。オフなら、カメラはその場で回るだけ")]
    public bool headFollowsSpine = true;
    [Tooltip("自分の体の両腕を、IK で銃の握り位置(武器モデルの Socket_Hand_Right / Socket_Hand_Left)へ届かせる(試し)。オフにすると、腕はアニメーションのまま。" +
             "手の向きのずれ・肘の向きは、再生中に付く FirstPersonBody で調整する")]
    public bool armIK = true;
    [Tooltip("曲がる関節の、目からの深さ(m)。x = 腹、y = 胸、z = 胸の上、w = 首。体のモデル(FirstPersonBody)があるときは使わない(モデルの実際の関節の位置を使う)")]
    public Vector4 spineJointDepths = new Vector4(0.62f, 0.47f, 0.37f, 0.17f);

    [Header("=== 手と指(腕の IK のとき。すべての銃で共通)===")]
    [Tooltip("手の向きを、銃の握りの目印(Socket_Hand_Right / Socket_Hand_Left。無ければ銃)に、自動で合わせる。手の骨の形(手首→中指の向き、手のひらの向き)を、" +
             "実際の骨の位置から計算するので、モデルが違っても合う。オフにすると、手の骨の向きを、目印の向きにそのまま合わせる(前の動き)")]
    public bool handAutoAlign = true;
    [Tooltip("握りの目印を、手のひらのどこに合わせるか。0 = 手首、0.5 = 手のひらの真ん中、1 = 指の付け根")]
    [Range(0f, 1f)] public float gripPalmOffset = 0.5f;
    [Tooltip("右手の指が向く向き(握りの目印から見た 右・上・前)。グリップを握る右手は、前を向く")]
    public Vector3 rightHandFingerDirection = new Vector3(0f, 0f, 1f);
    [Tooltip("右手の甲が向く向き(握りの目印から見た 右・上・前)。グリップを握る右手は、甲が右を向き、手のひらがグリップ(左)を向く")]
    public Vector3 rightHandBackDirection = new Vector3(1f, 0f, 0f);
    [Tooltip("左手の指が向く向き。ハンドガードを下から支える左手は、前やや右を向く")]
    public Vector3 leftHandFingerDirection = new Vector3(0.5f, 0f, 0.85f);
    [Tooltip("左手の甲が向く向き。ハンドガードを下から支える左手は、甲が下を向き、手のひらが上(ハンドガード)を向く")]
    public Vector3 leftHandBackDirection = new Vector3(0f, -1f, 0f);
    [Tooltip("右手の親指の曲げ具合(0 = 伸ばす、1 = いっぱいに曲げる)")]
    [Range(0f, 1f)] public float rightThumbCurl = 0.5f;
    [Tooltip("右手の人差し指の曲げ具合(引き金に軽く掛ける)")]
    [Range(0f, 1f)] public float rightIndexCurl = 0.35f;
    [Tooltip("右手の中指・薬指・小指の曲げ具合(グリップを握る)")]
    [Range(0f, 1f)] public float rightFingerCurl = 0.85f;
    [Tooltip("左手の親指の曲げ具合")]
    [Range(0f, 1f)] public float leftThumbCurl = 0.4f;
    [Tooltip("左手の人差し指の曲げ具合")]
    [Range(0f, 1f)] public float leftIndexCurl = 0.6f;
    [Tooltip("左手の中指・薬指・小指の曲げ具合(ハンドガードに巻き付ける)")]
    [Range(0f, 1f)] public float leftFingerCurl = 0.7f;
    [Header("=== 足の IK(坂道・段差で、足を地面に付ける)===")]
    [Tooltip("坂道や段差で、両足を地面に付ける。足の下の地面の高さに合わせて、足を上げ下げし、低いほうの足が届くように腰を下げる。" +
             "足の裏も、地面の傾きに合わせる。空中・伏せでは使わない")]
    public bool footIK = true;
    [Tooltip("足を上げ下げする量の上限(m)。これより高い段差・深い穴には合わせない")]
    [Min(0f)] public float footMaxAdjust = 0.4f;
    [Tooltip("足の裏を、地面の傾きに合わせる割合(0 = アニメのまま、1 = 地面と平行)")]
    [Range(0f, 1f)] public float footAlignToGround = 0.8f;
    [Tooltip("足と腰の高さが、地面の高さに追いつくまでの時間(秒)。小さいほど速く合う。大きいと、段差でなめらか")]
    [Range(0.01f, 0.5f)] public float footFollowTime = 0.08f;

    [Header("=== 銃を持っているときの体の曲げ方(腰だめ)===")]
    [Tooltip("オンにすると、腰だめでも、上下を向いたときに、肩・腕・銃・頭を一つに固めて、背骨で曲げる(下の割合と配り方)。" +
             "銃はカメラと一緒に、向いた角度の全部を回るので、肩も同じだけ回らないと、手が銃から離れる。" +
             "オフにすると、今までどおり(FirstPersonBody の Spine Pitch Follow の割合を、首まで使って配る)")]
    public bool hipWaistBend = true;
    [Tooltip("腰だめで、上下を向いた角度のうち、背骨で曲げる割合。1 なら、肩が銃と同じだけ回り、手が離れない")]
    [Range(0f, 1f)] public float hipSpinePitchFollow = 1f;
    [Tooltip("腰だめの、曲げる角度の配り方。x = 腹、y = 胸、z = 胸の上、w = 首。首を曲げると、その分、肩が銃より少なく回り、手が離れる。合計を 1 にする")]
    public Vector4 hipSpineShares = new Vector4(0.45f, 0.35f, 0.2f, 0f);
    [Tooltip("上を向くときは、腰をあまり反らせず、首で上を向く(下の Look Up Spine Shares の配り方)。実際の人は、腰は少ししか反らない。" +
             "オフにすると、上を向くときも、下を向くときと同じ配り方(腰から大きく反る)")]
    public bool lookUpWithNeck = true;
    [Tooltip("上を向くときの、曲げる角度の配り方(銃を持っているとき・ADS 中)。x = 腹、y = 胸、z = 胸の上、w = 首。首を多くするほど、頭(カメラ)の動きが小さい。" +
             "そのかわり、銃が肩より多く回るので、上を向きすぎると、左手がハンドガードから離れやすい。合計を 1 にする")]
    public Vector4 lookUpSpineShares = new Vector4(0.15f, 0.15f, 0.1f, 0.6f);
    [Header("=== ADS 中は腰から曲げる(外すときは Ads Waist Bend をオフ)===")]
    [Tooltip("ADS 中に上下を向くと、肩・腕・銃・頭を一つに固めたまま、腰から体を曲げる(首は曲げない)。ストックが肩から浮かない。" +
             "頭が銃に寄る動きと同じ進み具合で、腰だめの曲げ方となめらかに混ぜる。オフにすると、今までどおり(ADS 中も首まで使って曲げる)")]
    public bool adsWaistBend = true;
    [Tooltip("ADS 中に、上下を向いた角度のうち、背骨で曲げる割合。1 = 向いた角度を全部、背骨で曲げる(肩と銃が一緒に回る)")]
    [Range(0f, 1f)] public float adsSpinePitchFollow = 1f;
    [Tooltip("ADS 中の、曲げる角度の配り方。x = 腹、y = 胸、z = 胸の上、w = 首。首を 0 にすると、頬がストックから離れない。合計を 1 にする")]
    public Vector4 adsSpineShares = new Vector4(0.45f, 0.35f, 0.2f, 0f);
    [Tooltip("ADS 中に、上を向ける限界(度。マイナスが上)。ADS に入ったときに外を向いていても、押し戻さない(それ以上、外へ向けないだけ)")]
    public float adsMinVerticalAngle = -70f;
    [Tooltip("ADS 中に、下を向ける限界(度)")]
    public float adsMaxVerticalAngle = 70f;
    public float normalFOV = 60f;

    [Header("=== 頭の揺れ(歩幅に同期) ===")]
    [Tooltip("1歩の長さ(m)。この距離進むごとに足音が1回鳴り、頭が1回沈む")]
    public float stepLengthWalk = 0.7f;
    public float stepLengthSprint = 1.1f;
    public float stepLengthCrouch = 0.5f;
    public float stepLengthProne = 0.35f;
    [Tooltip("上下の揺れ(m)")]
    public float bobVerticalWalk = 0.025f;
    public float bobVerticalSprint = 0.06f;
    public float bobVerticalCrouch = 0.015f;
    public float bobVerticalProne = 0.01f;
    [Tooltip("ダッシュ中だけ、視線も上下に揺らす角度(度)。足が着く瞬間に下へ、1歩の真ん中で上へ向く(うなずくような揺れ)。0 なら、ダッシュ中も位置だけで揺れる")]
    public float bobPitchSprint = 0.8f;
    [Tooltip("左右の揺れ(上下の揺れに対する比)")]
    public float bobHorizontalRatio = 0f;
    [Tooltip("左右の傾き(度。上下の揺れ1cmあたり)")]
    public float bobRollPerCm = 0f;
    [Tooltip("ADS中の揺れの倍率")]
    [Range(0f, 1f)] public float adsBobScale = 0.2f;

    [Header("=== ADS の切り替え ===")]
    [Tooltip("ADS の切り替え(右クリック)を、次に受け付けるまでの最短の間(秒)。連打しても、これより速くは切り替わらない(銃がブルブルしない)")]
    public float adsToggleCooldown = 0.15f;

    [Header("=== 着地の衝撃 ===")]
    [Tooltip("着地とみなす、落ちた高さの最小(m)。坂道を下る・滑り落ちるときに、地面から一瞬離れて付くのを、着地とみなさない(着地音が連打されない)。ジャンプしたときは、高さに関係なく着地とみなす")]
    public float landMinFallHeight = 0.4f;
    [Tooltip("この落下速度(m/s)を超えると衝撃が出始める")]
    public float landImpactMinSpeed = 3f;
    [Tooltip("着地の衝撃で、頭が沈む量の最大(m。落下速度1m/sあたり)。バネで、沈んで戻る")]
    public float landDipPerSpeed = 0.0125f;
    public float landDipMax = 0.12f;
    [Tooltip("頭(カメラ)の揺れのバネの速さ(Hz)。踏み切り・着地の沈みとうなずきが、揺れて戻る速さ。大きいほど、キビキビ戻る")]
    [Min(0.1f)] public float headSpringFrequency = 1.75f;
    [Tooltip("頭の揺れ止まりの強さ。1 = 行き過ぎずに戻る、小さいほど、揺れが残る")]
    [Range(0.05f, 1.5f)] public float headSpringDamping = 0.7f;
    [Tooltip("着地の衝撃で、視線が下へうなずく角度(度。落下速度1m/sあたり)。バネで揺れて、元の向きに戻る(狙いの向きは変わらない)")]
    public float landPitchPerSpeed = 0.3f;
    [Tooltip("着地の衝撃で、視線がうなずく角度の上限(度)")]
    public float landPitchMax = 3f;
    [Tooltip("落下速度1m/sあたり、着地後に移動が遅くなる時間(秒)")]
    public float landSlowdownPerSpeed = 0.08f;
    [Tooltip("着地直後の移動速度の倍率")]
    [Range(0.1f, 1f)] public float landSlowdownMultiplier = 0.5f;

    [Header("=== 体のモデル(Swat)の位置 ===")]
    [Tooltip("モデルの位置のずれ(プレイヤーから見た 右・上・前、単位 m)。スクリプトが毎フレームモデルの位置を決めるので、Hierarchy で Swat を動かしても反映されない。ここで調整する。足が地面に埋まるなら Y を上げ、浮くなら下げる。カメラが頭に入るなら Z を下げる(後ろへ)")]
    public Vector3 bodyModelOffset = Vector3.zero;
    [Tooltip("モデルの向きのずれ(度)。Y で左右に回す")]
    public float bodyModelYaw = 0f;

    [Header("=== 姿勢(当たり判定) ===")]
    public float standHeight = 1.7f;
    public float crouchHeight = 0.9f;
    public float proneHeight = 0.3f;
    public float standRadius = 0.4f;
    public float crouchRadius = 0.3f;
    public float proneRadius = 0.25f;
    [Tooltip("立つ⇔しゃがむ にかかる時間(秒)")]
    public float crouchTransitionTime = 0.3f;
    [Tooltip("伏せる/伏せから起きる にかかる時間(秒)。この間は撃てずADSもできない")]
    public float proneTransitionTime = 1.0f;

    [Header("=== ジャンプ ===")]
    public float jumpHeight = 0.8f;
    [Tooltip("踏み切りの「タメ」: 跳んだ瞬間に、頭(カメラ)が沈む量(m)。着地と同じバネで、沈んで戻る")]
    public float jumpTakeoffDip = 0.02f;
    [Tooltip("踏み切りの「タメ」: 跳んだ瞬間に、視線が下へうなずく角度(度)。バネで戻り、狙いの向きは変わらない")]
    public float jumpTakeoffPitch = 0.75f;
    public float gravity = -15f;
    public float jumpCooldown = 0.2f;
    [Tooltip("足場の端から離れても、この時間(秒)の間は、まだ跳べる(『押したのに跳べない』を防ぐ)。0 でオフ")]
    public float coyoteTime = 0.1f;
    [Tooltip("着地の少し前などに押したジャンプを、この時間(秒)だけ覚えておき、跳べるようになったら実行する。0 でオフ")]
    public float jumpBufferTime = 0.12f;
    [Tooltip("着地してから次にジャンプできるまでの時間(秒)。足を踏ん張り直す時間")]
    public float landJumpRecovery = 0.35f;
    [Tooltip("落下速度1m/sあたり、着地後にジャンプできない時間を延ばす量(秒)")]
    public float landJumpRecoveryPerSpeed = 0.04f;
    public float jumpStaminaCost = 20f;
    public float maxFallSpeed = -15f;
    public float fallGravityMultiplier = 1.5f;

    [Header("=== スタミナ ===")]
    public float maxStamina = 100f;
    public float sprintStaminaCost = 15f;
    public float staminaRegenRate = 5f;
    public float staminaRegenDelay = 2f;
    public float staminaRedThreshold = 30f;

    [Header("=== リーン(Q / E) ===")]
    public float leanAngle = 25f;
    public float leanSpeed = 8f;
    public float leanOffset = 0.2f;
    [Tooltip("リーンで、腰から上(腹・胸・胸の上・首)を横に曲げる。カメラは、曲げた頭と同じ所・同じ傾きになる(体のモデルの関節の位置で計算する)。" +
             "オフにすると、前の動き(カメラを Lean Offset だけ横へずらして、Lean Angle だけ傾ける。体は曲げない)")]
    public bool leanBendsBody = true;
    [Tooltip("リーンの傾き(Lean Angle)を、腹・胸・胸の上・首に配る割合(x = 腹、y = 胸、z = 胸の上、w = 首)。" +
             "合計を 1 にすると、カメラ(頭)の傾きが Lean Angle になる。腰に多いほど、頭が大きく横へ出る(Lean Offset の代わり)")]
    public Vector4 leanSpineShares = new Vector4(0.6f, 0.25f, 0.15f, 0f);
    [Tooltip("腰から上を曲げるのに加えて、頭を横へずらす量(m)。体ごと寄るぶん。0 なら、曲げた分だけ動く")]
    public float leanExtraOffset = 0f;
    [Tooltip("リーンしきったとき、頭(カメラ)を横へ出す量(m)。この量に届くように、腰から上を曲げる角度を自動で決める" +
             "(キャラの背の高さや関節の位置が変わっても、同じだけ出る)。頭の傾きも、その角度になる。" +
             "0 なら自動で決めず、Lean Angle の角度で曲げる。Lean Angle は、傾く向きと、傾く速さの基準に使う")]
    [Min(0f)] public float leanHeadOffset = 0.2f;
    [Tooltip("自動で決める曲げの角度の上限(度)。体が短くて届かないときは、この角度で止める")]
    [Range(5f, 60f)] public float leanMaxBendAngle = 40f;
    [Tooltip("壁が近いときは、頭(カメラ)が壁に入らないところまでしか、リーンしない(頭が動く横の向きに、壁があるかを調べる)")]
    public bool leanWallCheck = true;
    [Tooltip("頭の大きさ(半径 m)。リーンしたとき、頭の中心を壁からこれだけ離す")]
    [Min(0.01f)] public float leanHeadRadius = 0.15f;
    [Tooltip("(確認用)自動で決めた、リーンしきったときの曲げの角度(度)と、そのときに頭が横へ出る量(m)")]
    public float dbgLeanBendAngle, dbgLeanHeadShift;

    [Header("=== アニメーション ===")]
    public float animSmoothSpeed = 10f;
    [Tooltip("ちょい押ししても、アニメーションが最後まで反応するよう、動き出してから最低これだけ(秒)『動いている』ことにする。キーを離しても、この間は歩きのアニメーションが続く。0 でオフ")]
    public float animMinMoveTime = 0.35f;
    [Tooltip("歩きのブレンド(MoveX / MoveZ)が変わるまでの時間(秒)。止まったとき、足が一瞬で戻らないよう、なめらかに 0 へ向かう。0 で一瞬(前の動き)。0.1〜0.2 が目安")]
    public float moveBlendSmoothTime = 0.12f;
    public Animator targetAnimator;
    [Tooltip("一人称で、自分の体と腕を見せる(頭を消し、視点の上下に合わせて体が傾き、両腕が武器を握る)。人型(Humanoid)のモデルが必要")]
    public bool useFirstPersonBody = true;

    // ---------------- 足音 ----------------
    [Header("=== 歩行音 ===")]
    public AudioSource footstepAudioSource;
    [Range(0f, 1f)] public float footstepVolume = 0.5f;
    public float footstepPitchMin = 0.9f;
    public float footstepPitchMax = 1.1f;

    public AudioClip[] walkConcreteClips;
    public AudioClip[] walkGrassClips;
    public AudioClip[] walkWoodClips;
    public AudioClip[] walkMetalClips;
    public AudioClip[] walkDefaultClips;

    public AudioClip[] sprintConcreteClips;
    public AudioClip[] sprintGrassClips;
    public AudioClip[] sprintWoodClips;
    public AudioClip[] sprintMetalClips;
    public AudioClip[] sprintDefaultClips;

    [Header("=== ジャンプ離陸音 ===")]
    public AudioSource jumpAudioSource;
    public AudioClip[] jumpConcreteClips;
    public AudioClip[] jumpGrassClips;
    public AudioClip[] jumpWoodClips;
    public AudioClip[] jumpMetalClips;
    public AudioClip[] jumpDefaultClips;
    [Range(0f, 1f)] public float jumpVolume = 0.7f;

    [Header("=== 着地音 ===")]
    public AudioSource landAudioSource;
    public AudioClip[] landConcreteClips;
    public AudioClip[] landGrassClips;
    public AudioClip[] landWoodClips;
    public AudioClip[] landMetalClips;
    public AudioClip[] landDefaultClips;
    [Range(0f, 1f)] public float landVolume = 0.6f;

    [Header("=== 装備の音(歩くと、体の装備がカチャカチャ鳴る)===")]
    [Tooltip("装備の音(ランダムに選ぶ)。1 歩ごとに、足音に少し遅れて鳴る。ジャンプ・着地でも鳴る。しゃがみ・伏せでは小さい")]
    public AudioClip[] gearClips;
    [Range(0f, 1f)] public float gearVolume = 0.3f;
    [Tooltip("ダッシュ中の、装備の音の大きさの倍率")]
    public float gearSprintMultiplier = 1.6f;
    [Tooltip("足音から、装備の音が鳴るまでの遅れ(秒)。体が揺れてから、装備が揺れる")]
    [Range(0f, 0.3f)] public float gearDelay = 0.05f;

    [Header("=== 息の音(スタミナが減ると、息が荒くなる)===")]
    [Tooltip("息を吸う音(ランダムに選ぶ)")]
    public AudioClip[] breathInClips;
    [Tooltip("息を吐く音(ランダムに選ぶ)。吸う音と交互に鳴らす。片方だけでもよい")]
    public AudioClip[] breathOutClips;
    [Range(0f, 1f)] public float breathVolume = 0.35f;
    [Tooltip("スタミナがこの割合より少ないと、息が聞こえ始める")]
    [Range(0f, 1f)] public float breathStartStamina = 0.6f;
    [Tooltip("1 呼吸(吸って吐く)の時間(秒)。x = スタミナが 0 のとき(速い)、y = 聞こえ始めのとき")]
    public Vector2 breathCycle = new Vector2(1.2f, 3f);
    [Tooltip("ADS 中の、息の大きさの倍率(狙うときは、息を抑える)")]
    [Range(0f, 1f)] public float breathAdsScale = 0.4f;

    [Header("=== AI が気づく距離 ===")]
    [Tooltip("AI が足音に気づく距離(m。立って歩いたとき)。ダッシュは 2 倍。しゃがみ・伏せは、足音の大きさに合わせて短くなる")]
    [Min(0f)] public float footstepHearingRadius = 15f;

    private AudioSource gearAudioSource;
    private AudioSource breathAudioSource;
    private float gearPlayTime = -1f;   // 装備の音を鳴らす時刻(足音から少し遅れて)
    private float gearPlayVolume;
    private float nextBreathTime;
    private bool breathInNext = true;

    // ============================================================
    // 外部公開(WeaponSystem などが読む)
    // ============================================================
    public Camera PlayerCamera { get; private set; }
    public bool IsAiming { get; private set; }
    public bool IsGrounded { get; private set; }
    public bool IsJumping { get; private set; }
    public bool IsMoving { get; private set; }
    public float CurrentSpeed => moveVelocity.magnitude;
    /// <summary>体から見た水平方向の移動速度(x = 右, z = 前)</summary>
    public Vector3 LocalMoveVelocity => transform.InverseTransformDirection(new Vector3(moveVelocity.x, 0f, moveVelocity.z));
    /// <summary>歩数(小数)。足音・カメラの揺れ・銃の移動ブレが、これに同期する</summary>
    public float StepPhase => stepPhase;
    public float CurrentLean => currentLean;
    /// <summary>視点の上下の角度(度)。下を向くとプラス</summary>
    public float LookPitch => verticalRotation;
    /// <summary>
    /// このフレームのマウスの動きのうち、実際に視点を動かした分(FpsInput.Look と同じ単位)。
    /// 上下の限界で止まっているときは、それ以上の上下の動きを含まない(武器のマウススウェイは、これで揺らす)
    /// </summary>
    public Vector2 EffectiveLook { get; private set; }
    /// <summary>このフレームに、実際に視点を回した角度(度)。x = 右へ回った量、y = 上へ向いた量。感度や上下の限界は、すでに反映済み(武器の、視点を動かしたときの遅れが使う)</summary>
    public Vector2 EffectiveLookDegrees { get; private set; }
    public float Stamina => stamina;
    public PlayerState State => isSprinting ? PlayerState.Sprint : stance;

    /// <summary>姿勢を変えている最中(この間は撃てず、ADSもできない)</summary>
    public bool IsChangingStance => Time.time < stanceLockUntil;

    /// <summary>直立・リーンなし・揺れなしのときのカメラの位置(プレイヤーのローカル座標)。武器をカメラに付けるときの基準</summary>
    public Vector3 CameraRestPosition => new Vector3(0f, standCameraHeight, cameraForwardOffset);

    // デバッグ表示用
    public float CameraHeight => PlayerCamera != null ? PlayerCamera.transform.localPosition.y : 0f;
    public float BodyHeight => controller != null ? controller.height : 0f;
    public float WorldY => transform.position.y;
    public float SlopeAngle => IsGrounded ? GroundAngle : 0f;
    public float VerticalSpeed => velocity.y;
    public float JumpLockRemaining => Mathf.Max(0f, jumpLockedUntil - Time.time);

    /// <summary>スタミナの残りの割合 0(切れ)〜1(満タン)。疲労の効き方は武器データ(倍率)が決める</summary>
    public float StaminaRatio => Mathf.Clamp01(stamina / Mathf.Max(maxStamina, 1f));

    /// <summary>true の間はADSできない(武器切り替え中など)</summary>
    public bool AimLocked { get; set; }

    public void ForceStopAiming() => IsAiming = false;

    /// <summary>射撃の反動で視点を跳ね上げる。pitch=上向き(度)、yaw=左右の一瞬のブレ(度)。</summary>
    public void AddCameraRecoil(float pitch, float yaw)
    {
        pendingRecoilPitch = Mathf.Clamp(pendingRecoilPitch + pitch, -30f, 30f);
        recoilYawOffset = Mathf.Clamp(recoilYawOffset + yaw, -15f, 15f);
    }

    // ============================================================
    // 内部状態
    // ============================================================
    private CharacterController controller;
    private WeaponSystem weapons;
    private Vector3 adsHeadOffset;   // ADS の頬付けで、頭(カメラ)を銃へ寄せている量(体から見た向き)
    /// <summary>ADS の頬付けで、カメラを動かした量(カメラから見た向き)。武器は、この分を差し引いて置く</summary>
    public Vector3 AppliedAdsHeadOffset { get; private set; }
    private FirstPersonBody firstPersonBody;
    private static readonly float[] SpineShares = { 0.25f, 0.25f, 0.2f, 0.3f };   // 曲げる角度の配り方(腹・胸・胸の上・首)。FirstPersonBody と同じ
    private readonly Vector3[] spinePivots = new Vector3[4];
    private readonly float[] spineAngles = new float[4];
    private Quaternion appliedBendRotation = Quaternion.identity;   // カメラの位置に効かせた、背骨の曲げ(上下の曲げとリーンの横曲げ)をまとめた回転
    private readonly float[] leanAngles = new float[4];
    private readonly Vector3[] leanPivots = new Vector3[4];
    private float leanBendScale = 1f;   // リーンの角度(currentLean)に掛ける倍率。頭を横へ出す量(Lean Head Offset)から決める
    private float leanFullShift = 0.2f; // リーンしきったときに、頭が横へ出る量(m)。壁の判定に使う
    private readonly RaycastHit[] leanHits = new RaycastHit[8];
    private Transform modelTransform;
    private Quaternion modelBaseRotation = Quaternion.identity;

    private Vector3 velocity;          // 重力・ジャンプ(Yのみ使用)
    private Vector3 moveVelocity;      // 水平の移動速度
    private Vector3 slideVelocity;     // 急斜面で滑る速度
    private Vector3 groundNormal = Vector3.up;
    private float lastJumpTime;

    private PlayerState stance = PlayerState.Stand;
    private bool isSprinting;
    private float stanceLockUntil;
    private float stanceSmoothTime;
    private float heightVel, radiusVel, camHeightVel;

    private float verticalRotation;
    private float pendingRecoilPitch;
    private float recoilYawOffset;
    private float currentLean;
    private float currentFOV;
    private float currentCameraHeight;
    private float currentCameraForward;   // 今のカメラの前後の位置(姿勢ごとの値へ、なめらかに近づく)
    private float camForwardVel;
    private float targetHeight;
    private float targetRadius;

    private float stamina;
    private float staminaRegenTimer;
    private bool staminaRegenDelayed;

    private float lastGroundedTime;
    private float airPeakY;                // 空中にいる間の、いちばん高い位置
    private float airStartTime = -10f;     // 地面を離れた時刻
    private float lastJumpPressTime = -10f;
    private bool controllerWasGrounded;
    /// <summary>移動(重力つき)の Move の結果の接地。振り向きの補正 Move には上書きされない</summary>
    private bool motionGrounded;
    private float lastLandTime = -10f;
    private float lastAimToggleTime = -10f;
    private float landSlowUntil;
    private float jumpLockedUntil;
    private MotionChannel head;        // 頭(カメラ)のバネ: pos.y = 沈み(m)、rot.x = うなずき(度。下がプラス)。踏み切り・着地の蹴りで動く

    private float stepPhase;               // 歩数(小数)。整数をまたぐたびに足音
    private float bobWeight;               // 0〜1。止まると揺れが滑らかに消える
    private Vector3 bobOffset;
    private float bobRoll;
    private float bobPitch;                // ダッシュ中の、視線の上下の揺れ(度)
    private float sprintBobWeight;         // 0〜1。ダッシュに入る・やめるとき、なめらかに変わる

    private float animSpeed;
    private float animHoldTimer, animHoldTarget;
    private Vector3 animHoldLocal;
    private float animDirection;           // アニメーター用の前進(+1)/後退(-1)。0 = 止まっている
    /// <summary>アニメーターへ渡している Speed(符号付き。デバッグ表示用)</summary>
    public float AnimSpeed => animSpeed;
    /// <summary>アニメーターへ渡している移動方向(MoveX = 右が+、MoveZ = 前が+。デバッグ表示用)</summary>
    public Vector2 AnimMove => new Vector2(animMoveX, animMoveZ);
    private readonly System.Collections.Generic.HashSet<string> animatorParams = new System.Collections.Generic.HashSet<string>();
    private float animMoveX, animMoveZ, animMoveXVel, animMoveZVel;

    /// <summary>
    /// 撃たれた/弾がかすめたときの、視点の弾かれ。pitchKick = 下へ弾かれる量(度)、yawKick = 左右(度)、rollImpulse = 傾く勢い(度/秒)。
    /// 傾きは、バネで揺れて、元に戻る。
    /// </summary>
    public void AddHitFlinch(float pitchKick, float yawKick, float rollImpulse)
    {
        pendingRecoilPitch = Mathf.Clamp(pendingRecoilPitch - pitchKick, -30f, 30f);   // 反動の逆(下向き)
        recoilYawOffset = Mathf.Clamp(recoilYawOffset + yawKick, -15f, 15f);
        hitRollVel += rollImpulse;
    }

    private float hitRoll, hitRollVel;

    private CombatCondition condition;
    private float staminaRegenBlockedUntil;

    /// <summary>スタミナを減らし、blockSeconds の間、回復を止める(胴体への被弾など)</summary>
    public void DrainStamina(float amount, float blockSeconds)
    {
        stamina = Mathf.Max(0f, stamina - Mathf.Max(0f, amount));
        staminaRegenBlockedUntil = Mathf.Max(staminaRegenBlockedUntil, Time.time + blockSeconds);
        ResetStaminaRegen();
    }

    [Header("=== アイテムの使用中 ===")]
    [Tooltip("包帯などのアイテムを使っている間の、移動の速さの倍率(その姿勢の速さに掛ける)。この間は、ダッシュと、伏せる・伏せから立つことができない")]
    [Range(0.1f, 1f)] public float itemUseSpeedMultiplier = 0.5f;
    /// <summary>アイテム(包帯など)を使っている間は true。BandageUser などが設定する</summary>
    public bool UsingItem { get; set; }

    // ============================================================
    // 初期化
    // ============================================================
    // ============================================================
    // 設定データ(PlayerDef)
    // ============================================================
    [Header("=== 設定データ ===")]
    [Tooltip("プレイヤーの設定をまとめたデータアセット。入れると、その値が、このコンポーネントの同名の項目に反映される(再生の開始時と、アセットを編集したとき)。空なら、このコンポーネントの値を、そのまま使う")]
    public PlayerDef def;

    private int appliedDefVersion = -1;

    void Awake()
    {
        ApplyDef();
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        appliedDefVersion = -1;   // インスペクターで変えたら、次の更新で、もう一度反映する
    }
#endif

    /// <summary>PlayerDef の値を、同じ名前・同じ型の項目へ、まとめてコピーする(名前で対応づける)</summary>
    private void ApplyDef()
    {
        if (def == null) return;
        foreach (var f in typeof(PlayerDef).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            var target = typeof(FpsPlayer).GetField(f.Name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (target != null && target.FieldType == f.FieldType) target.SetValue(this, f.GetValue(def));
        }
        appliedDefVersion = def.version;
    }

    void Start()
    {
        controller = GetComponent<CharacterController>();
        weapons = GetComponent<WeaponSystem>();
        condition = GetComponent<CombatCondition>();

        foreach (Camera cam in GetComponentsInChildren<Camera>(true))
        {
            if (cam.name == "ScopeCamera") continue;   // 武器内のスコープ用カメラは除外
            PlayerCamera = cam;
            break;
        }
        if (PlayerCamera != null)
        {
            PlayerCamera.transform.SetParent(transform);
            PlayerCamera.transform.localRotation = Quaternion.identity;
            PlayerCamera.targetTexture = null;
        }

        // アニメーターが未設定(体のモデルを入れ替えると参照が外れる)なら、体のモデルから探す
        if (targetAnimator == null)
        {
            targetAnimator = GetComponentInChildren<Animator>(true);
            if (targetAnimator != null)
                Debug.LogWarning($"FpsPlayer: targetAnimator が未設定だったので、'{targetAnimator.name}' の Animator を自動で使います。インスペクターで設定すると、この警告は消えます。");
            else
                Debug.LogWarning("FpsPlayer: Animator が見つかりません。体のアニメーションは動きません。");
        }

        // 体のモデルの根(プレイヤー直下の子)。スクリプトが毎フレーム、足が地面に付く高さへ動かす。
        // 名前が「Swat」ならそれ。違うモデルに替えたときは、アニメーターを持つモデルの根を使う。
        // (モデルの一部のメッシュを選んでしまうと、根が動かず、ルートを浮かせたときに、体だけが空中に残る)
        modelTransform = transform.Find("Swat");
        if (modelTransform == null && targetAnimator != null && targetAnimator.transform != transform)
        {
            Transform t = targetAnimator.transform;
            while (t.parent != null && t.parent != transform) t = t.parent;
            if (t.parent == transform) modelTransform = t;
        }
        if (modelTransform == null)
        {
            var skinned = GetComponentInChildren<SkinnedMeshRenderer>();
            if (skinned != null) modelTransform = skinned.transform;
        }
        if (modelTransform != null) modelBaseRotation = modelTransform.localRotation;

        // アニメーターは、見た目だけを担当する。位置はスクリプトが決める(ルートモーションがモデルを動かさないように)
        if (targetAnimator != null)
        {
            targetAnimator.applyRootMotion = false;
            foreach (AnimatorControllerParameter p in targetAnimator.parameters) animatorParams.Add(p.name);

            if (useFirstPersonBody)
            {
                var body = GetComponent<FirstPersonBody>();
                if (body == null) body = gameObject.AddComponent<FirstPersonBody>();
                body.Init(targetAnimator, this, weapons);
            }
        }

        // ルート = 足元(地面の高さ)。置いた位置が少し浮いていても、少し埋まっていても、始めに地面へのせる
        SnapToGround();
        stamina = maxStamina;
        lastJumpTime = -jumpCooldown;
        currentFOV = normalFOV;
        currentCameraHeight = standCameraHeight;
        currentCameraForward = cameraForwardOffset;
        targetHeight = standHeight;
        targetRadius = standRadius;
        stanceSmoothTime = crouchTransitionTime;
        controller.height = standHeight;
        controller.radius = standRadius;
        ApplyBodyShape();

        footstepAudioSource = SetupAudioSource(footstepAudioSource, "FootstepAudio", transform, Vector3.zero, 15f, SoundCategory.Footsteps);
        jumpAudioSource = SetupAudioSource(jumpAudioSource, "JumpAudio", transform, Vector3.zero, 10f, SoundCategory.Footsteps);
        landAudioSource = SetupAudioSource(landAudioSource, "LandAudio", transform, Vector3.zero, 15f, SoundCategory.Footsteps);
        gearAudioSource = SetupAudioSource(null, "GearAudio", transform, Vector3.up, 12f, SoundCategory.Foley);
        // 息は口から(自分の耳には、真ん中から聞こえる)
        breathAudioSource = SetupAudioSource(null, "BreathAudio", PlayerCamera != null ? PlayerCamera.transform : transform,
            PlayerCamera != null ? Vector3.zero : Vector3.up * 1.6f, 6f, SoundCategory.Player);

        Cursor.lockState = CursorLockMode.Locked;
    }

    // ============================================================
    // 毎フレーム
    // ============================================================
    void Update()
    {
#if UNITY_EDITOR
        if (def != null && def.version != appliedDefVersion) ApplyDef();   // 再生中に PlayerDef を編集したら、すぐ反映する
#endif
        UpdateGrounded();
        HandleStance();
        HandleMovement();
        HandleJump();
        HandleSlide();
        ApplyMotion();
        HandleLook();
        HandleLean();
        HandleAiming();
        HandleStamina();
        UpdateStepsAndBob();
        UpdateGearAndBreath();
        UpdateHead();
        UpdateBody();
        UpdateAnimator();
        LogDiagnostics();
    }

    [Header("=== 振り向き ===")]
    [Tooltip("ONなら、左右の振り向きの軸をプレイヤー(体の中心)にする。カメラは体の前方にあるので、振り向くとカメラが円を描いて動く(体を持った人の動き)。OFFなら、カメラの位置を軸にして、カメラはその場で回る")]
    public bool turnAroundBody = true;
    [Tooltip("伏せているときの、左右に振り向く速さの上限(度/秒)。伏せた体は、肘と腕で地面を押して向きを変えるので、速くは回れない。" +
             "マウスを速く動かしても、この速さまでしか回らない(はみ出した分は捨てる)。0 なら上限なし")]
    [Min(0f)] public float proneMaxTurnSpeed = 90f;

    // ---------------- アニメーションの調査用ログ ----------------
    [Header("=== 調査用 ===")]
    [Tooltip("ONなら、再生中のアニメーションが切り替わるたびに、そのときの値を Editor.log に出す(最大200行)。往復の原因調査用。不要になったらOFF")]
    public bool animTraceLog = true;

    // ---------------- 足の滑り止め ----------------
    [Header("=== 足の滑り止め ===")]
    [Tooltip("ONなら、アニメーションの再生速度を、実際の移動の速さに合わせる(加速中・減速中は、足の運びもゆっくりになる)。足が地面を滑って見えるのを防ぐ")]
    public bool footSync = true;
    [Tooltip("再生速度の下限(1 が通常)。小さすぎると、足がほぼ止まって見える")]
    [Range(0.2f, 1f)] public float footSyncMin = 0.45f;
    [Tooltip("再生速度の上限。坂の下りなどで、最高速を超えたとき")]
    [Range(1f, 2f)] public float footSyncMax = 1.3f;
    private float footSyncScale = 1f, footSyncVel;
}
