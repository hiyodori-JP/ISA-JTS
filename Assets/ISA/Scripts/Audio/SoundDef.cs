using UnityEngine;

/// <summary>音の種類(種類ごとに音量を決める)</summary>
public enum SoundCategory { Guns, Impacts, Footsteps, Foley, Player, Ambient }

/// <summary>
/// 音全体の設定をまとめたデータアセット(音のまとめ役 SoundSystem が読む)。
/// エディタでは、ISA/Data の「SoundData」が自動で使われる(書き出すときは、SoundSystem の Def 欄に入れる)。
/// 別の設定を使いたいときは、Project ビューで 右クリック → Create → Sound → Sound Data で作り、
/// シーンに置いた SoundSystem の Def 欄に入れる。再生中に編集しても、すぐに反映される。
/// </summary>
[CreateAssetMenu(fileName = "SoundData", menuName = "Sound/Sound Data")]
public class SoundDef : ScriptableObject
{
    /// <summary>面の材質ごとの音(ランダムに選ぶ)。その材質の欄が空なら、Fallback を使う</summary>
    [System.Serializable]
    public class SurfaceClips
    {
        [Tooltip("コンクリート・石・岩・レンガ")] public AudioClip[] concrete;
        [Tooltip("草")] public AudioClip[] grass;
        [Tooltip("土・砂・泥・砂利")] public AudioClip[] dirt;
        [Tooltip("木")] public AudioClip[] wood;
        [Tooltip("金属")] public AudioClip[] metal;
        [Tooltip("人の体")] public AudioClip[] flesh;
        [Tooltip("どれにも当てはまらないとき・その材質の欄が空のとき")] public AudioClip[] fallback;

        public AudioClip Pick(SurfaceKind kind)
        {
            AudioClip[] list = kind switch
            {
                SurfaceKind.Concrete => concrete,
                SurfaceKind.Grass => grass,
                SurfaceKind.Dirt => dirt,
                SurfaceKind.Wood => wood,
                SurfaceKind.Metal => metal,
                SurfaceKind.Flesh => flesh,
                _ => fallback,
            };
            AudioClip clip = PickFrom(list);
            return clip != null ? clip : PickFrom(fallback);
        }

        private static AudioClip PickFrom(AudioClip[] list)
        {
            return list != null && list.Length > 0 ? list[Random.Range(0, list.Length)] : null;
        }
    }

    /// <summary>ずっと鳴らす環境音(風・川・虫など)</summary>
    [System.Serializable]
    public class AmbientLoop
    {
        public AudioClip clip;
        [Range(0f, 1f)] public float volume = 0.5f;
    }

    [Header("=== 音量(種類ごと)===")]
    [Range(0f, 1f)] public float masterVolume = 1f;
    [Tooltip("銃声・残響・こだま・弾の衝撃波・弾が風を切る音")]
    [Range(0f, 2f)] public float gunsVolume = 1f;
    [Tooltip("着弾音")]
    [Range(0f, 2f)] public float impactsVolume = 1f;
    [Tooltip("足音・ジャンプ・着地")]
    [Range(0f, 2f)] public float footstepsVolume = 1f;
    [Tooltip("銃の操作・機関部・装備のカチャカチャ・ADS の出入り")]
    [Range(0f, 2f)] public float foleyVolume = 1f;
    [Tooltip("息")]
    [Range(0f, 2f)] public float playerVolume = 1f;
    [Tooltip("環境音")]
    [Range(0f, 2f)] public float ambientVolume = 1f;

    [Header("=== 音割れ防止(リミッター)===")]
    [Tooltip("全体の音が大きすぎるときだけ、全体を少し下げて、音割れを防ぐ(たくさんの銃声が重なったとき)。普段は何もしない")]
    public bool limiter = true;
    [Tooltip("これより大きくしない(dB。0 が最大)")]
    [Range(-12f, 0f)] public float limiterCeilingDb = -1f;
    [Tooltip("下げたあと、元に戻るまでの時間(秒)")]
    [Range(0.02f, 1f)] public float limiterRelease = 0.2f;

    [Header("=== 同時に鳴らせる音の数 ===")]
    [Tooltip("同時に実際に鳴らせる音の数(Unity の Real Voices)。Unity の初期値は 32 で、連射すると、直接の音・残響・こだま・スラップバックが重なって超え、Unity が音を間引く(銃声が欠ける)。" +
             "起動時に、プロジェクトの設定がこれより少なければ、この値に上げる(音が一度止まる)。0 なら、プロジェクトの設定のまま")]
    [Range(0, 256)] public int realVoices = 128;

    [Header("=== 耳へのダメージ(すぐ近くの大きな銃声で、耳が遠くなり、耳鳴りがする)===")]
    [Tooltip("耳を守っていない人が、すぐ近くで銃声を浴びると、しばらく音がこもって小さく聞こえ、耳鳴りがする。" +
             "屋内や、撃ち合いの中で連射すると、強くかかる。時間で治る")]
    public bool hearingDamage = true;
    [Tooltip("これより小さい銃声では、耳は傷まない。1 = 自分の銃を屋外で撃ったときの強さ。ほかの人の銃声は、1m で 1、2m で 0.5(距離に反比例)")]
    [Range(0f, 1f)] public float hearingThreshold = 0.3f;
    [Tooltip("強さ 1 の銃声 1 発で、耳のダメージが増える量(1 でいちばん遠い)")]
    [Range(0f, 0.5f)] public float hearingDamagePerShot = 0.03f;
    [Tooltip("囲まれた場所(屋内・屋根の下)の銃声は、壁で反射して、何倍も耳に響く")]
    [Range(1f, 6f)] public float hearingEnclosedMultiplier = 3f;
    [Tooltip("耳のダメージが治る速さ(1 秒あたり)")]
    [Range(0.01f, 1f)] public float hearingRecoveryPerSecond = 0.1f;
    [Tooltip("いちばん遠いときの、こもり具合(Hz)。これより高い音が聞こえにくくなる")]
    [Min(200f)] public float muffleCutoff = 900f;
    [Tooltip("いちばん遠いときに、全体の音が小さくなる量(dB)")]
    [Range(0f, 30f)] public float muffleDb = 12f;
    [Tooltip("耳のダメージがこれより大きいと、耳鳴りがする")]
    [Range(0f, 1f)] public float tinnitusStart = 0.35f;
    [Tooltip("耳鳴りの大きさ(いちばん遠いとき)")]
    [Range(0f, 0.3f)] public float tinnitusVolume = 0.04f;
    [Tooltip("耳鳴りの高さ(Hz)")]
    [Min(500f)] public float tinnitusFrequency = 4800f;

    [Header("=== 着弾音(弾が当たった所で鳴る。銃声と同じく、距離で小さく・遅れて・こもり、壁の向こうは小さくなる)===")]
    public SurfaceClips impactClips = new SurfaceClips();
    [Range(0f, 1f)] public float impactVolume = 0.7f;
    [Tooltip("この距離(m)までは、小さくならない")]
    [Min(0.5f)] public float impactReferenceDistance = 3f;
    [Tooltip("これより遠い着弾音は、鳴らさない(m)")]
    [Min(5f)] public float impactMaxDistance = 150f;
    [Tooltip("AI が着弾音に気づく距離(m)")]
    [Min(0f)] public float impactHearingRadius = 20f;
    [Tooltip("すぐ近くの着弾を強調する距離(m)。この距離より近い着弾は、大きく鳴らし、下の「近くの着弾の音」を重ねる(撃たれている感じを強く出す)")]
    [Min(0f)] public float nearImpactRadius = 4f;
    [Tooltip("すぐ近く(距離 0)の着弾音の大きさの倍率。離れるほど 1 に近づく")]
    [Range(1f, 4f)] public float nearImpactBoost = 1.8f;
    [Tooltip("近くの着弾に重ねる、鋭い音(ランダムに選ぶ。任意)。土や破片がはじける「バシッ」など")]
    public AudioClip[] nearImpactClips;
    [Range(0f, 1f)] public float nearImpactVolume = 0.6f;
    [Tooltip("跳弾の音(ランダムに選ぶ。任意)。弾が跳ねて、空気を切って飛んでいく「ピュン」。着弾音に重ねて鳴らす")]
    public AudioClip[] ricochetClips;
    [Range(0f, 1f)] public float ricochetVolume = 0.6f;
    [Tooltip("跳弾の音が、小さくならない距離(m)")]
    [Min(0.5f)] public float ricochetReferenceDistance = 5f;
    [Tooltip("これより遠い跳弾の音は、鳴らさない(m)")]
    [Min(5f)] public float ricochetMaxDistance = 200f;

    [Header("=== 壁の向こうの音(ほかの人の足音など)===")]
    [Tooltip("聞く人との間に壁や丘があるときの、大きさの倍率")]
    [Range(0f, 1f)] public float occludedVolume = 0.45f;
    [Tooltip("聞く人との間に壁や丘があるときの、こもり具合(Hz)")]
    [Min(100f)] public float occludedCutoff = 1200f;
    [Tooltip("壁があるかを調べる間隔(秒)")]
    [Range(0.02f, 1f)] public float occlusionCheckInterval = 0.1f;
    [Tooltip("壁の陰に入った・出たときに、音が変わるまでの時間(秒)")]
    [Range(0.01f, 1f)] public float occlusionFadeTime = 0.15f;

    [Header("=== 環境音 ===")]
    [Tooltip("ずっと鳴らす環境音(風・川・虫など)。位置なし")]
    public AmbientLoop[] ambientLoops;
    [Tooltip("ときどき、周りのどこかで鳴る音(鳥の声・枝の音など)。聞く人の周りのランダムな位置から鳴る")]
    public AudioClip[] ambientOneShots;
    [Range(0f, 1f)] public float ambientOneShotVolume = 0.5f;
    [Tooltip("鳴る間隔(秒。最小・最大)")]
    public Vector2 ambientOneShotInterval = new Vector2(4f, 12f);
    [Tooltip("聞く人からの距離(m。最小・最大)")]
    public Vector2 ambientOneShotDistance = new Vector2(15f, 60f);
}
