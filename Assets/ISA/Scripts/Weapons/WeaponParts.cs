using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// 銃の部品(トリガー・ボルト・ボルトストップ)の動き。武器を持ったときに、WeaponSystem が武器モデルに付ける。
/// 部品ごとに、今どうなっているか(トリガーを引いている量、ボルトの動き、ボルトストップが掛かっているか)をコードが決め、
/// 部品ごとの動きを組み合わせる。例えば連射の間は、トリガーは引いたまま、ボルトだけが 1 発ごとに前後する。
///
/// 動かし方は 3 通り(上にあるものほど優先):
///  1. Animator: 武器モデルに Animator(コントローラー付き)があれば、次のパラメータを送るだけ(部品はアニメが動かす)。
///     Fire(Trigger)/ BoltLocked(Bool)/ BoltRelease(Trigger)/ Trigger(Float 0〜1)。コントローラーに無いパラメータは送らない
///  2. 部品ごとのアニメ: 武器データの Trigger Clip / Bolt Clip / Bolt Stop Clip と、ほかの部品(チャージングハンドル・セレクター・
///     マガジンリリース・マガジン・フォロワー)のアニメ。それぞれのアニメには、その部品の動きだけを入れる
///     (ほかの部品の動きが入っていると、組み合わせたときに上書きし合う)。動作ごとのコマの範囲を、状況に合わせて再生する。
///     銃の一番上(ルート)は動かさない(入っていても元に戻す)
///  3. 自動: どれも無く、武器データの Parts Auto Motion がオンなら、軸と距離の設定で動かす(アニメを作るまでの仮の動き)
/// </summary>
public class WeaponParts : MonoBehaviour
{
    [Header("=== 確認用 ===")]
    [Tooltip("部品ごとの動かし方")]
    public string dbgTrigger, dbgBolt, dbgBoltStop;
    [Tooltip("ほかの部品(チャージングハンドル・セレクター・マガジンリリース・マガジン・フォロワー)で、使っているアニメ")]
    public string dbgOtherParts;
    [Tooltip("武器モデルの中のオブジェクトの名前の一覧(部品の名前を決めるとき・アニメの対象を確かめるときに見る)")]
    [TextArea(3, 10)] public string dbgPartNames;

    private WeaponDef data;
    private Animator animator;
    private bool useAnimator;
    private readonly HashSet<string> animParams = new HashSet<string>();

    // 部品と、休んでいるときの位置・向き(自動の動きに使う)
    private Transform trigger, bolt, boltStop;
    private Transform chargingHandle, selector, magRelease, magazine, followerPart;

    // アニメから、その部品(と子)の動きだけを使うための、モデルの中の全部のオブジェクトと、その姿勢の控え
    private Transform[] all;
    private Vector3[] savedPos, savedScale;
    private Quaternion[] savedRot;
    private readonly Dictionary<Transform, bool[]> ownMasks = new Dictionary<Transform, bool[]>();
    private Quaternion triggerRest, stopRest;
    private Vector3 boltRest;

    // 部品ごとの、今の状態
    private float triggerPull, triggerTarget;   // トリガー: 0 = 離している、1 = 引ききった

    private enum BoltAction { None, Cycle, Lock, Release }
    private BoltAction boltAction;
    private float boltActionStart, boltActionDuration;
    private bool locked;     // ボルトが後ろで止まる(止まっている)
    private float boltBack;  // 自動の動き: 0 = 前、1 = 後ろ

    private float stopEngage;   // ボルトストップ: 0 = 外れている、1 = 掛かっている

    // ほかの部品の、今の状態
    private float chargeStart = -1f;        // チャージングハンドルを引き始めた時刻(-1 = 動いていない)
    private float magReleaseStart = -1f;    // マガジンリリースを押し始めた時刻(-1 = 動いていない)
    private float selectorFrame = -1f;      // セレクターの今のコマ(-1 = まだ決まっていない)
    private int selectorTarget;             // セレクターの目標のコマ(今の射撃モードの位置)
    private bool magOut;                    // マガジンが抜けている
    private float magActionStart = -1f;     // マガジンを抜く・差す動作を始めた時刻(-1 = 動いていない)
    private float follower;                 // フォロワー: 0 = 弾がいっぱい、1 = 空

    /// <summary>武器を持ったときに呼ぶ。boltLocked = 持ったときに弾切れ(ボルトが後ろで止まっている)、magazineOut = マガジンが抜けている</summary>
    public void Bind(WeaponDef d, bool boltLocked, bool magazineOut = false)
    {
        data = d;
        trigger = Find(d.triggerPartName);
        bolt = Find(d.boltPartName);
        boltStop = Find(d.boltStopPartName);
        chargingHandle = Find(d.chargingHandlePartName);
        selector = Find(d.selectorPartName);
        magRelease = Find(d.magReleasePartName);
        magazine = Find(d.magazinePartName);
        followerPart = Find(d.followerPartName);
        all = GetComponentsInChildren<Transform>(true);
        savedPos = new Vector3[all.Length];
        savedScale = new Vector3[all.Length];
        savedRot = new Quaternion[all.Length];
        ownMasks.Clear();
        if (trigger != null) triggerRest = trigger.localRotation;
        if (bolt != null) boltRest = bolt.localPosition;
        if (boltStop != null) stopRest = boltStop.localRotation;

        animator = GetComponentInChildren<Animator>();
        useAnimator = animator != null && animator.runtimeAnimatorController != null;
        animParams.Clear();
        if (useAnimator) foreach (AnimatorControllerParameter p in animator.parameters) animParams.Add(p.name);

        triggerPull = triggerTarget = 0f;
        boltAction = BoltAction.None;
        chargeStart = magReleaseStart = magActionStart = -1f;
        selectorFrame = -1f;
        magOut = magazineOut;
        SetBoltLocked(boltLocked);
        boltBack = stopEngage = locked ? 1f : 0f;
        if (magazine != null && d.magazineClip == null) magazine.gameObject.SetActive(!magOut);   // アニメが無ければ、抜けている間はマガジンを隠す
        Pose();

        dbgTrigger = Describe(d.triggerClip, d.triggerPullFrames, trigger);
        dbgBolt = Describe(d.boltClip, d.boltCycleFrames, bolt);
        dbgBoltStop = Describe(d.boltStopClip, d.boltStopFrames, boltStop);
        var other = new StringBuilder();
        void Add(string label, AnimationClip clip) { if (clip != null) other.Append(label).Append("(").Append(clip.name).Append(") "); }
        Add("チャージングハンドル", d.chargingHandleClip);
        Add("セレクター", d.selectorClip);
        Add("マガジンリリース", d.magReleaseClip);
        Add("マガジン", d.magazineClip);
        Add("フォロワー", d.followerClip);
        dbgOtherParts = useAnimator ? "Animator を使う" : other.Length > 0 ? other.ToString() : "なし";
        var sb = new StringBuilder();
        foreach (Transform t in GetComponentsInChildren<Transform>(true)) if (t != transform) sb.Append(t.name).Append(", ");
        dbgPartNames = sb.ToString();
    }

    private string Describe(AnimationClip clip, Vector2Int frames, Transform part)
    {
        if (useAnimator) return "Animator(" + animator.runtimeAnimatorController.name + ")";
        if (clip != null && frames.y > frames.x) return "アニメ(" + clip.name + ")";
        if (data.partsAutoMotion) return part != null ? "自動(" + part.name + ")" : "自動(部品が見つからない)";
        return "動かさない";
    }

    // ================================================================
    // WeaponSystem から呼ぶ
    // ================================================================

    /// <summary>トリガーを引いているか(毎フレーム)。連射の間は、引いたまま</summary>
    public void SetTrigger(bool pulled) => triggerTarget = pulled ? 1f : 0f;

    /// <summary>1 発撃った。interval = 1 発の時間(ボルトが前後する時間)、lastRound = 最後の 1 発(ボルトが後ろで止まる)</summary>
    public void OnFire(float interval, bool lastRound)
    {
        locked = lastRound;
        if (lastRound) StartBolt(BoltAction.Lock, -1f, interval);
        else StartBolt(BoltAction.Cycle, interval, interval);
        SetAnimTrigger("Fire");
        SetAnimBool("BoltLocked", locked);
    }

    /// <summary>ボルトストップを外して、ボルトを前へ戻す(空のマガジンからのリロード)</summary>
    public void OnBoltRelease()
    {
        if (!locked) return;
        locked = false;
        StartBolt(BoltAction.Release, -1f, 0.06f);
        SetAnimBool("BoltLocked", false);
        SetAnimTrigger("BoltRelease");
    }

    /// <summary>チャージングハンドルを引いて戻す。引いている間、ボルトも 1 往復する(後ろで止まっていたボルトは、前へ戻る)</summary>
    public void OnChargingHandle()
    {
        if (data == null) return;
        chargeStart = Time.time;
        float duration = ClipDuration(data.chargingHandleClip, data.chargingHandleFrames, 0.5f);
        locked = false;
        StartBolt(BoltAction.Cycle, duration, duration);
        SetAnimBool("BoltLocked", false);
        SetAnimTrigger("ChargingHandle");
    }

    /// <summary>射撃モードが変わった。instant = すぐその位置にする(持ったとき)。それ以外は、アニメの速さでレバーを回す</summary>
    public void SetFireMode(FireMode mode, bool instant)
    {
        if (data == null) return;
        selectorTarget = mode switch
        {
            FireMode.SemiAuto => data.selectorSemiFrame,
            FireMode.Burst => data.selectorBurstFrame,
            _ => data.selectorAutoFrame,
        };
        if (instant || selectorFrame < 0f) selectorFrame = selectorTarget;
        SetAnimFloat("FireMode", (int)mode);
    }

    /// <summary>
    /// マガジンを抜く(マガジンリリースを押して、マガジンが抜ける)。
    /// drop = 抜いたマガジンを、下へ落とす(空のマガジンを捨てる)。マガジンのアニメが無いときだけ、落ちるマガジンを出す
    /// (アニメがあれば、アニメが抜く動きを作る)
    /// </summary>
    public void OnMagOut(bool drop = false)
    {
        if (data == null || magOut) return;
        magOut = true;
        magActionStart = Time.time;
        magReleaseStart = Time.time;
        SetAnimTrigger("MagOut");
        if (data.magazineClip == null && magazine != null)
        {
            if (drop) DropMagazine();
            magazine.gameObject.SetActive(false);
        }
    }

    /// <summary>マガジンを差す</summary>
    public void OnMagIn()
    {
        if (data == null || !magOut) return;
        magOut = false;
        magActionStart = Time.time;
        SetAnimTrigger("MagIn");
        if (data.magazineClip == null && magazine != null) magazine.gameObject.SetActive(true);
    }

    /// <summary>抜いたマガジンの複製を、今の位置から、物として落とす(数秒で消える)</summary>
    private void DropMagazine()
    {
        GameObject copy = Instantiate(magazine.gameObject, magazine.position, magazine.rotation);
        copy.name = "DroppedMagazine";
        copy.transform.localScale = magazine.lossyScale;
        copy.SetActive(true);
        foreach (Collider c in copy.GetComponentsInChildren<Collider>(true)) Destroy(c);

        Renderer[] renderers = copy.GetComponentsInChildren<Renderer>();
        if (renderers.Length > 0)
        {
            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            var box = copy.AddComponent<BoxCollider>();
            Vector3 s = copy.transform.lossyScale;
            box.center = copy.transform.InverseTransformPoint(b.center);
            box.size = new Vector3(b.size.x / Mathf.Max(Mathf.Abs(s.x), 1e-6f), b.size.y / Mathf.Max(Mathf.Abs(s.y), 1e-6f), b.size.z / Mathf.Max(Mathf.Abs(s.z), 1e-6f));
            var rb = copy.AddComponent<Rigidbody>();
            rb.mass = 0.12f;
            rb.linearVelocity = Vector3.down * 0.5f;
            CharacterController body = GetComponentInParent<CharacterController>();
            if (body != null)
            {
                Physics.IgnoreCollision(box, body);
                rb.linearVelocity += body.velocity;
            }
        }
        Destroy(copy, 8f);
    }

    /// <summary>マガジンの中の弾の数(毎フレーム)。フォロワーの高さを決める</summary>
    public void SetAmmo(int ammo, int capacity)
    {
        follower = capacity > 0 ? 1f - Mathf.Clamp01(ammo / (float)capacity) : 0f;
    }

    /// <summary>ボルトが後ろで止まっているかを、そのまま決める(持ち替えのとき)</summary>
    public void SetBoltLocked(bool value)
    {
        locked = value;
        SetAnimBool("BoltLocked", value);
    }

    // ================================================================
    // 毎フレーム
    // ================================================================

    void LateUpdate()
    {
        if (data == null) return;
        float dt = Time.deltaTime;
        triggerPull = Mathf.MoveTowards(triggerPull, triggerTarget, dt / Mathf.Max(data.triggerPullTime, 0.005f));
        if (useAnimator)
        {
            SetAnimFloat("Trigger", triggerPull);
            return;
        }

        // ボルト: 動作の進み具合(0〜1)。動作が終わったら止まる(Lock なら後ろで止まったまま、ほかは前で)
        float boltT = 1f;
        if (boltAction != BoltAction.None)
        {
            boltT = Mathf.Clamp01((Time.time - boltActionStart) / Mathf.Max(boltActionDuration, 0.001f));
            if (boltT >= 1f && boltAction != BoltAction.Lock) boltAction = BoltAction.None;
        }
        // 自動の動き用: ボルトの位置(0 = 前、1 = 後ろ)
        float f = Mathf.Clamp(data.boltBackFraction, 0.05f, 0.95f);
        boltBack = boltAction switch
        {
            BoltAction.Cycle => boltT < f ? Mathf.SmoothStep(0f, 1f, boltT / f) : Mathf.SmoothStep(1f, 0f, (boltT - f) / (1f - f)),
            BoltAction.Lock => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(boltT / f)),
            BoltAction.Release => 1f - Mathf.SmoothStep(0f, 1f, boltT),
            _ => locked ? 1f : 0f,
        };

        // ボルトストップ: ボルトが後ろで止まりきったら掛かり、リロードでボルトを戻すと外れる
        bool boltHeldBack = locked && (boltAction != BoltAction.Lock || boltT >= 1f);
        stopEngage = Mathf.MoveTowards(stopEngage, boltHeldBack ? 1f : 0f, dt / Mathf.Max(StopTime(), 0.005f));

        Pose(boltT);
    }

    /// <summary>部品を、今の状態の姿勢にする(部品ごとのアニメ、または自動の動き)</summary>
    private void Pose(float boltT = 1f)
    {
        if (useAnimator || data == null) return;
        Transform root = transform;
        Vector3 pos = root.localPosition, scale = root.localScale;
        Quaternion rot = root.localRotation;

        // トリガー: 引いている量で、離している → 引ききった のコマを選ぶ
        if (!Sample(data.triggerClip, data.triggerPullFrames, triggerPull, trigger) && data.partsAutoMotion && trigger != null && data.triggerAxis.sqrMagnitude > 1e-6f)
            trigger.localRotation = triggerRest * Quaternion.AngleAxis(data.triggerPullAngle * triggerPull, data.triggerAxis.normalized);

        // ボルト: 今の動作のコマ。動作が無いときは、止まっている姿勢(後ろで止まっていれば Lock の終わり、それ以外は Cycle の始め)
        bool sampled;
        if (boltAction != BoltAction.None) sampled = Sample(data.boltClip, BoltFrames(boltAction), boltT, bolt);
        else if (locked) sampled = Sample(data.boltClip, data.boltLockFrames, 1f, bolt);
        else sampled = Sample(data.boltClip, data.boltCycleFrames, 0f, bolt);
        if (!sampled && data.partsAutoMotion && bolt != null && data.boltAxis.sqrMagnitude > 1e-6f)
            bolt.localPosition = boltRest + data.boltAxis.normalized * (data.boltTravel * boltBack);

        // ボルトストップ: 掛かっている量で、外れている → 掛かっている のコマを選ぶ
        if (!Sample(data.boltStopClip, data.boltStopFrames, stopEngage, boltStop) && data.partsAutoMotion && boltStop != null && data.boltStopAxis.sqrMagnitude > 1e-6f)
            boltStop.localRotation = stopRest * Quaternion.AngleAxis(data.boltStopAngle * stopEngage, data.boltStopAxis.normalized);

        PoseOtherParts();

        root.localPosition = pos;   // 銃の一番上は、アニメに入っていても元に戻す(銃の構えは WeaponSystem が決める)
        root.localRotation = rot;
        root.localScale = scale;
    }

    /// <summary>ほかの部品(チャージングハンドル・セレクター・マガジンリリース・マガジン・フォロワー)を、今の状態の姿勢にする</summary>
    private void PoseOtherParts()
    {
        // チャージングハンドル・マガジンリリース: 1 回だけ再生して、始めの姿勢へ戻る
        Sample(data.chargingHandleClip, data.chargingHandleFrames, OnceProgress(ref chargeStart, data.chargingHandleClip, data.chargingHandleFrames), chargingHandle);
        Sample(data.magReleaseClip, data.magReleaseFrames, OnceProgress(ref magReleaseStart, data.magReleaseClip, data.magReleaseFrames), magRelease);

        // セレクター: 今のコマから、目標のコマ(今の射撃モードの位置)へ、アニメの速さで動く
        if (data.selectorClip != null && selectorFrame >= 0f)
        {
            selectorFrame = Mathf.MoveTowards(selectorFrame, selectorTarget, Fps(data.selectorClip) * Time.deltaTime);
            SampleAt(data.selectorClip, selectorFrame, selector);
        }

        // マガジン: 抜く・差す動作の途中なら、そのコマ。終わったら、抜けていれば抜けた姿勢、差さっていれば差さった姿勢
        if (data.magazineClip != null)
        {
            Vector2Int frames = magOut ? data.magOutFrames : data.magInFrames;
            float t = 1f;
            if (magActionStart >= 0f)
            {
                t = Mathf.Clamp01((Time.time - magActionStart) / Mathf.Max(ClipDuration(data.magazineClip, frames, 0.3f), 0.001f));
                if (t >= 1f) magActionStart = -1f;
            }
            Sample(data.magazineClip, frames, t, magazine);
        }

        // フォロワー: 弾が減るほど上へ
        Sample(data.followerClip, data.followerFrames, follower, followerPart);   // マガジンのあと(フォロワーはマガジンの子)
    }

    /// <summary>1 回だけ再生する動作の進み具合(0〜1)。動いていなければ 0(始めの姿勢)。終わったら止める</summary>
    private float OnceProgress(ref float start, AnimationClip clip, Vector2Int frames)
    {
        if (start < 0f) return 0f;
        float t = Mathf.Clamp01((Time.time - start) / Mathf.Max(ClipDuration(clip, frames, 0.3f), 0.001f));
        if (t >= 1f) { start = -1f; return 0f; }
        return t;
    }

    /// <summary>コマの範囲を、アニメの速さで再生したときの時間(秒)。アニメが無ければ fallback</summary>
    private float ClipDuration(AnimationClip clip, Vector2Int frames, float fallback)
    {
        return clip != null && frames.y > frames.x ? (frames.y - frames.x) / Fps(clip) : fallback;
    }

    // ================================================================
    // 部品ごとのアニメ
    // ================================================================

    private Vector2Int BoltFrames(BoltAction a) => a switch
    {
        BoltAction.Cycle => data.boltCycleFrames,
        BoltAction.Lock => data.boltLockFrames,
        BoltAction.Release => data.boltReleaseFrames,
        _ => Vector2Int.zero,
    };

    /// <summary>
    /// ボルトの動作を始める。duration が正なら、その時間に合わせて再生する(1 発の時間)。
    /// 負なら、アニメの速さのまま(アニメが無いときは fallback 秒)
    /// </summary>
    private void StartBolt(BoltAction a, float duration, float fallback)
    {
        Vector2Int frames = BoltFrames(a);
        boltAction = a;
        boltActionStart = Time.time;
        bool hasClip = data.boltClip != null && frames.y > frames.x;
        boltActionDuration = duration > 0f ? duration : hasClip ? (frames.y - frames.x) / Fps(data.boltClip) : fallback;
    }

    /// <summary>ボルトストップが動く時間(アニメがあれば、そのコマの長さ)</summary>
    private float StopTime()
    {
        Vector2Int fr = data.boltStopFrames;
        return data.boltStopClip != null && fr.y > fr.x ? (fr.y - fr.x) / Fps(data.boltStopClip) : data.boltStopTime;
    }

    private float Fps(AnimationClip clip) => data.partsClipFps > 0f ? data.partsClipFps : Mathf.Max(clip.frameRate, 1f);

    /// <summary>
    /// アニメの、コマの範囲(始め〜終わり)の t(0〜1)の姿勢にする。part があれば、その部品(と子)の動きだけを使う。
    /// アニメが無い・範囲が無ければ false
    /// </summary>
    private bool Sample(AnimationClip clip, Vector2Int frames, float t, Transform part)
    {
        if (clip == null || frames.y <= frames.x) return false;
        SampleAt(clip, Mathf.Lerp(frames.x, frames.y, Mathf.Clamp01(t)), part);
        return true;
    }

    /// <summary>
    /// アニメの frame コマ目の姿勢にする。part があれば、ほかの部品は元のまま(アニメに、ほかの部品の動きが入っていても、上書きしない)。
    /// part が無ければ(部品が見つからない)、アニメの全部の動きを使う。
    /// アニメの座標が、武器のモデルと違えば(Parts Clip Rotation / Parts Clip Scale)、アニメが動かした部品の位置・向きを、モデルの座標に直す
    /// </summary>
    private void SampleAt(AnimationClip clip, float frame, Transform part)
    {
        if (all == null)
        {
            clip.SampleAnimation(gameObject, frame / Fps(clip));
            return;
        }
        bool[] mine = part != null ? OwnMask(part) : null;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] == null) continue;
            all[i].GetLocalPositionAndRotation(out savedPos[i], out savedRot[i]);
            savedScale[i] = all[i].localScale;
        }
        clip.SampleAnimation(gameObject, frame / Fps(clip));

        Quaternion conv = Quaternion.Euler(data.partsClipRotation);
        float k = data.partsClipScale;
        bool convert = k != 1f || conv != Quaternion.identity;
        Quaternion convInv = Quaternion.Inverse(conv);
        for (int i = 0; i < all.Length; i++)
        {
            Transform t = all[i];
            if (t == null || t == transform) continue;
            if (mine != null && !mine[i])
            {
                // ほかの部品: 元に戻す
                t.SetLocalPositionAndRotation(savedPos[i], savedRot[i]);
                t.localScale = savedScale[i];
                continue;
            }
            if (!convert) continue;
            // この部品: アニメが動かしたもの(値が変わったもの)だけ、アニメの座標からモデルの座標に直す
            t.GetLocalPositionAndRotation(out Vector3 p, out Quaternion r);
            if (p != savedPos[i]) p = conv * p * k;
            if (r != savedRot[i]) r = conv * r * convInv;
            t.SetLocalPositionAndRotation(p, r);
        }
    }

    /// <summary>モデルの中の各オブジェクトが、その部品(または、その子)かどうか</summary>
    private bool[] OwnMask(Transform part)
    {
        if (ownMasks.TryGetValue(part, out bool[] mask)) return mask;
        mask = new bool[all.Length];
        for (int i = 0; i < all.Length; i++) mask[i] = all[i] != null && all[i].IsChildOf(part);
        ownMasks[part] = mask;
        return mask;
    }

    /// <summary>名前で部品を探す(大文字小文字は区別しない)。同じ名前を先に、無ければ名前を含むものを探す</summary>
    private Transform Find(string partName)
    {
        if (string.IsNullOrWhiteSpace(partName)) return null;
        string key = partName.Trim();
        Transform[] all = GetComponentsInChildren<Transform>(true);
        foreach (Transform t in all)
            if (t != transform && string.Equals(t.name, key, System.StringComparison.OrdinalIgnoreCase)) return t;
        foreach (Transform t in all)
            if (t != transform && t.name.IndexOf(key, System.StringComparison.OrdinalIgnoreCase) >= 0) return t;
        return null;
    }

    private void SetAnimTrigger(string name) { if (useAnimator && animParams.Contains(name)) animator.SetTrigger(name); }
    private void SetAnimBool(string name, bool value) { if (useAnimator && animParams.Contains(name)) animator.SetBool(name, value); }
    private void SetAnimFloat(string name, float value) { if (useAnimator && animParams.Contains(name)) animator.SetFloat(name, value); }
}
