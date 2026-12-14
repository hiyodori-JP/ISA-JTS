using UnityEngine;

/// <summary>
/// 地面に置かれたアイテム(WorldItem)を拾う。プレイヤーに付ける(Health が自動で付ける)。
/// 近く(Pick Range)で、正面に見えているアイテムがあれば、F で拾う(インベントリに入るだけ。入りきらない分は残る)。
/// 拾えるアイテムを見ている間は、F で人を起こさない(WakeUser)
/// </summary>
public class ItemPicker : MonoBehaviour
{
    [Tooltip("拾える距離(m。目から)")]
    [Min(0.5f)] public float pickRange = 2.2f;
    [Tooltip("正面とみなす角度(度)")]
    [Range(2f, 45f)] public float viewAngle = 12f;
    [Tooltip("画面に、拾えるアイテムの名前を、小さく出す")]
    public bool showPrompt = true;

    /// <summary>今、見ている拾えるアイテム(無ければ null)</summary>
    public WorldItem Target { get; private set; }

    private FpsPlayer player;
    private Health health;
    private PlayerInventory inventory;
    private readonly Collider[] hits = new Collider[64];
    private GUIStyle style;
    private float fullUntil = -1f;

    void Awake()
    {
        player = GetComponent<FpsPlayer>();
        health = GetComponent<Health>();
        inventory = GetComponent<PlayerInventory>();
    }

    void Update()
    {
        if (inventory == null) inventory = GetComponent<PlayerInventory>();
        bool can = inventory != null && !FpsInput.Disabled && (health == null || (health.IsAlive && !health.IsUnconscious));
        Target = can ? FindTarget() : null;
        if (Target != null && FpsInput.InteractPressed) PickUp(Target);
    }

    private void PickUp(WorldItem w)
    {
        int left = inventory.Add(w.item, w.count);
        if (left >= w.count) { fullUntil = Time.time + 2f; return; }   // 1 つも入らない
        if (left > 0) { w.count = left; fullUntil = Time.time + 2f; return; }
        Destroy(w.gameObject);
        Target = null;
    }

    /// <summary>近くで、正面に見えている、いちばん正面に近いアイテム</summary>
    private WorldItem FindTarget()
    {
        Camera cam = FpsPlayer.ViewCameraOf(player);
        if (cam == null) return null;
        Vector3 eye = cam.transform.position;
        Vector3 forward = cam.transform.forward;
        int count = Physics.OverlapSphereNonAlloc(eye, pickRange, hits, ~0, QueryTriggerInteraction.Collide);
        WorldItem best = null;
        float bestAngle = viewAngle;
        for (int i = 0; i < count; i++)
        {
            WorldItem w = hits[i].GetComponentInParent<WorldItem>();
            if (w == null || w.item == null) continue;
            Vector3 p = hits[i].bounds.center;
            float angle = Vector3.Angle(forward, p - eye);
            if (angle >= bestAngle || !Visible(eye, p, w)) continue;
            best = w;
            bestAngle = angle;
        }
        return best;
    }

    /// <summary>目からアイテムまで、壁などで隠れていないか</summary>
    private bool Visible(Vector3 eye, Vector3 p, WorldItem w)
    {
        foreach (RaycastHit h in Physics.RaycastAll(eye, p - eye, Vector3.Distance(eye, p), ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.collider.transform.IsChildOf(transform.root)) continue;
            if (h.collider.transform.IsChildOf(w.transform)) continue;
            if (h.collider.attachedRigidbody != null && !h.collider.attachedRigidbody.isKinematic) continue;
            return false;
        }
        return true;
    }

    void OnGUI()
    {
        if (!showPrompt || Target == null || Event.current.type != EventType.Repaint) return;
        style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(Screen.height * 0.02f) };
        style.normal.textColor = new Color(0.8f, 0.8f, 0.8f, 1f);
        string name = Target.item.displayName + (Target.count > 1 ? " ×" + Target.count : "");
        string text = Time.time < fullUntil ? "持ちきれない" : $"F で拾う　{name}";
        GUI.Label(new Rect(0f, Screen.height * 0.6f, Screen.width, Screen.height * 0.05f), text, style);
    }
}
