using UnityEngine;

/// <summary>
/// 気絶した人を起こす。プレイヤーに付ける(Health が自動で付ける)。
/// 近く(医療データの Wake Range)で、正面にいる、倒れている人を見て、F を押し続けると、Wake Time 秒で起こす。
/// 起こせるか(Health.CanBeWoken)は、試すまで分からない。起こせない人(失血・背骨など)は、起きない
/// 起こしている間は、走れない・伏せられない・移動が遅い(アイテムを使うときと同じ)。
/// 起こせるのは、時間で覚める気絶のうち、医療データで選んだもの(初めは、ショックと痛み)。失血・背骨は起こせない。
/// ボットは Health.WakeUp() を直接呼ぶ
/// </summary>
[RequireComponent(typeof(Health))]
public class WakeUser : MonoBehaviour
{
    [Tooltip("正面とみなす角度(度)。この角度の中にいる人だけ起こせる")]
    [Range(5f, 90f)] public float viewAngle = 35f;
    [Tooltip("画面に、起こせることと、進み具合を、小さく出す")]
    public bool showPrompt = true;

    /// <summary>起こしている間は true</summary>
    public bool IsWaking => target != null && timer > 0f;
    /// <summary>起こす進み具合(0〜1)</summary>
    public float Progress => target == null ? 0f : Mathf.Clamp01(timer / Mathf.Max(health.Medical.wakeTime, 0.01f));
    /// <summary>今、見ている起こせる人(いなければ null)</summary>
    public Health Target => target;

    private Health health;
    private FpsPlayer player;
    private BandageUser bandage;
    private Health target;
    private float timer;
    private bool settingUsing;
    private readonly Collider[] hits = new Collider[64];
    private GUIStyle style;
    private float failedUntil = -1f;
    private ItemPicker picker;

    void Awake()
    {
        health = GetComponent<Health>();
        player = GetComponent<FpsPlayer>();
        bandage = GetComponent<BandageUser>();
    }

    void OnDisable() => Stop();

    void Update()
    {
        if (!health.IsAlive || health.IsUnconscious || (bandage != null && bandage.IsUsing))
        {
            Stop();
            target = null;
            return;
        }
        if (picker == null) picker = GetComponent<ItemPicker>();
        Health found = picker != null && picker.Target != null ? null : FindTarget();   // 拾えるアイテムを見ているときは、F は拾う
        if (found != target) { Stop(); target = found; }
        if (target == null || !FpsInput.InteractHeld) { Stop(); return; }

        timer += Time.deltaTime;
        SetUsing(true);
        if (timer >= health.Medical.wakeTime)
        {
            if (!target.WakeUp()) failedUntil = Time.time + 2f;
            Stop();
        }
    }

    private void Stop()
    {
        timer = 0f;
        SetUsing(false);
    }

    private void SetUsing(bool on)
    {
        if (player == null || settingUsing == on) return;
        settingUsing = on;
        player.UsingItem = on;
    }

    /// <summary>近くで、正面にいる、起こせる人のうち、いちばん正面に近い人</summary>
    private Health FindTarget()
    {
        Camera cam = FpsPlayer.ViewCameraOf(player);
        if (cam == null) return null;
        Vector3 eye = cam.transform.position;
        Vector3 forward = cam.transform.forward;
        float range = health.Medical.wakeRange;
        int count = Physics.OverlapSphereNonAlloc(eye, range, hits, ~0, QueryTriggerInteraction.Ignore);
        Health best = null;
        float bestAngle = viewAngle;
        for (int i = 0; i < count; i++)
        {
            Health h = hits[i].GetComponentInParent<Health>();
            if (h == null || h == health) continue;
            Vector3 p = hits[i].bounds.center;
            if ((p - eye).sqrMagnitude > range * range) continue;
            float angle = Vector3.Angle(forward, p - eye);
            if (angle >= bestAngle) continue;
            if (!h.IsAlive || !h.IsUnconscious) continue;   // 起こせるかは、見ただけでは分からない
            best = h;
            bestAngle = angle;
        }
        return best;
    }

    void OnGUI()
    {
        if (!showPrompt || target == null || Event.current.type != EventType.Repaint) return;
        style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(Screen.height * 0.02f) };
        style.normal.textColor = new Color(0.8f, 0.8f, 0.8f, 1f);
        string text = IsWaking ? "起こしている" : Time.time < failedUntil ? "起きない" : "F 長押しで起こす";
        GUI.Label(new Rect(0f, Screen.height * 0.6f, Screen.width, Screen.height * 0.05f), text, style);
    }
}
