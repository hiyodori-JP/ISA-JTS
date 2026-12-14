using UnityEngine;

/// <summary>
/// 地面に置かれたアイテム(インベントリから捨てたものなど)。Rigidbody は付けず、物理では動かない。
/// 置くときは、置いた人のまわり(足元〜1m)で、ほかのアイテムと重ならない場所を選び、その真下の地面・床に置く(坂なら、坂に沿って傾ける)。
/// 壁の向こうには置かない。プレイヤーは F で拾う(ItemPicker)。
/// 見た目は、アイテムの World Model(無ければアタッチメントの Prefab、それも無ければ小さな箱)
/// </summary>
public class WorldItem : MonoBehaviour
{
    [Tooltip("このアイテム")]
    public ItemDef item;
    [Tooltip("数")]
    [Min(1)] public int count = 1;

    private const float DropHeight = 1.2f;    // 真下を探し始める高さ(m。腰〜胸。天井より下)
    private const float DropDepth = 4f;       // 真下を探す深さ(m)
    private const float DropRadiusMin = 0.3f; // 置く場所の、体からの距離(m)
    private const float DropRadiusMax = 1.0f;
    private const float DropSpacing = 0.3f;   // ほかの置いたアイテムと、この距離(m)は離す
    private const int DropTries = 16;

    /// <summary>
    /// アイテムを、dropper(置く人)の真下の地面・床に置く。置いたものを返す
    /// </summary>
    public static WorldItem Drop(ItemDef item, int count, Transform dropper)
    {
        if (item == null || dropper == null) return null;
        Vector3 point = dropper.position;
        Vector3 normal = Vector3.up;
        if (FindDropSpot(dropper, out RaycastHit hit))
        {
            point = hit.point;
            normal = hit.normal;
        }

        var go = new GameObject("Dropped " + item.displayName);
        Quaternion rot = Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        go.transform.SetPositionAndRotation(point, rot);
        var wi = go.AddComponent<WorldItem>();
        wi.item = item;
        wi.count = Mathf.Max(1, count);
        wi.BuildVisual();
        wi.SitOnGround(point, normal);
        return wi;
    }

    /// <summary>
    /// 置く場所: 体のまわりをランダムに試し、壁の向こうでなく、ほかの置いたアイテムから離れた地面・床を選ぶ。
    /// どこも空いていなければ、いちばん離れていた場所
    /// </summary>
    private static bool FindDropSpot(Transform dropper, out RaycastHit spot)
    {
        Transform self = dropper.root;
        Vector3 chest = dropper.position + Vector3.up * DropHeight;
        spot = default;
        float bestGap = -1f;
        for (int i = 0; i < DropTries; i++)
        {
            Vector2 dir = Random.insideUnitCircle.normalized;
            float dist = Random.Range(DropRadiusMin, DropRadiusMax);
            Vector3 start = chest + new Vector3(dir.x, 0f, dir.y) * dist;
            if (Blocked(chest, start, self)) continue;   // 壁の向こう
            if (!FindGround(start, self, out RaycastHit hit)) continue;
            float gap = NearestItemDistance(hit.point);
            if (gap > bestGap) { bestGap = gap; spot = hit; }
            if (gap >= DropSpacing) return true;
        }
        if (bestGap >= 0f) return true;
        return FindGround(chest, self, out spot);   // まわりが壁だらけなら、真下
    }

    private static bool Blocked(Vector3 from, Vector3 to, Transform self)
    {
        foreach (RaycastHit h in Physics.RaycastAll(from, to - from, Vector3.Distance(from, to), ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.collider.transform.IsChildOf(self)) continue;
            if (h.collider.attachedRigidbody != null && !h.collider.attachedRigidbody.isKinematic) continue;
            return true;
        }
        return false;
    }

    private static float NearestItemDistance(Vector3 point)
    {
        float best = float.MaxValue;
        foreach (Collider c in Physics.OverlapSphere(point, DropSpacing * 2f, ~0, QueryTriggerInteraction.Collide))
        {
            WorldItem w = c.GetComponentInParent<WorldItem>();
            if (w != null) best = Mathf.Min(best, Vector3.Distance(point, w.transform.position));
        }
        return best;
    }

    /// <summary>真下の地面・床。自分の体・トリガー・物理で動く物(弾・薬莢など)は除く</summary>
    private static bool FindGround(Vector3 start, Transform self, out RaycastHit ground)
    {
        RaycastHit[] hits = Physics.RaycastAll(start, Vector3.down, DropDepth, ~0, QueryTriggerInteraction.Ignore);
        ground = default;
        float best = float.MaxValue;
        foreach (RaycastHit h in hits)
        {
            if (h.collider.transform.IsChildOf(self)) continue;
            if (h.collider.attachedRigidbody != null && !h.collider.attachedRigidbody.isKinematic) continue;
            if (h.collider.GetComponentInParent<WorldItem>() != null) continue;   // 置いたアイテムの上には積まない
            if (h.distance < best) { best = h.distance; ground = h; }
        }
        return best < float.MaxValue;
    }

    private void BuildVisual()
    {
        GameObject model = item is AttachmentDef a ? a.prefab : null;
        if (item.worldModel != null) model = item.worldModel;
        if (model != null)
        {
            GameObject m = Instantiate(model, transform);
            m.transform.localPosition = Vector3.zero;
            m.transform.localRotation = Quaternion.identity;
            // 物理で動かさない(付いていても止める)
            foreach (Rigidbody rb in m.GetComponentsInChildren<Rigidbody>()) Destroy(rb);
            foreach (MonoBehaviour script in m.GetComponentsInChildren<MonoBehaviour>()) script.enabled = false;
        }
        else
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(box.GetComponent<Collider>());
            box.transform.SetParent(transform, false);
            box.transform.localScale = new Vector3(0.18f, 0.08f, 0.12f);
            box.transform.localPosition = new Vector3(0f, 0.04f, 0f);
        }

        // 拾うとき・調べるときの当たり(体や弾は、すり抜ける)
        Bounds b = LocalBounds();
        var col = gameObject.AddComponent<BoxCollider>();
        col.isTrigger = true;
        col.center = b.center;
        col.size = Vector3.Max(b.size, Vector3.one * 0.1f);
    }

    /// <summary>見た目の底が、地面にちょうど付くように上下を合わせる</summary>
    private void SitOnGround(Vector3 point, Vector3 normal)
    {
        Renderer[] rs = GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return;
        float lowest = float.MaxValue;
        foreach (Renderer r in rs)
        {
            Bounds b = r.bounds;
            Vector3 c = b.center, e = b.extents;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                lowest = Mathf.Min(lowest, Vector3.Dot(corner - point, normal));
            }
        }
        transform.position -= normal * lowest;
    }

    private Bounds LocalBounds()
    {
        Renderer[] rs = GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(Vector3.up * 0.05f, Vector3.one * 0.1f);
        Bounds b = new Bounds(transform.InverseTransformPoint(rs[0].bounds.center), Vector3.zero);
        foreach (Renderer r in rs)
        {
            Bounds w = r.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = w.center + Vector3.Scale(w.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                b.Encapsulate(transform.InverseTransformPoint(corner));
            }
        }
        return b;
    }
}
