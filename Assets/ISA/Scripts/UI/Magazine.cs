using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// マガジン 1 本。中の弾を、1 発ずつ弾種つきで持つ(スタック: 最後に入れた弾が、最初に出る)。
/// null の弾種は、「標準の弾」(弾種を決めていない)。
/// currentAmmo は、これまでの書き方(currentAmmo-- など)のための、弾の数の窓口。
/// </summary>
[System.Serializable]
public class Magazine
{
    public int maxCapacity;
    [SerializeField] private List<AmmoTypeDef> rounds = new List<AmmoTypeDef>();   // 先頭 = 一番下、末尾 = 一番上(次に出る弾)

    public Magazine(int capacity, int ammo, AmmoTypeDef type = null)
    {
        maxCapacity = capacity;
        Load(type, ammo);
    }

    /// <summary>弾の数。増やすときは、標準の弾を足す。減らすときは、上から取る(互換用)</summary>
    public int currentAmmo
    {
        get => rounds.Count;
        set
        {
            value = Mathf.Clamp(value, 0, maxCapacity);
            while (rounds.Count > value) rounds.RemoveAt(rounds.Count - 1);
            while (rounds.Count < value) rounds.Add(null);
        }
    }

    public bool IsEmpty => rounds.Count <= 0;
    public bool IsFull => rounds.Count >= maxCapacity;
    public int GetRemainingSpace => maxCapacity - rounds.Count;

    /// <summary>次に出る弾の弾種(空なら null。標準の弾も null なので、IsEmpty と合わせて見る)</summary>
    public AmmoTypeDef TopType => rounds.Count > 0 ? rounds[rounds.Count - 1] : null;

    /// <summary>一番上の弾を取り出す。取り出せたら true</summary>
    public bool Pop(out AmmoTypeDef type)
    {
        if (rounds.Count == 0) { type = null; return false; }
        type = rounds[rounds.Count - 1];
        rounds.RemoveAt(rounds.Count - 1);
        return true;
    }

    /// <summary>弾を 1 発、上に込める。入らなければ false</summary>
    public bool Push(AmmoTypeDef type)
    {
        if (IsFull) return false;
        rounds.Add(type);
        return true;
    }

    /// <summary>同じ弾種を count 発、上に込める(入るだけ)。込めた数を返す</summary>
    public int Load(AmmoTypeDef type, int count)
    {
        int n = Mathf.Min(count, GetRemainingSpace);
        for (int i = 0; i < n; i++) rounds.Add(type);
        return n;
    }

    /// <summary>上から i 番目(0 = 一番上)の弾種</summary>
    public AmmoTypeDef TypeFromTop(int i) => i >= 0 && i < rounds.Count ? rounds[rounds.Count - 1 - i] : null;

    /// <summary>
    /// 弾の量の目安(数えないと正確な数は分からないので、重さ・見た目で分かる程度)。
    /// 0 = 空、1 = 少ない、2 = 半分くらい、3 = ほぼ満タン、4 = 満タン
    /// </summary>
    public int FillLevel
    {
        get
        {
            if (currentAmmo <= 0) return 0;
            if (currentAmmo >= maxCapacity) return 4;
            float r = (float)currentAmmo / Mathf.Max(maxCapacity, 1);
            return r >= 0.75f ? 3 : r >= 0.35f ? 2 : 1;
        }
    }

    /// <summary>弾の量の目安の言葉</summary>
    public string FillText => FillLevel switch
    {
        0 => "空",
        1 => "少ない",
        2 => "半分くらい",
        3 => "ほぼ満タン",
        _ => "満タン",
    };

    public Color GetMagazineColor()
    {
        if (IsEmpty) return Color.black;
        float ratio = (float)currentAmmo / maxCapacity;
        if (ratio >= 0.9f) return Color.white;
        if (ratio >= 0.6f) return new Color(1f, 1f, 0.7f);
        if (ratio >= 0.3f) return Color.yellow;
        return Color.red;
    }
}
