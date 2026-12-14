using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 銃声の係(シーンに一つ)。自分の銃も、ほかの人(ボット・マルチのプレイヤー)の銃も、ここで鳴らす。
/// 撃った位置と、聞く人(AudioListener)の位置から、次の音を決めて鳴らす。
///  1. 直接の音
///     ・自分の銃: 位置なし・遅れなし
///     ・ほかの人の銃: 撃った位置から 3D で鳴らし、距離 ÷ 音の速さ だけ遅らせる(300m なら約 0.9 秒)
///     ・距離で小さくなる(倍の距離で Rolloff Db Per Doubling だけ減る)
///     ・空気で、高い音ほど早く消える(本物の空気の吸収に合わせた計算。遠いほど低い「ドン」になる)
///     ・地面すれすれを遠くまで通る音は、地面に吸われて、さらに小さくなる
///     ・銃口の前は大きく明るく、後ろや横は小さくこもる(銃口の向きを渡したとき)
///     ・1発ごとに、高さと大きさを少しばらつかせる。武器データに銃声が何種類かあれば、毎回選ぶ
///     ・遠くでは、武器の「遠くの銃声」の音に、距離で切り替える(設定があれば)
///     ・間に丘や壁があると、小さく・こもる(こだまや残響のほうが目立つ)
///  2. こだま(反射): 撃った位置から周りへ見えない線を飛ばし、地形・建物・岩など(当たり判定のある物)に当たったら、
///     「撃った位置 → 反射する点 → 耳」の道のり ÷ 音の速さ だけ遅らせて、その方向から鳴らす。
///     遠いほど遅く・小さく・こもる。反射する点と耳の間が遮られていれば、さらに小さく・こもる。
///  3. スラップバック: 同じ線が、すぐ近くの壁や岩に当たったら、すぐ返る短く明るい「パシッ」を鳴らす。
///  4. 残響: 広い屋外に広がる長い尾。遠い銃声ほど、直接の音に比べて残響の割合が増える(遠くの銃声らしさ)。
///     残響は、銃声の音から一度だけ計算して1本の音にしておき、重ねて鳴らす。作り方はプロのリバーブと同じ「畳み込み」:
///     雑音から「響きの型」(インパルス応答)を作り、銃声の頭に畳み込む。重い計算なので、別のスレッドで作る
///     (武器を持ったときに作り始める。できあがるまでの一瞬は、残響なしで鳴る)。
///     銃声の音が短くても、残響の途中で切れない。連射しても、前の残響は切れずに重なる。
///     同じ線から「撃った場所が、どれくらい囲まれているか」を見積もり、開けた場所の長い残響と、
///     囲まれた場所(建物のそば・林の中・屋根の下)の短い残響を、混ぜる割合を変える。
///     囲まれた場所は、壁・天井までの平均の距離(部屋の広さ)も見積もり、狭い部屋ほど短く・密に・早く、
///     広い部屋(倉庫・地下)ほど長く・まばらに・遅く響かせる。
///     ほかの人の銃声の残響は、撃った方向から広がって聞こえる(遠いほど、撃った方向に寄る。響きは撃った方の地形で起きるため)。
///     間に丘や壁があると、残響は回り込んで届くが、高い音が減る。
///  5. 弾の衝撃波: 音より速い弾が、耳の近くを通ったら「パチッ」を鳴らす(Projectile から BulletPass を呼ぶ)。
///     遠くから撃たれると、衝撃波が先に聞こえ、あとから銃声が届く。
/// 軽くするための工夫:
///  ・連射では同じ場所から何度も撃つので、周りの線の結果を、短い間(Echo Cache Time)だけ使い回す
///  ・1フレームに飛ばす線の数に上限がある(超えたら、その銃声のこだまは省く)
///  ・遠い銃声ほど、こだまの数を減らす
///  ・音源が足りないときは、耳で聞いていちばん小さい音から止める。とても大きい音の直後は、聞こえないほど小さい音を鳴らさない
/// 使い方: GunshotAcoustics.Play(撃った位置, 銃口の向き, 武器データ, 自分の銃か)。
/// (音を直接渡すときは Play(撃った位置, 近くの音, 遠くの音(なければ null), 大きさ, 自分の銃か, 響きの強さ)。こちらは銃口の向きなし)
/// シーンに置いておけば、その設定を使う。置いていなければ、最初に呼んだときに既定の設定で自動で作る。
/// マルチプレイでは、各パソコンで、自分の耳の位置から計算する(ネットワークで送るのは「どこで・どの銃を撃ったか」だけでよい)。
/// </summary>
public partial class GunshotAcoustics : MonoBehaviour
{
    private static GunshotAcoustics instance;

    /// <summary>シーンの銃声の係。無ければ作る</summary>
    public static GunshotAcoustics Instance
    {
        get
        {
            if (instance != null) return instance;
            instance = FindAnyObjectByType<GunshotAcoustics>();
            if (instance == null) instance = new GameObject("GunshotAcoustics").AddComponent<GunshotAcoustics>();
            return instance;
        }
    }

    /// <summary>
    /// 銃声を鳴らす。nearClip = 近くで聞いた銃声、farClip = 遠くで聞いた銃声(null なら近くの音を使う)。
    /// isLocal = 聞いている本人の銃(位置なし・遅れなしで鳴らす)。
    /// reverb = 武器ごとの響きの強さ(こだま・スラップバック・残響の大きさに掛ける。1 = そのまま)
    /// </summary>
    /// loudness = 耳へのダメージを考えるときの、銃の音の強さ(ライフル 1。サプレッサー付きは小さく)
    public static void Play(Vector3 shotPosition, AudioClip nearClip, AudioClip farClip, float volume, bool isLocal, float reverb = 1f, float loudness = 1f)
    {
        if (nearClip == null && farClip == null) return;
        Instance.Emit(shotPosition, Vector3.zero, nearClip, farClip, nearClip, farClip, volume, isLocal, reverb, loudness);
    }

    /// <summary>
    /// 武器の銃声を鳴らす。muzzleDirection = 銃口の向き(銃口の前は大きく明るく、後ろは小さくこもる。zero なら向きなし)。
    /// 近くの音・遠くの音は、武器データの何種類かから、毎回ランダムに選ぶ(残響・こだまは、いつも基本の音から作る)
    /// </summary>
    public static void Play(Vector3 shotPosition, Vector3 muzzleDirection, WeaponDef weapon, bool isLocal)
    {
        if (weapon == null || (weapon.fireSound == null && weapon.fireSoundFar == null)) return;
        AudioClip near = PickVariation(weapon.fireSound, weapon.fireSoundVariations);
        AudioClip far = PickVariation(weapon.fireSoundFar, weapon.fireSoundFarVariations);
        Instance.Emit(shotPosition, muzzleDirection, near, far, weapon.fireSound, weapon.fireSoundFar,
            weapon.fireVolume, isLocal, weapon.reverbAmount, weapon.hearingLoudness);
    }

    /// <summary>基本の音と、ほかの何種類か(空の欄は除く)から、ランダムに1つ</summary>
    private static AudioClip PickVariation(AudioClip main, AudioClip[] others)
    {
        int count = main != null ? 1 : 0;
        if (others != null) foreach (AudioClip c in others) if (c != null) count++;
        if (count <= 1) return main != null ? main : FirstClip(others);
        int pick = Random.Range(0, count);
        if (main != null && pick-- == 0) return main;
        foreach (AudioClip c in others)
        {
            if (c == null) continue;
            if (pick-- == 0) return c;
        }
        return main;
    }

    private static AudioClip FirstClip(AudioClip[] list)
    {
        if (list != null) foreach (AudioClip c in list) if (c != null) return c;
        return null;
    }

    /// <summary>
    /// 銃声以外の短い音(着弾音・弾が風を切る音・環境音など)を、銃声と同じ仕組みで、position から鳴らす:
    /// 距離で小さくなり(referenceDistance までは小さくならない)、空気でこもり、delay なら音の速さで遅れ、
    /// occlusion なら間に丘や壁があると小さく・こもる。maxDistance より遠ければ鳴らさない
    /// </summary>
    public static void PlayAt(Vector3 position, AudioClip clip, float volume, float referenceDistance, float maxDistance,
        bool delay = true, bool occlusion = true, float spread = 30f)
    {
        if (clip == null || volume <= 0f) return;
        GunshotAcoustics a = Instance;
        if (a.enabled) a.EmitPoint(position, clip, volume, referenceDistance, maxDistance, delay, occlusion, spread);
    }

    /// <summary>from と to の間に、丘や壁があるか(足音や AI の耳に使う。銃声と同じ調べ方)</summary>
    public static bool Occluded(Vector3 from, Vector3 to)
    {
        GunshotAcoustics a = Instance;
        return a.IsBlocked(from, to, Vector3.Distance(from, to), 0.5f, 0.5f);
    }

    /// <summary>残響・こだま・弾の衝撃波の音を、先に作っておく(最初に撃ったときに、一瞬止まらないように)。武器を持ったときに呼ぶ</summary>
    public static void Prewarm(AudioClip nearClip, AudioClip farClip)
    {
        GunshotAcoustics a = Instance;
        if (!a.enabled) return;
        if (a.tail)
        {
            if (a.openTailVolume > 0f) { a.GetTailClip(nearClip, false, 1); a.GetTailClip(farClip, false, 1); }
            if (a.spaceEstimate)
                for (int size = 0; size < RoomSizeScale.Length; size++) { a.GetTailClip(nearClip, true, size); a.GetTailClip(farClip, true, size); }
        }
        if (a.echoes) { a.GetEchoClip(nearClip); a.GetEchoClip(farClip); }
        if (a.bulletCrack) a.GetCrackClip();
        a.GetDryClip(nearClip);
        a.GetDryClip(farClip);
    }

    /// <summary>
    /// 弾が 1 ステップ(from → to)飛んだ。音より速い弾が耳の近くを通ったら、衝撃波の「パチッ」を鳴らす。
    /// owner = 撃った人(自分の弾は鳴らさない)、crackSound = 武器の衝撃波の音(null なら、作った音)。
    /// 戻り値が true なら、この弾はもう調べなくてよい(鳴らした・通り過ぎた・遠すぎた)
    /// </summary>
    public static bool BulletPass(Vector3 from, Vector3 to, Vector3 velocity, GameObject owner, AudioClip crackSound)
    {
        GunshotAcoustics a = instance;
        if (a == null || !a.enabled || !a.bulletCrack) return false;
        return a.CheckCrack(from, to, velocity, owner, crackSound);
    }

    [Header("=== 遠くからの聞こえ方(ほかの人の銃声)===")]
    [Tooltip("この距離(m)までは、小さくならない")]
    [Min(1f)] public float referenceDistance = 15f;
    [Tooltip("距離が倍になるごとに、何 dB 小さくなるか。本当の空気中は 6。ゲームでは少し緩めると、遠くの銃声が聞き取りやすい")]
    [Range(1f, 9f)] public float rolloffDbPerDoubling = 4.5f;
    [Tooltip("空気の吸収の強さ: 4000Hz の音が、100m で何 dB 小さくなるか。高い音ほど強く吸われる(周波数の 2 乗にほぼ比例)。" +
             "気温 20℃・湿度 50〜70% で約 2.8。乾いた空気・暑い日は大きく、湿った空気は小さい。大きいほど、遠くの銃声がこもる")]
    [Range(0.5f, 10f)] public float airAbsorption4kHz = 2.8f;
    [Tooltip("地面の効果: 地面すれすれを遠くまで通る音が、草地や土に吸われて小さくなる量(dB。いちばん強いとき)。" +
             "撃った人も聞く人も地面に近く、遠いほど強い。高い所から撃った・高い所で聞いた音は、ほとんど小さくならない")]
    [Range(0f, 12f)] public float groundEffectDb = 5f;
    [Tooltip("これより遠い銃声は、鳴らさない(m)")]
    [Min(10f)] public float maxAudibleDistance = 1500f;
    [Tooltip("近くの銃声の音と、遠くの銃声の音を切り替える距離(m)。この間で混ぜる(遠くの音が設定されているときだけ)")]
    public Vector2 nearFarCrossfade = new Vector2(60f, 250f);
    [Tooltip("間に丘や壁があるときの、直接の音の大きさの倍率")]
    [Range(0f, 1f)] public float occludedVolume = 0.35f;
    [Tooltip("間に丘や壁があるときの、こもり具合の倍率(高い音を削る境目の周波数に掛ける)")]
    [Range(0.05f, 1f)] public float occludedLowPass = 0.3f;

    [Header("=== こだま(反射)===")]
    public bool echoes = true;
    [Tooltip("周りへ飛ばす線の数(水平方向に等間隔。2 段なので、実際はこの 2 倍)。スラップバックと、場所の広さの見積もりにも使う")]
    [Range(4, 32)] public int rayCount = 16;
    [Tooltip("線を上へ向ける角度(度)。2 つの高さで飛ばす。平らな地面に当たらないよう、少し上向きにする")]
    public Vector2 rayElevations = new Vector2(2f, 8f);
    [Tooltip("反射を探す距離(m)")]
    [Min(10f)] public float maxDistance = 400f;
    [Tooltip("撃った位置から、これより近い壁は、こだまではなく、スラップバックとして鳴らす(m)。近すぎると、銃声そのものと重なって、こだまとしては聞き分けられない")]
    [Min(0f)] public float minDistance = 12f;
    [Tooltip("こだまの大きさ(同じ道のりの直接の音に対する倍率。反射で失われる分)")]
    [Range(0f, 1f)] public float reflectivity = 0.5f;
    [Tooltip("近くの銃声で鳴らす、こだまの最大の数(大きいものから選ぶ)")]
    [Range(1, 12)] public int maxEchoes = 5;
    [Tooltip("遠くの銃声で鳴らす、こだまの最大の数")]
    [Range(0, 12)] public int maxEchoesFar = 2;
    [Tooltip("こだまを減らし始める、銃声までの距離(m)")]
    [Min(0f)] public float echoReduceDistance = 100f;
    [Tooltip("遅れの差がこれより小さいこだまは、一つにまとめる(秒)")]
    [Range(0f, 0.2f)] public float mergeWindow = 0.04f;
    [Tooltip("反射する点と耳の間が遮られているときの、こだまの大きさの倍率")]
    [Range(0f, 1f)] public float occludedEchoVolume = 0.5f;
    [Tooltip("こだまのこもり具合(Hz)。地面・草木・山ではね返り、遠くから戻る間に、高い音が大きく失われ、低い「ドォン…」になる。" +
             "こだまの音を作るときに、この周波数より上をしっかり削っておく(さらに、遠いこだまほど空気でこもる)。下げるほどこもる")]
    [Min(50f)] public float echoLowPass = 800f;
    [Tooltip("こだまの広がり(秒)。丘や林のでこぼこで、少しずつずれた反射が重なり、ぼやけた「ドォン…」になる。0 に近いほど、銃声をそのまま返したような、はっきりした音")]
    [Range(0f, 0.4f)] public float echoSmear = 0.12f;
    [Tooltip("こだまの広がりの中に重ねる、反射の数。多いほど、なめらか")]
    [Range(1, 32)] public int echoSmearCount = 12;
    [Tooltip("撃った人・聞く人の体として、線の当たりを無視する距離(m)。後ろ向きの線が自分の体に当たって、後ろのこだまが消えるのを防ぐ")]
    [Min(0f)] public float selfIgnoreRadius = 1.5f;
    [Tooltip("こだまの音の広がり(度)。山のこだまは、斜面の広い範囲から返るので、方向はぼんやりとしかわからない。" +
             "0 だと、横からのこだまが片耳だけで鳴り、左右に跳ねて不自然。大きいほど両耳で聞こえる(180 で、ほぼ向きがわからない)")]
    [Range(0f, 180f)] public float echoSpread = 120f;
    [Tooltip("ほかの人の銃声(直接の音)の広がり(度)。小さいほど、撃った方向がはっきりわかる")]
    [Range(0f, 180f)] public float directSpread = 30f;

    [Header("=== 1発ごとのばらつき ===")]
    [Tooltip("銃声の高さを、毎回この割合だけばらつかせる(0.02 = ±2%)。本物の銃声も、1発ごとに少しずつ違う。同じ音の繰り返し(機械的な連射)に聞こえないように")]
    [Range(0f, 0.1f)] public float pitchVariation = 0.02f;
    [Tooltip("銃声の大きさを、毎回この量(dB)だけばらつかせる")]
    [Range(0f, 6f)] public float volumeVariationDb = 1f;

    [Header("=== 銃口の向き(ほかの人の銃声・こだま・スラップバック)===")]
    [Tooltip("銃口の真後ろで、真正面より小さくなる量(dB)。銃声は銃口の前へ強く出る。真横はこの半分。0 で向きに関係なし")]
    [Range(0f, 20f)] public float directivityDb = 10f;
    [Tooltip("銃口の真後ろの明るさ(高い音を削る境目の倍率)。銃口の前は高い音まで鋭く、後ろはこもる")]
    [Range(0.1f, 1f)] public float directivityRearBrightness = 0.4f;
    [Tooltip("こだまとして数える面の、上向きの度合いの上限(法線の Y)。これより上を向いた面(平らな地面)は数えない")]
    [Range(0f, 1f)] public float maxSurfaceUp = 0.9f;
    [Tooltip("線が当たる物(反射・遮る物)のレイヤー")]
    public LayerMask reflectorMask = ~0;

    [Header("=== スラップバック(すぐ近くの壁・岩)===")]
    [Tooltip("撃った位置のすぐ近く(Min Distance より近い)の壁や岩から、すぐ返る短い「パシッ」。建物のそばで撃つと、はっきり聞こえる")]
    public bool slapback = true;
    [Tooltip("スラップバックの大きさ(同じ道のりの直接の音に対する倍率)")]
    [Range(0f, 1f)] public float slapReflectivity = 0.35f;
    [Tooltip("鳴らすスラップバックの最大の数(大きいものから選ぶ)")]
    [Range(0, 6)] public int maxSlapbacks = 2;
    [Tooltip("スラップバックのこもり具合(Hz)。近くの硬い壁は、高い音もよく返すので、こだまより明るい")]
    [Min(100f)] public float slapLowPass = 5000f;
    [Tooltip("スラップバックの音の広がり(度)。壁は近いので、方向は、こだまよりはっきりわかる")]
    [Range(0f, 180f)] public float slapSpread = 60f;

    [Header("=== 銃声の音に、もともと入っている響きを消す ===")]
    [Tooltip("銃声の音のファイルには、録音した場所の響きが入っていることが多い(GunShot2.wav は、約 1 秒の響きが入っている)。" +
             "そのまま鳴らすと、どこで撃っても録音した場所(射撃場の建物など)の響きが聞こえる。" +
             "響きはここで場所に合わせて作るので、銃声の音からは、頭の「バン」だけを残して、後ろの響きを消す")]
    public bool dryDirectSound = false;
    [Tooltip("いちばん大きいところから、そのまま残す時間(秒)。銃声そのもの(爆発と、銃の機械の音)の長さ。0.25 秒より短いと、銃声が軽すぎる")]
    [Range(0.01f, 0.5f)] public float dryHoldTime = 0.25f;
    [Tooltip("そのあと、60dB 小さくなるまでの時間(秒)。短いほど、もともとの響きが残らない")]
    [Range(0.02f, 0.5f)] public float dryFadeTime = 0.12f;

    [Header("=== 残響 ===")]
    public bool tail = true;
    [Tooltip("残響の大きさ(すぐ近くの銃声のとき、銃声に対する倍率)")]
    [Range(0f, 1f)] public float tailVolume = 0.4f;
    [Tooltip("開けた場所(屋外)で、作った残響を足す量(Tail Volume への倍率)。銃声の音に、屋外で録音した自然な響きが入っているなら 0 にする" +
             "(作った残響を足すと、大きな建物の中のように聞こえる)。囲まれた場所(建物の中など)の残響には関係しない")]
    [Range(0f, 1f)] public float openTailVolume = 0f;
    [Tooltip("屋外の残響に使う、本物の響きの型(インパルス応答)の音。屋外で測った響きの録音(風船の破裂やスターターピストルの音を、林・野原で録ったもの。.wav)を入れると、" +
             "作った響きの型の代わりに、これを銃声に畳み込む。空なら、作った響きの型を使う。音の Load Type は Decompress On Load にする。" +
             "鳴らすには、Open Tail Volume を 0 より大きくする")]
    public AudioClip openTailImpulseResponse;
    [Tooltip("響きの型の音の頭にある、直接の音(破裂そのもの)を飛ばす時間(秒)。直接の音は、銃声の音が受け持つ")]
    [Range(0f, 0.05f)] public float impulseSkipDirect = 0.005f;
    [Tooltip("遠い銃声ほど、直接の音に比べて残響を強くする度合い(0 = 直接の音と同じ割合で小さくなる、1 = 距離で小さくならない)")]
    [Range(0f, 1f)] public float tailDistanceHold = 0.4f;
    [Tooltip("残響の長さ(秒)")]
    [Range(0.5f, 10f)] public float tailDecayTime = 3f;
    [Tooltip("残響が始まるまでの間(秒)。屋外は近くに壁がないので、少し間があいてから、遠くの響きが返ってくる")]
    [Range(0f, 0.5f)] public float tailDelay = 0.1f;
    [Tooltip("屋外の残響が、すき間なく重なるまでの時間(秒)。屋外では、反射してくる木や地形は遠いほど数が多いので、" +
             "響き始めは、ぽつぽつとまばらな反射で、だんだん増えて「ザァー…」とつながる。部屋のように、すぐ密に響かない。0 なら、すぐ密に響く")]
    [Range(0f, 1.5f)] public float tailBuildUpTime = 0.35f;
    [Tooltip("残響を作るのに使う、銃声の頭の長さ(秒)。長いと、銃声の音にもともと入っている響き(録音した場所の響き)まで響かせてしまい、部屋のような響きになる")]
    [Range(0.01f, 0.3f)] public float tailExciteLength = 0.06f;
    [Tooltip("はっきり聞こえる、遠くからの反射の数(1秒あたり。Tail Repeat Amount の層)。少ないほど、まばらで屋外らしい")]
    [Range(2f, 60f)] public float tailDensity = 12f;
    [Tooltip("残響の始めの明るさ(Hz)。響き始めは、近くの地面や草木からの反射で、高い音まで響く。この周波数より上を削る。" +
             "そこから Tail Darken Time の間に、なめらかに Tail Low Pass までこもっていく")]
    [Min(100f)] public float tailEarlyBrightness = 6000f;
    [Tooltip("残響の終わりのこもり具合(Hz)。囲まれた場所の残響と、Tail Physical Darkening がオフのときの屋外の残響で使う")]
    [Min(50f)] public float tailLowPass = 300f;
    [Tooltip("始めの明るさから、終わりのこもり具合まで、暗くなっていく時間(秒)。囲まれた場所の残響と、Tail Physical Darkening がオフのときの屋外の残響で使う")]
    [Range(0.05f, 3f)] public float tailDarkenTime = 0.6f;
    [Tooltip("屋外の残響のこもり方を、本物の空気に合わせる。遅く返る響きほど、長い道のり(音の速さ × 時間)を通ってくるので、" +
             "その分だけ空気に高い音を吸われる(Air Absorption 4kHz を使う)。だんだんこもるが、こもり方は後になるほどゆるやか: " +
             "0.3 秒で約 3300Hz、1 秒で約 1800Hz、3 秒で約 1000Hz(Tail Absorption Scale が 1.5 のとき)。" +
             "高い音の「シャー」が長く残り、低い音だけの「ボワーン」(部屋や工場のような響き)にならない")]
    public bool tailPhysicalDarkening = false;
    [Tooltip("屋外の残響が、空気だけのときの何倍、高い音を吸われるか。響きは、地面・草・葉に何度か当たって返るので、そのたびに高い音を少し失う(1 = 空気だけ)")]
    [Range(1f, 4f)] public float tailAbsorptionScale = 1.5f;
    [Tooltip("屋外の残響の下地の、低い音を削る境目(Hz)。木の幹や枝は、波の長い低い音(100Hz で 3.4m)をほとんど跳ね返さないので、" +
             "屋外のなめらかな響きは、低い音が少ない(低い音は、遠くの丘や建物からの、まばらな反射で返る)。" +
             "部屋は壁が低い音も跳ね返すので、低い音が溜まって「ボワーン」となる。0 なら削らない")]
    [Range(0f, 500f)] public float tailLowCut = 0f;
    [Tooltip("残響の中の繰り返し(ディレイ)の強さ(0〜1)。残響は、細かい反射がすき間なく重なった、なめらかな「下地」と、" +
             "その上に乗る、まばらな反射でできている。0 = 下地だけ(なめらかな「ゴォー…」)、1 = まばらな反射だけ(「パン…パン…」と聞き分けられる)")]
    [Range(0f, 1f)] public float tailRepeatAmount = 0.3f;
    [Tooltip("まばらな反射の明るさ(Hz)。高い音の響きは下地に任せ、まばらな反射は、これより上を削って暗くし、目立たないようにする")]
    [Min(100f)] public float tailRepeatBrightness = 1500f;
    [Tooltip("まばらな反射のぼかし具合(0〜1)。後になるほど、反射を細かく分けて重ね、「パン…パン…」という繰り返しに聞こえないようにする。0 だと、銃声のコピーがはっきり並ぶ")]
    [Range(0f, 1f)] public float tailDiffusion = 0.8f;
    [Tooltip("残響の種類の数。毎回ランダムに選ぶので、連射で重なっても、同じ音が規則正しく重なって「うなる」ことがない")]
    [Range(1, 8)] public int tailVariants = 4;
    [Tooltip("連射で残響とこだまが重なったとき、1発あたりを小さくする度合い(0 = しない、1 = 何発重なっても響きの量がほぼ一定)")]
    [Range(0f, 1f)] public float rapidFireCompensation = 1f;
    [Tooltip("ほかの人の銃声の残響が、撃った方向から聞こえる度合い。x = 近くの銃声、y = 遠くの銃声(0 = 周り全体から、1 = 撃った方向から広がって)。" +
             "遠くの銃声の響きは、撃った方の地形で起きるので、撃った方向に寄って聞こえる。自分の銃は、いつも周り全体から")]
    public Vector2 tailDirectionality = new Vector2(0.3f, 0.7f);
    [Tooltip("残響が、撃った方向に寄りきる距離(m)")]
    [Min(10f)] public float tailDirectionalDistance = 400f;
    [Tooltip("撃った方向から聞こえる残響の広がり(度)。大きいほど、方向はぼんやり")]
    [Range(0f, 180f)] public float tailDirectionSpread = 120f;
    [Tooltip("間に丘や壁があるときの、残響の大きさの倍率。響きは回り込んで届くので、直接の音(Occluded Volume)ほどは小さくならない。高い音は減る")]
    [Range(0f, 1f)] public float tailOccludedVolume = 0.7f;

    [Header("=== 場所に合わせた残響(開けた場所 ⇔ 囲まれた場所)===")]
    [Tooltip("こだまの線で、撃った場所がどれくらい囲まれているかを見積もり、残響を変える。" +
             "開けた野原は長い残響、建物のそば・林の中・屋根の下は、短く密な残響")]
    public bool spaceEstimate = true;
    [Tooltip("この距離(m)より近くに壁・木・斜面があると、「囲まれている」と数える。近いほど強く数える")]
    [Min(1f)] public float spaceRadius = 40f;
    [Tooltip("真上のこの高さ(m)までに屋根・天井があると、「屋根の下」とする")]
    [Min(1f)] public float roofHeight = 25f;
    [Tooltip("地形(テレイン)の斜面と、テレインの木は、囲まれ具合に数えない。林や谷は、反射は多いが、天井が無いので、部屋のような短い響きにはならない(屋外の残響のまま)")]
    public bool spaceIgnoresTerrain = true;
    [Tooltip("囲まれた場所の残響の長さ(秒)。部屋の広さが Room Reference Size のとき")]
    [Range(0.2f, 5f)] public float enclosedTailDecayTime = 1.2f;
    [Tooltip("囲まれた場所の、残響が始まるまでの間(秒)。近くに壁があるので、すぐ響く。部屋の広さが Room Reference Size のとき")]
    [Range(0f, 0.5f)] public float enclosedTailDelay = 0.02f;
    [Tooltip("囲まれた場所の、反射の数(1秒あたり)。近くの壁で何度もはね返るので、開けた場所より密。部屋の広さが Room Reference Size のとき")]
    [Range(2f, 60f)] public float enclosedTailDensity = 25f;
    [Tooltip("囲まれた場所の残響の大きさ(開けた場所の残響に対する倍率)")]
    [Range(0f, 2f)] public float enclosedTailVolume = 0.8f;
    [Tooltip("部屋の広さの目安(m)。撃った場所から、周りの壁・天井までの平均の距離がこの長さのとき、上の囲まれた場所の値をそのまま使う。" +
             "狭いほど、残響は短く・密に・早く始まり、広いほど(倉庫・地下駐車場)、長く・まばらに・遅く始まる(この半分〜倍の広さまで)")]
    [Min(1f)] public float roomReferenceSize = 8f;
    [Tooltip("狭い部屋ほど、残響を大きくする(壁が近いほど、響きが逃げにくい)")]
    public bool roomSizeAffectsLevel = true;

    [Header("=== 弾の衝撃波(音より速い弾が、近くを通ったとき)===")]
    public bool bulletCrack = true;
    [Tooltip("耳からこの距離(m)以内を通った弾で、「パチッ」を鳴らす")]
    [Min(0.5f)] public float crackRadius = 20f;
    [Tooltip("衝撃波の大きさ(1m 横を通ったとき)。離れるほど小さくなる")]
    [Range(0f, 1f)] public float crackVolume = 0.6f;
    [Tooltip("衝撃波の音(任意)。空なら、作った音を使う。武器の Crack Sound が設定されていれば、そちらを使う")]
    public AudioClip crackClip;
    [Tooltip("衝撃波の音の広がり(度)")]
    [Range(0f, 180f)] public float crackSpread = 60f;

    [Header("=== 音の優先度(たくさん鳴るとき)===")]
    [Tooltip("いま鳴っている一番大きい音より、これ(dB)以上小さい音は鳴らさない(大きい銃声の直後は、小さい音は聞こえないため)。大きいほど、小さい音も鳴らす")]
    [Range(20f, 80f)] public float loudnessWindowDb = 40f;
    [Tooltip("大きい音のあと、小さい音がまた聞こえるようになるまでの時間(秒)")]
    [Range(0.05f, 3f)] public float loudnessRelease = 0.5f;

    [Header("=== 軽くするための設定 ===")]
    [Tooltip("同じ場所(2m の升目)から同じ耳へのこだまの計算を、この時間(秒)だけ使い回す。連射で効く")]
    [Range(0f, 2f)] public float echoCacheTime = 0.5f;
    [Tooltip("1フレームに飛ばしてよい線の数。超えたら、その銃声のこだまは省く")]
    [Range(16, 2048)] public int rayBudgetPerFrame = 256;
    [Tooltip("ほかの人の銃声・こだま・衝撃波に使う音源の数。足りないときは、耳で聞いていちばん小さい音を止めて使い回す")]
    [Range(8, 128)] public int poolSize = 48;
    [Tooltip("音の速さ(m/秒)")]
    public float speedOfSound = 343f;

    [Header("=== 状態(確認用)===")]
    [Tooltip("前の銃声までの距離(m)")] public float dbgDistance;
    [Tooltip("前の銃声が、丘や壁で遮られていたか")] public bool dbgOccluded;
    [Tooltip("前の銃声の場所の、囲まれ具合(0 = 開けた場所、1 = 囲まれた場所)")] public float dbgEnclosure;
    [Tooltip("前の銃声の場所の、周りの壁・天井までの平均の距離(m)")] public float dbgRoomSize;
    [Tooltip("前の銃声で鳴らした、こだまの数")] public int dbgEchoCount;
    [Tooltip("前の銃声で鳴らした、スラップバックの数")] public int dbgSlapCount;
    [Tooltip("前の銃声の、いちばん早いこだまの遅れ(秒)")] public float dbgFirstEchoDelay;
    [Tooltip("前の銃声のこだまが、使い回しだったか")] public bool dbgEchoFromCache;
    [Tooltip("このフレームに飛ばした線の数")] public int dbgRaysThisFrame;
    [Tooltip("前の衝撃波の、弾が耳の横を通った距離(m)")] public float dbgLastCrackMiss;
    [Tooltip("小さすぎる・音源が足りないので、鳴らさなかった音の数(合計)")] public int dbgCulled;

    private struct Echo
    {
        public Vector3 point;
        public float delay;
        public float volume;
        public float pathLength;
        public bool occluded;
    }

    private sealed class Voice
    {
        public AudioSource source;
        public AudioLowPassFilter lowPass;
        public double end;     // 鳴り終わる時刻(dspTime)
        public double length;  // 音の長さ(秒)
        public float level;    // 鳴らした大きさ(耳で聞いた大きさ)
    }

    /// <summary>撃った位置の周りの様子(周りへ飛ばした線の結果)。同じ場所からの連射では使い回す</summary>
    private sealed class Surroundings
    {
        public float time;
        public float enclosure;   // 囲まれ具合(0 = 開けた場所、1 = 囲まれた場所)
        public float roomSize;    // 周りの壁・天井までの平均の距離(m)
        public readonly List<Echo> echoes = new List<Echo>();
        public readonly List<Echo> slaps = new List<Echo>();
    }

    private readonly List<Voice> voices = new List<Voice>();
    // 残響: こもり具合の違う 3 つの音源(近く・中くらい・遠く)。止めずに PlayOneShot で重ねて鳴らすので、途中で切れない
    private readonly AudioSource[] tailBands = new AudioSource[3];
    private readonly AudioLowPassFilter[] tailBandFilters = new AudioLowPassFilter[3];
    // 残響を鳴らす音源の、こもり具合(Hz): 近く(削らない)・中くらい・遠くの銃声。残響そのもののこもり方は、残響の音に焼き込んである
    private static readonly float[] TailBandCutoff = { 22000f, 4000f, 1500f };
    // 残響の音: 銃声の音 × 種類(0 = 開けた場所、1〜3 = 囲まれた場所の 狭い・目安・広い)ごとに、何種類か。別のスレッドで作る
    private static readonly float[] RoomSizeScale = { 0.5f, 1f, 2f };
    private sealed class TailJob
    {
        public float[] left, right;
        public int fs;
        public volatile bool done;
        public bool failed;
    }
    private sealed class TailSet
    {
        public AudioClip[] clips;
        public TailJob[] jobs;
        public string name;
        public float targetPeak;
    }
    private readonly Dictionary<(AudioClip, int), TailSet> tailSets = new Dictionary<(AudioClip, int), TailSet>();
    private readonly string[] tailSettings = new string[4];   // 残響の音を作ったときの設定(変わったら作り直す)
    private readonly List<TailSet> buildingTails = new List<TailSet>();
    // 撃った方向から聞こえる残響の音源: 聞く人の周り 8 方向 × こもり具合 3 段階。聞く人の位置についていく(向きは世界に固定)
    private const int TailDirections = 8;
    private const float TailDirectionDistance = 10f;
    private readonly AudioSource[] tailDirSources = new AudioSource[TailDirections * 3];
    private readonly AudioLowPassFilter[] tailDirFilters = new AudioLowPassFilter[TailDirections * 3];
    private GameObject tailDirRoot;
    private readonly Dictionary<AudioClip, AudioClip[]> echoClips = new Dictionary<AudioClip, AudioClip[]>();   // 銃声の音ごとの、こだまの音(何種類か)
    private string echoClipsSettings;
    private System.Func<AudioClip, int, AudioClip> buildEcho;
    private AudioClip[] crackClips;   // 作った衝撃波の音(何種類か)
    private struct PendingTail
    {
        public double start;
        public AudioClip clip;
        public float volume;
        public AudioSource source;
    }
    private readonly List<PendingTail> pendingTails = new List<PendingTail>();   // 遠くの銃声の残響は、音が届くまで待ってから鳴らす
    private readonly AudioSource[] localSources = new AudioSource[6];   // 自分の銃の、直接の音(位置なし)。1発ごとに高さを変えるので、順番に使う
    private int nextLocalSource;
    private readonly List<Echo> candidates = new List<Echo>();
    private readonly List<Echo> slapCandidates = new List<Echo>();
    private readonly Dictionary<long, Surroundings> echoCache = new Dictionary<long, Surroundings>();
    private readonly List<long> expiredKeys = new List<long>();
    private readonly RaycastHit[] occlusionHits = new RaycastHit[8];
    private GameObject poolRoot;   // 3D の音源の置き場(シーンの直下。誰かの子にすると、その人と一緒に動いてしまう)
    private AudioListener cachedListener;
    private int rayFrame = -1;
    private int raysThisFrame;
    private float lastEnclosure;   // 線を飛ばせなかったときに使う、前の囲まれ具合
    private float lastRoomSize = 8f;

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Debug.LogWarning("[GunshotAcoustics] シーンに 2 つある。こちらは使わない", this);
            enabled = false;
            return;
        }
        instance = this;

        // 同時に鳴らせる音の数は、SoundData(SoundDef)で決める
        SoundDef soundDef = SoundSystem.Settings;
        int realVoices = soundDef != null ? soundDef.realVoices : 0;
        if (realVoices > 0)
        {
            AudioConfiguration config = AudioSettings.GetConfiguration();
            if (config.numRealVoices < realVoices)
            {
                config.numRealVoices = realVoices;
                if (config.numVirtualVoices < realVoices * 4) config.numVirtualVoices = realVoices * 4;
                AudioSettings.Reset(config);   // 音源を作る前(起動直後)に呼ぶ。鳴っている音は止まる
            }
        }

        poolRoot = new GameObject("GunshotAcoustics Voices");
        for (int i = 0; i < poolSize; i++)
        {
            var go = new GameObject("GunshotVoice" + i);
            go.transform.SetParent(poolRoot.transform, false);
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Custom;
            src.SetCustomCurve(AudioSourceCurveType.CustomRolloff, AnimationCurve.Constant(0f, 1f, 1f));   // 距離での減り方は、こちらで計算する
            src.maxDistance = 100000f;
            src.dopplerLevel = 0f;
            var lowPass = go.AddComponent<AudioLowPassFilter>();
            lowPass.lowpassResonanceQ = 0.707f;   // 境目の手前が持ち上がらない、平らな削り方
            voices.Add(new Voice { source = src, lowPass = lowPass });
        }

        for (int i = 0; i < tailBands.Length; i++)
        {
            var go = new GameObject("GunshotTail" + i);
            go.transform.SetParent(transform, false);
            tailBands[i] = go.AddComponent<AudioSource>();
            tailBands[i].playOnAwake = false;
            tailBands[i].spatialBlend = 0f;
            tailBandFilters[i] = go.AddComponent<AudioLowPassFilter>();
        }

        // 撃った方向から聞こえる残響の音源(聞く人の周り 8 方向。シーンの直下に置き、聞く人の位置についていく)
        tailDirRoot = new GameObject("GunshotAcoustics TailDirections");
        for (int d = 0; d < TailDirections; d++)
        {
            for (int b = 0; b < 3; b++)
            {
                var go = new GameObject($"GunshotTailDir{d}_{b}");
                go.transform.SetParent(tailDirRoot.transform, false);
                var src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.spatialBlend = 1f;
                src.rolloffMode = AudioRolloffMode.Custom;
                src.SetCustomCurve(AudioSourceCurveType.CustomRolloff, AnimationCurve.Constant(0f, 1f, 1f));
                src.maxDistance = 100000f;
                src.dopplerLevel = 0f;
                tailDirSources[d * 3 + b] = src;
                tailDirFilters[d * 3 + b] = go.AddComponent<AudioLowPassFilter>();
            }
        }

        for (int i = 0; i < localSources.Length; i++)
        {
            localSources[i] = gameObject.AddComponent<AudioSource>();
            localSources[i].playOnAwake = false;
            localSources[i].spatialBlend = 0f;
        }
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        if (poolRoot != null) Destroy(poolRoot);
        if (tailDirRoot != null) Destroy(tailDirRoot);
        foreach (TailSet set in tailSets.Values) foreach (AudioClip c in set.clips) if (c != null) Destroy(c);
        foreach (AudioClip[] arr in echoClips.Values) foreach (AudioClip c in arr) if (c != null) Destroy(c);
        if (crackClips != null) foreach (AudioClip c in crackClips) if (c != null) Destroy(c);
        foreach (KeyValuePair<AudioClip, AudioClip> kv in dryClips) if (kv.Value != null && kv.Value != kv.Key) Destroy(kv.Value);   // 元の音(読めなかったとき)は消さない
    }

    void Update()
    {
        // 別のスレッドで作り終わった残響を、音にする
        for (int i = buildingTails.Count - 1; i >= 0; i--)
            if (FinishTails(buildingTails[i])) buildingTails.RemoveAt(i);

        // 残響の音源のこもり具合(遠い銃声用)
        for (int i = 0; i < tailBands.Length; i++)
            if (tailBandFilters[i] != null) tailBandFilters[i].cutoffFrequency = TailBandCutoff[i];
        for (int i = 0; i < tailDirSources.Length; i++)
        {
            if (tailDirFilters[i] != null) tailDirFilters[i].cutoffFrequency = TailBandCutoff[i % 3];
            if (tailDirSources[i] != null) tailDirSources[i].spread = tailDirectionSpread;
        }

        // 音が届く時刻になった残響を鳴らす(残響はぼやけた音なので、フレームの単位の遅れで十分)
        double now = AudioSettings.dspTime;
        for (int i = pendingTails.Count - 1; i >= 0; i--)
        {
            PendingTail t = pendingTails[i];
            if (t.start > now) continue;
            if (t.source != null) t.source.PlayOneShot(t.clip, t.volume);
            pendingTails.RemoveAt(i);
        }
    }

    void LateUpdate()
    {
        // 方向のある残響の音源を、聞く人の周りに置く(向きは世界に固定。振り向けば、聞こえる向きも変わる)
        AudioListener listener = FindListener();
        if (tailDirRoot == null || listener == null) return;
        tailDirRoot.transform.SetPositionAndRotation(listener.transform.position, Quaternion.identity);
        for (int d = 0; d < TailDirections; d++)
        {
            Vector3 offset = Quaternion.Euler(0f, d * 360f / TailDirections, 0f) * Vector3.forward * TailDirectionDistance;
            for (int b = 0; b < 3; b++)
                if (tailDirSources[d * 3 + b] != null) tailDirSources[d * 3 + b].transform.localPosition = offset;
        }
    }

    // ================================================================
    // 鳴らす
    // ================================================================

    /// <summary>銃声を鳴らす(Play から呼ぶ)</summary>
    /// muzzleDirection = 銃口の向き(zero なら向きなし)。nearClip / farClip = 直接の音(1発ごとに選んだもの)、
    /// reflectNear / reflectFar = 残響・こだまを作る基本の音(何種類もの残響を作らないよう、いつも同じ音)
    public void Emit(Vector3 shotPosition, Vector3 muzzleDirection, AudioClip nearClip, AudioClip farClip, AudioClip reflectNear, AudioClip reflectFar,
        float volume, bool isLocal, float reverb = 1f, float loudness = 1f)
    {
        if (!enabled) return;
        volume *= SoundSystem.CategoryVolume(SoundCategory.Guns);   // 音の種類ごとの音量(SoundData)
        if (nearClip == null) nearClip = farClip;
        if (farClip == null) farClip = nearClip;
        if (reflectNear == null) reflectNear = reflectFar != null ? reflectFar : nearClip;
        if (reflectFar == null) reflectFar = reflectNear;
        nearClip = GetDryClip(nearClip);   // 銃声の音に入っている、録音した場所の響きを消す
        farClip = GetDryClip(farClip);
        AudioListener listener = FindListener();
        Vector3 ear = listener != null ? listener.transform.position : shotPosition;
        float distance = isLocal ? 0f : Vector3.Distance(shotPosition, ear);
        if (distance > maxAudibleDistance) return;
        double now = AudioSettings.dspTime;
        float travel = distance / Mathf.Max(speedOfSound, 1f);   // 直接の音が届くまでの時間

        float gain = DistanceGain(distance);
        float cutoff = AirCutoff(distance);
        bool occluded = !isLocal && IsBlocked(ear, shotPosition, distance, 1f, 1.5f);
        dbgDistance = distance;
        dbgOccluded = occluded;

        // ---- 周りの様子(こだま・スラップバック・囲まれ具合)。同じ場所からの連射では使い回す ----
        Surroundings around = echoes || slapback || spaceEstimate ? GetSurroundings(shotPosition, ear) : null;
        if (around != null) { lastEnclosure = around.enclosure; lastRoomSize = around.roomSize; }
        float enclosure = spaceEstimate ? lastEnclosure : 0f;   // 線を飛ばせなかったときは、前の値
        float roomSize = lastRoomSize;
        dbgEnclosure = enclosure;
        dbgRoomSize = roomSize;
        SoundSystem.NoteGunshot(distance, occluded, enclosure, isLocal, loudness, travel);   // すぐ近くの大きな銃声で、耳が傷む

        // ---- 1. 直接の音(近くの音と遠くの音を、距離で混ぜる)。1発ごとに、高さと大きさを少しばらつかせる ----
        float farMix = farClip != nearClip ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(nearFarCrossfade.x, nearFarCrossfade.y, distance)) : 0f;
        float pitch = 1f + Random.Range(-pitchVariation, pitchVariation);
        float shotVolume = volume * Mathf.Pow(10f, Random.Range(-volumeVariationDb, volumeVariationDb) / 20f);
        if (isLocal)
        {
            // 自分の銃: 音は撃つ人の耳で聞いた音なので、銃口の向きは使わない
            AudioSource src = localSources[nextLocalSource];
            nextLocalSource = (nextLocalSource + 1) % localSources.Length;
            src.pitch = pitch;
            src.PlayOneShot(nearClip, shotVolume);
            NoteLoudness(shotVolume, now);
        }
        else
        {
            float facing = Directivity(muzzleDirection, ear - shotPosition, out float bright);   // 銃口の前は大きく明るい
            float ground = GroundEffect(shotPosition, ear, distance);   // 地面すれすれを遠くまで通ると、地面に吸われる
            float vol = shotVolume * gain * facing * ground * (occluded ? occludedVolume : 1f);
            float lp = cutoff * bright * (occluded ? occludedLowPass : 1f);
            if (farMix < 0.999f) PlayVoice(shotPosition, nearClip, vol * (1f - farMix), lp, now + travel, distance, 0, directSpread, pitch);
            if (farMix > 0.001f) PlayVoice(shotPosition, farClip, vol * farMix, lp, now + travel, distance, 0, directSpread, pitch);
        }

        // 響き(残響・こだま・スラップバック)の倍率: 連射で重なる分を小さくし、武器ごとの響きの強さを掛ける
        float wet = RapidFireScale(now) * Mathf.Max(reverb, 0f);
        AudioClip reflectSource = farMix > 0.5f ? reflectFar : reflectNear;

        // ---- 2. 残響(遠いほど、直接の音に比べて残響の割合が増える。囲まれ具合で、開けた場所と囲まれた場所の残響を混ぜる)----
        if (tail && tailVolume > 0f && wet > 0f)
        {
            float tailGain = isLocal ? 1f : Mathf.Pow(gain, 1f - tailDistanceHold);
            float tailVol = volume * tailVolume * tailGain * wet;
            int band = cutoff > 6000f ? 0 : cutoff > 2000f ? 1 : 2;   // 遠い銃声ほど、空気でこもった残響
            if (occluded)
            {
                // 間に丘や壁がある: 響きは回り込んで届くが、高い音は減る
                tailVol *= tailOccludedVolume;
                band = Mathf.Min(band + 1, 2);
            }
            double start = isLocal ? 0.0 : now + travel;
            // ほかの人の銃声は、遠いほど、撃った方向から広がって聞こえる
            float directional = isLocal ? 0f
                : Mathf.Lerp(tailDirectionality.x, tailDirectionality.y, Mathf.InverseLerp(referenceDistance, tailDirectionalDistance, distance));
            Vector3 toShot = shotPosition - ear;
            if (enclosure < 0.99f && openTailVolume > 0f)
                PlayTail(GetTailClip(reflectSource, false, 1), tailVol * openTailVolume * Mathf.Sqrt(1f - enclosure), band, start, toShot, directional);
            if (enclosure > 0.01f)
            {
                // 部屋の広さに近い 2 段階の残響を、混ぜて鳴らす
                RoomSizeBlend(roomSize, out int small, out int large, out float w);
                float roomVol = tailVol * enclosedTailVolume * Mathf.Sqrt(enclosure) * RoomLevel(roomSize);
                PlayTail(GetTailClip(reflectSource, true, small), roomVol * Mathf.Sqrt(1f - w), band, start, toShot, directional);
                if (w > 0.01f) PlayTail(GetTailClip(reflectSource, true, large), roomVol * Mathf.Sqrt(w), band, start, toShot, directional);
            }
        }

        dbgEchoCount = 0;
        dbgSlapCount = 0;
        if (around == null || wet <= 0f) return;

        // ---- 3. スラップバック(すぐ近くの壁・岩から、すぐ返る「パシッ」)----
        if (slapback && slapReflectivity > 0f)
        {
            int n = Mathf.Min(maxSlapbacks, around.slaps.Count);
            for (int i = 0; i < n; i++)
            {
                Echo s = around.slaps[i];
                float facing = Directivity(muzzleDirection, s.point - shotPosition, out float bright);   // 銃口の前の壁ほど、強く返る
                float vol = volume * s.volume * wet * facing * (s.occluded ? occludedEchoVolume : 1f);
                float lp = Mathf.Min(AirCutoff(s.pathLength), slapLowPass) * bright * (s.occluded ? occludedLowPass : 1f);
                PlayVoice(s.point, reflectSource, vol, lp, now + s.delay, s.pathLength, 16, slapSpread);
            }
            dbgSlapCount = n;
        }

        // ---- 4. こだま(遠い銃声ほど、数を減らす)----
        if (!echoes || reflectivity <= 0f) return;
        int limit = distance <= echoReduceDistance ? maxEchoes
            : Mathf.RoundToInt(Mathf.Lerp(maxEchoes, maxEchoesFar, Mathf.InverseLerp(echoReduceDistance, maxAudibleDistance * 0.5f, distance)));
        int count = Mathf.Min(limit, around.echoes.Count);
        dbgEchoCount = count;
        dbgFirstEchoDelay = count > 0 ? around.echoes[0].delay : 0f;
        for (int i = 0; i < count; i++)
        {
            Echo e = around.echoes[i];
            float facing = Directivity(muzzleDirection, e.point - shotPosition, out float bright);   // 銃口の前の斜面ほど、強く返る
            float vol = volume * e.volume * wet * facing * (e.occluded ? occludedEchoVolume : 1f);
            // 反射でこもる分は、こだまの音に焼き込んである。鳴らすときは、さらに空気・遮るものの分だけこもらせる
            float lp = Mathf.Min(AirCutoff(e.pathLength), echoLowPass * 2f) * bright * (e.occluded ? occludedLowPass : 1f);
            AudioClip echoClip = echoSmear > 0.005f ? GetEchoClip(reflectSource) : reflectSource;   // 反射ごとに、ぼやけ方の違う音を選ぶ
            PlayVoice(e.point, echoClip != null ? echoClip : reflectSource, vol, lp, now + e.delay, e.pathLength, 32, echoSpread);
        }
    }
}
