using System;

/// <summary>薬室の中</summary>
public enum ChamberState { Empty, Round, Spent }   // 空 / 弾が入っている / 撃った後の空薬莢が残っている

/// <summary>ボルトの位置</summary>
public enum BoltState { Closed, Open, LockedBack }   // 前で閉じている / 動いている途中 / 後ろで止まっている

/// <summary>
/// 銃 1 丁の中身(薬室・ボルト・マガジン)と、そのルール。Unity の画面・時間には関わらない(状態とルールだけ)。
/// 動作(リロード・アタッチ)は、この状態を、決まったメソッドだけで書き換える:
///   FireRound / EjectMagazine / InsertMagazine / ChargeRound / ReleaseBolt / LockBoltBack
/// 変わるたびにイベントが出る。見た目(WeaponParts)と音は、そのイベントを聞いて動く。
/// </summary>
public class WeaponInstance
{
    public readonly WeaponDef def;

    public ChamberState Chamber { get; private set; }
    public AmmoTypeDef ChamberedType { get; private set; }
    public BoltState Bolt { get; private set; }
    public Magazine Magazine { get; private set; }   // 差さっているマガジン(無ければ null)

    /// <summary>1 発撃った。引数: 撃った弾の弾種、撃ったあとボルトが後ろで止まったか</summary>
    public event Action<AmmoTypeDef, bool> Fired;
    /// <summary>マガジンが抜けた。引数: 抜けたマガジン</summary>
    public event Action<Magazine> MagEjected;
    /// <summary>マガジンが差さった</summary>
    public event Action<Magazine> MagInserted;
    /// <summary>ボルトリリースで、ボルトが前へ戻った</summary>
    public event Action BoltReleased;
    /// <summary>チャージングハンドルを引いて戻した</summary>
    public event Action Charged;

    public WeaponInstance(WeaponDef def) { this.def = def; }

    // ---------------- 問い合わせ(ルール) ----------------

    /// <summary>撃てるか。薬室のある銃は薬室に弾があるとき、無い銃はマガジンに弾があるとき</summary>
    public bool CanFire => def.hasChamber
        ? Chamber == ChamberState.Round && Bolt == BoltState.Closed
        : Magazine != null && !Magazine.IsEmpty;

    public bool BoltLocked => Bolt == BoltState.LockedBack;
    public bool HasChamberedRound => Chamber == ChamberState.Round;
    public bool HasMagazine => Magazine != null;

    /// <summary>このマガジンを差せるか(差さっていない、容量が銃に合う)</summary>
    public bool CanInsert(Magazine m) => m != null && Magazine == null && m.maxCapacity <= def.magazineSize;

    /// <summary>薬室へ弾を送れるか(薬室が空で、マガジンに弾がある)</summary>
    public bool CanCharge => def.hasChamber && Chamber != ChamberState.Round && Magazine != null && !Magazine.IsEmpty;

    // ---------------- 状態の変更 ----------------

    /// <summary>
    /// 1 発撃った。薬室の弾が空薬莢になり、ボルトが 1 往復して、次の弾を送る(マガジンが空なら、ボルトが止まる)。
    /// 撃った弾の弾種を返す。撃てなければ false
    /// </summary>
    public bool FireRound(out AmmoTypeDef fired)
    {
        fired = null;
        if (!CanFire) return false;
        if (!def.hasChamber)
        {
            Magazine.Pop(out fired);
        }
        else
        {
            fired = ChamberedType;
            ChamberedType = null;
            Chamber = ChamberState.Spent;   // 薬莢は、ボルトが下がるときに出る
            CycleBolt();
        }
        Fired?.Invoke(fired, BoltLocked);
        return true;
    }

    /// <summary>ボルトの往復: 空薬莢を出し、マガジンから次の弾を送る。マガジンが空ならボルトが後ろで止まる(Bolt Hold Open)</summary>
    private void CycleBolt()
    {
        Chamber = ChamberState.Empty;
        if (Magazine != null && Magazine.Pop(out AmmoTypeDef next))
        {
            Chamber = ChamberState.Round;
            ChamberedType = next;
            Bolt = BoltState.Closed;
        }
        else if (Magazine != null && def.boltHoldOpen) Bolt = BoltState.LockedBack;
        else Bolt = BoltState.Closed;   // マガジンが抜けていれば、ボルトは前へ戻り、薬室は空のまま
    }

    /// <summary>マガジンを抜く。抜いたマガジンを返す(無ければ null)</summary>
    public Magazine EjectMagazine()
    {
        Magazine m = Magazine;
        if (m == null) return null;
        Magazine = null;
        MagEjected?.Invoke(m);
        return m;
    }

    /// <summary>マガジンを差す。差せなければ false</summary>
    public bool InsertMagazine(Magazine m)
    {
        if (!CanInsert(m)) return false;
        Magazine = m;
        MagInserted?.Invoke(m);
        return true;
    }

    /// <summary>
    /// チャージングハンドルを引いて戻す: ボルトが 1 往復して、薬室の弾(または空薬莢)を出し、マガジンから弾を送る。
    /// ボルトが後ろで止まっていれば、前へ戻る
    /// </summary>
    public void ChargeRound()
    {
        ChamberedType = null;   // 薬室の弾・空薬莢は排出される
        CycleBolt();            // マガジンが空なら、ボルトは後ろで止まる
        Charged?.Invoke();
    }

    /// <summary>ボルトリリース: ボルトが前へ戻り、マガジンの弾を薬室へ送る(止まっていない・空のマガジンなら何もしない)</summary>
    public bool ReleaseBolt()
    {
        if (Bolt != BoltState.LockedBack || Magazine == null || Magazine.IsEmpty) return false;
        Bolt = BoltState.Closed;
        CycleBolt();
        BoltReleased?.Invoke();
        return true;
    }

    /// <summary>ボルトを後ろで止める</summary>
    public void LockBoltBack()
    {
        Bolt = BoltState.LockedBack;
        Chamber = ChamberState.Empty;
        ChamberedType = null;
    }

    /// <summary>薬室に、弾種つきで 1 発入れた状態にする(最初に持つ状態・調査用)</summary>
    public void SetChambered(AmmoTypeDef type)
    {
        Chamber = ChamberState.Round;
        ChamberedType = type;
        Bolt = BoltState.Closed;
    }

    /// <summary>最初に持つ状態にする: マガジンを差して、そこから 1 発を薬室へ送る</summary>
    public void LoadInitial(Magazine m)
    {
        Magazine = m;
        Bolt = BoltState.Closed;
        Chamber = ChamberState.Empty;
        ChamberedType = null;
        if (def.hasChamber && m != null && m.Pop(out AmmoTypeDef t)) SetChambered(t);
    }
}
