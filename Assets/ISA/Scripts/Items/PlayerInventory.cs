using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// プレイヤーが持っているアイテム(アタッチメント・医療アイテムなど)。プレイヤーに付ける(無ければ WeaponSystem が付ける)。
/// 同じアイテムは、Max Stack まで 1 つの枠に重ねる。枠の並びは、拾った順
/// </summary>
public class PlayerInventory : MonoBehaviour
{
    [Serializable]
    public class Stack
    {
        public ItemDef item;
        [Min(1)] public int count = 1;
    }

    [Header("=== 最初に持っているアイテム ===")]
    public List<Stack> startingItems = new List<Stack>();

    [Header("=== インベントリの大きさ ===")]
    [Tooltip("持てる枠の数")]
    [Min(1)] public int slotCount = 60;

    /// <summary>今持っているアイテム(枠ごと)</summary>
    public IReadOnlyList<Stack> Slots => slots;
    /// <summary>持っているアイテムが変わった</summary>
    public event Action Changed;

    private readonly List<Stack> slots = new List<Stack>();
    private bool started;

    void Awake() => EnsureStarted();

    private void EnsureStarted()
    {
        if (started) return;
        started = true;
        foreach (Stack s in startingItems)
            if (s != null && s.item != null) Add(s.item, s.count);
    }

    /// <summary>アイテムを足す。入りきらなかった数を返す(0 なら全部入った)</summary>
    public int Add(ItemDef item, int count = 1)
    {
        EnsureStarted();
        if (item == null || count <= 0) return 0;
        int stack = Mathf.Max(item.maxStack, 1);
        foreach (Stack s in slots)
        {
            if (s.item != item || s.count >= stack) continue;
            int put = Mathf.Min(stack - s.count, count);
            s.count += put;
            count -= put;
            if (count == 0) break;
        }
        while (count > 0 && slots.Count < slotCount)
        {
            int put = Mathf.Min(stack, count);
            slots.Add(new Stack { item = item, count = put });
            count -= put;
        }
        Changed?.Invoke();
        return count;
    }

    /// <summary>アイテムを count 個減らす。足りなければ何もせず false</summary>
    public bool Remove(ItemDef item, int count = 1)
    {
        EnsureStarted();
        if (item == null || count <= 0 || Count(item) < count) return false;
        for (int i = slots.Count - 1; i >= 0 && count > 0; i--)
        {
            if (slots[i].item != item) continue;
            int take = Mathf.Min(slots[i].count, count);
            slots[i].count -= take;
            count -= take;
            if (slots[i].count <= 0) slots.RemoveAt(i);
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>そのアイテムを、全部で何個持っているか</summary>
    public int Count(ItemDef item)
    {
        EnsureStarted();
        int n = 0;
        foreach (Stack s in slots) if (s.item == item) n += s.count;
        return n;
    }

    /// <summary>条件に合う、最初のアイテム(無ければ null)</summary>
    public T Find<T>(Predicate<T> match = null) where T : ItemDef
    {
        EnsureStarted();
        foreach (Stack s in slots)
            if (s.item is T t && (match == null || match(t))) return t;
        return null;
    }
}
