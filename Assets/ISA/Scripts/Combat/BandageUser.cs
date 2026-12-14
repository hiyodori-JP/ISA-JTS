using UnityEngine;

/// <summary>
/// 医療アイテム(包帯・止血帯・鎮痛剤・添え木・輸血用血液)を使う。プレイヤーのルート(Health と同じオブジェクト)に付ける。
///  ・使い始めると、アイテムの Use Time 秒かかる。その間は、走れない・伏せられない・移動が遅い。終わると、アイテムが 1 つ減り、Health の手当てをする
///  ・部位を選ぶアイテム(包帯・止血帯・添え木)は、部位を渡す(インベントリの体の画面)。渡さなければ、いちばん必要な部位
///  ・H キー: 出血の手当て。腕・脚に重い出血があり、まだ止血帯を巻いておらず、止血帯を持っていれば止血帯、それ以外は包帯
///  ・インベントリに医療アイテムが無いときは、前のとおり、Bandage Count の包帯を使う
/// 使っている間に撃たれても、そのまま続く(中断したいなら cancelOnHit をオン)。意識が無いと使えない。
/// 画面の表示(UI)は作らない。使っている間は IsUsing / Progress を見て、演出(アニメーション・音)で表現する。
/// </summary>
[RequireComponent(typeof(Health))]
public class BandageUser : MonoBehaviour
{
    [Header("=== 包帯(インベントリに医療アイテムが無いとき)===")]
    [Tooltip("持っている包帯の数。インベントリに包帯があれば、そちらを使う。巻く時間は医療データ(MedicalData)の包帯の時間")]
    public int bandageCount = 3;
    [Tooltip("使っている間に、撃たれたら、中断する")]
    public bool cancelOnHit = false;

    private bool isUsing;
    /// <summary>アイテムを使っている間は true。この間、プレイヤーは、ダッシュ・伏せる・伏せから立つことができず、移動も半分の速さ</summary>
    public bool IsUsing
    {
        get => isUsing;
        private set
        {
            isUsing = value;
            if (player != null) player.UsingItem = value;
        }
    }
    public float Progress => IsUsing ? Mathf.Clamp01(timer / Mathf.Max(CurrentUseTime, 0.01f)) : 0f;
    /// <summary>今使っているアイテム(インベントリのもの。前のとおりの包帯なら null)</summary>
    public MedicalItemDef CurrentItem { get; private set; }
    /// <summary>今使っているアイテムを使う部位(部位を選ばないアイテムなら null)</summary>
    public BodyRegion? CurrentTarget { get; private set; }
    /// <summary>今使っているアイテムの名前(画面用)</summary>
    public string CurrentName => CurrentItem != null ? CurrentItem.displayName : "包帯";

    private float CurrentUseTime => CurrentItem != null ? CurrentItem.UseTime : health.Medical.bandageUseTime;

    private Health health;
    private FpsPlayer player;
    private PlayerInventory inventory;
    private float timer;

    void Awake()
    {
        health = GetComponent<Health>();
        player = GetComponent<FpsPlayer>();
        inventory = GetComponent<PlayerInventory>();
    }

    void OnEnable()
    {
        if (health == null) health = GetComponent<Health>();
        health.Damaged += OnDamaged;
    }

    void OnDisable()
    {
        if (health != null) health.Damaged -= OnDamaged;
        IsUsing = false;   // 無効になったら、プレイヤーの制限も解く
    }

    void Update()
    {
        if (!health.IsAlive || health.IsUnconscious) { IsUsing = false; return; }

        if (!IsUsing)
        {
            if (FpsInput.BandagePressed) TryStartBandage();
            return;
        }

        timer += Time.deltaTime;
        if (timer >= CurrentUseTime) Finish();
    }

    // ================================================================
    // 使えるか
    // ================================================================

    /// <summary>このアイテムを、この部位(null なら自動)に、今使えるか</summary>
    public bool CanUse(MedicalItemDef item, BodyRegion? target = null)
    {
        if (IsUsing || health == null || !health.IsAlive || health.IsUnconscious || item == null) return false;
        if (Inventory == null || Inventory.Count(item) <= 0) return false;
        return Helps(item.kind, target);
    }

    /// <summary>その種類のアイテムが、その部位(null なら自動)に効くか</summary>
    public bool Helps(MedicalKind kind, BodyRegion? target)
    {
        switch (kind)
        {
            case MedicalKind.Bandage:
                return target.HasValue ? health.RegionNeedsBandage(target.Value) : health.WorstBandageRegion() != null;
            case MedicalKind.Tourniquet:
                if (target.HasValue) return Health.IsLimb(target.Value) && !health.HasTourniquet(target.Value) && health.RegionBleedRate(target.Value) > 0f;
                return health.WorstLimbBleed() != null;
            case MedicalKind.Splint:
                if (target.HasValue) return Health.IsLimb(target.Value) && health.IsFractured(target.Value) && !health.IsSplinted(target.Value);
                return health.UnsplintedFracture() != null;
            case MedicalKind.Painkiller:
                return health.Pain > 0.05f;
            default:
                return health.Current < health.MaxBlood && health.TransfusionRemaining <= 0f;
        }
    }

    /// <summary>部位を指定しなかったときに使う部位(自動)。部位を選ばないアイテムなら null</summary>
    public BodyRegion? AutoTarget(MedicalKind kind) => kind switch
    {
        MedicalKind.Bandage => health.WorstBandageRegion(),
        MedicalKind.Tourniquet => health.WorstLimbBleed(),
        MedicalKind.Splint => health.UnsplintedFracture(),
        _ => null,
    };

    // ================================================================
    // 使う
    // ================================================================

    /// <summary>インベントリのアイテムを使い始める。target = 部位(null なら自動)。始められたら true</summary>
    public bool TryUse(MedicalItemDef item, BodyRegion? target = null)
    {
        if (!CanUse(item, target)) return false;
        CurrentItem = item;
        CurrentTarget = item.NeedsTarget ? target ?? AutoTarget(item.kind) : null;
        IsUsing = true;
        timer = 0f;
        return true;
    }

    /// <summary>
    /// H キー(と体の画面): 出血の手当て。腕・脚の動脈の出血があり、止血帯を持っていれば止血帯。それ以外は包帯
    /// (インベントリに無ければ、前のとおりの包帯)
    /// </summary>
    public void TryStartBandage()
    {
        if (IsUsing || !health.IsAlive || health.IsUnconscious) return;
        BodyRegion? limb = health.WorstLimbBleed();
        if (limb.HasValue && health.RegionWoundCount(limb.Value, WoundKind.Heavy) > 0)
        {
            MedicalItemDef tq = Inventory != null ? Inventory.Find<MedicalItemDef>(m => m.kind == MedicalKind.Tourniquet) : null;
            if (tq != null && TryUse(tq, limb)) return;
        }
        MedicalItemDef bandage = Inventory != null ? Inventory.Find<MedicalItemDef>(m => m.kind == MedicalKind.Bandage) : null;
        if (bandage != null) { TryUse(bandage); return; }
        if (bandageCount <= 0 || health.WorstBandageRegion() == null) return;
        CurrentItem = null;
        CurrentTarget = health.WorstBandageRegion();
        IsUsing = true;
        timer = 0f;
    }

    private void Finish()
    {
        IsUsing = false;
        MedicalItemDef item = CurrentItem;
        BodyRegion? target = CurrentTarget;
        CurrentItem = null;
        CurrentTarget = null;
        if (item == null)
        {
            if (health.ApplyBandage(target)) bandageCount--;
            return;
        }
        if (Inventory == null || Inventory.Count(item) <= 0) return;   // 使っている間に、無くなった
        bool done = item.kind switch
        {
            MedicalKind.Bandage => health.ApplyBandage(target),
            MedicalKind.Tourniquet => health.ApplyTourniquet(target),
            MedicalKind.Splint => health.ApplySplint(target),
            MedicalKind.Painkiller => health.TakePainkiller(),
            _ => health.StartTransfusion(item.BloodAmount, item.InfusionTime),
        };
        if (done) Inventory.Remove(item);
    }

    private PlayerInventory Inventory
    {
        get
        {
            if (inventory == null) inventory = GetComponent<PlayerInventory>();
            return inventory;
        }
    }

    private void OnDamaged(float amount, BodyPart? part, float remaining)
    {
        if (cancelOnHit && IsUsing) { IsUsing = false; CurrentItem = null; CurrentTarget = null; }
    }
}
