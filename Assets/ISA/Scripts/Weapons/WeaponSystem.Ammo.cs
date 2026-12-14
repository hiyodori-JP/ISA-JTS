using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// WeaponSystem の、弾薬とリロード。銃の中身(薬室・ボルト・差さっているマガジン)は WeaponInstance が持ち、ルールもそこにある。
/// ここは、
///  ・持っているマガジン(mags。差さっているものも、抜いて手に持っているものも)
///  ・リロードの計画(今の状態から、必要な手順だけを作る。だから、途中で止めても、続きから再開できる)
///  ・手順の実行(マガジンを抜く / 差す / 薬室へ送る)
/// を担当する。手順は ActionRunner が時間で進める(WeaponSystem.Actions.cs)。
/// 薬室のある銃(Has Chamber)は、実銃と同じ順で弾が動く(WeaponInstance のルール):
///  ・撃てるのは、薬室に弾があるときだけ。撃つと、ボルトが戻るときにマガジンの一番上の弾を薬室へ送る
///  ・マガジンが空なら、ボルトが後ろで止まる(Bolt Hold Open)。マガジンが抜けていれば、ボルトは前へ戻り、薬室は空のまま
///  ・リロード: マガジンを抜く → 差す → 薬室が空なら、止まったボルトはボルトリリース、前にあればチャージングハンドルで弾を送る
///  ・薬室に弾があるままマガジンを替えると、マガジン + 薬室の 1 発になる(+1)
///  ・最初は、マガジンから 1 発を薬室へ送った状態で持っている
/// </summary>
public partial class WeaponSystem
{
    // ============================================================
    // 弾薬
    // ============================================================
    /// <summary>今の武器の中身(薬室・ボルト・マガジン)</summary>
    private WeaponInstance inst;

    private Magazine CurrentMag => mags != null && mags.Count > 0 ? mags[magIndex] : null;

    /// <summary>薬室に弾がある</summary>
    public bool HasChamberedRound => inst != null && inst.HasChamberedRound;
    /// <summary>ボルトが後ろで止まっている(撃ち切った)</summary>
    public bool BoltLocked => inst != null && inst.BoltLocked;
    /// <summary>マガジンが差さっている(リロードの途中で抜いている間は false)</summary>
    public bool MagazineInserted => inst != null && inst.HasMagazine;
    /// <summary>差さっているマガジン(抜けていれば null)</summary>
    public Magazine InsertedMagazine => inst != null ? inst.Magazine : null;

    /// <summary>調査用: 薬室に弾が無ければ、標準の弾を 1 発入れる</summary>
    public void DebugEnsureChambered()
    {
        if (inst != null && !inst.HasChamberedRound) inst.SetChambered(null);
    }

    private void SaveAmmo()
    {
        if (ammoStates == null || CurrentWeaponData == null || mags == null) return;
        ammoStates[CurrentIndex].index = magIndex;   // 中身(inst)とマガジンの一覧は、同じものを持ち続けるので、番号だけ控える
    }

    private void LoadAmmo()
    {
        var s = ammoStates[CurrentIndex];
        if (s.inst == null)
        {
            s.mags = new List<Magazine>();
            for (int i = 0; i < CurrentWeaponData.startingMagazines; i++)
                s.mags.Add(new Magazine(CurrentWeaponData.magazineSize, CurrentWeaponData.magazineSize));
            s.index = 0;
            s.inst = new WeaponInstance(CurrentWeaponData);
            // 最初は、マガジンを差して、そこから 1 発を薬室へ送って、撃てる状態で持っている
            s.inst.LoadInitial(s.mags.Count > 0 ? s.mags[0] : null);
            WireInstance(s.inst);
        }
        mags = s.mags; magIndex = s.index; inst = s.inst;
    }

    /// <summary>中身の変化(撃った・マガジンが抜けた/差さった・ボルトの動き)を聞いて、音と部品の動きにする</summary>
    private void WireInstance(WeaponInstance i)
    {
        i.Fired += (type, locked) =>
        {
            var d = CurrentWeaponData;
            if (locked) PlayHandling(d.boltLockSound);   // 最後の 1 発: ボルトが後ろで止まる
            if (parts != null) parts.OnFire(d.FireInterval, locked);   // ボルトが下がって戻る(最後の 1 発では、後ろで止まる)
        };
        i.MagEjected += m =>
        {
            var d = CurrentWeaponData;
            PlayHandling(d.magOutSound);
            if (parts != null) parts.OnMagOut(d.dropEmptyMagazine && m != null && m.IsEmpty);
        };
        i.MagInserted += m =>
        {
            PlayHandling(CurrentWeaponData.magInSound);
            if (parts != null) parts.OnMagIn();
        };
        i.BoltReleased += () =>
        {
            PlayHandling(CurrentWeaponData.boltReleaseSound);
            if (parts != null) parts.OnBoltRelease();
        };
        i.Charged += () =>
        {
            var d = CurrentWeaponData;
            PlayHandling(d.chargingHandleSound != null ? d.chargingHandleSound : d.boltReleaseSound);
            if (parts != null) parts.OnChargingHandle();
        };
    }

    /// <summary>次の 1 発を撃てるか(薬室のある銃は、薬室に弾があるときだけ)</summary>
    private bool HasAmmo => inst != null && inst.CanFire;

    // ============================================================
    // リロードの計画
    // ============================================================
    private bool reloadSwapMag;      // このリロードでマガジンを替える(差す)
    private bool reloadChamber;      // このリロードで、薬室へ弾を送る
    private bool reloadMagOutDone, reloadMagInDone, reloadChamberDone;

    /// <summary>
    /// 今の状態から、リロードの計画(時間と手順)を作る。することが無ければ null。
    /// 計画は今の状態から作るので、途中(マガジンを抜いたあと)で止めたあとに作り直すと、続きの手順だけになる(時間も、その分短い)
    /// </summary>
    private ActionDef PlanReload(out bool swap, out bool chamber)
    {
        var data = CurrentWeaponData;
        swap = chamber = false;
        if (mags == null || mags.Count == 0 || inst == null) return null;
        Magazine current = CurrentMag;
        Magazine best = BestOtherMagazine();
        bool inserted = inst.HasMagazine;

        // マガジンを替える: もっと弾の多いマガジンがある、または今マガジンが抜けている
        swap = (best != null && (!inserted || current == null || best.currentAmmo > current.currentAmmo))
               || (!inserted && current != null && !current.IsEmpty);
        // 薬室へ送る: 薬室が空で、差さる(差さっている)マガジンに弾がある
        Magazine willBeInserted = swap ? (best != null && (current == null || !inserted || best.currentAmmo > current.currentAmmo) ? best : current)
                                       : inst.Magazine;
        chamber = data.hasChamber && !inst.HasChamberedRound && willBeInserted != null && !willBeInserted.IsEmpty;
        if (!swap && !chamber) return null;   // することがない

        if (!swap)
        {
            // チャージングハンドルだけ(マガジンはそのまま): 半分の時刻で引く
            return new ActionDef("Reload_Chamber", Mathf.Max(data.chargeTime, 0.05f)).Add(ActionStepKind.Chamber, 0.5f);
        }

        float duration;
        if (inst.HasChamberedRound)
            duration = inserted && current != null && !current.IsEmpty && best != null && best.IsFull
                ? data.tacticalReloadTime : data.reloadWithChamberTime;
        else
            duration = data.reloadTime;
        string name = inst.HasChamberedRound ? "Reload_Tactical" : "Reload_Empty";

        // 続きから: マガジンがもう抜けていれば、抜くまでの時間は飛ばす
        float skip = inserted ? 0f : Mathf.Clamp(data.reloadMagOutAt, 0f, 0.9f);
        float Remap(float at) => skip <= 0f ? at : Mathf.Clamp01((at - skip) / (1f - skip));
        var plan = new ActionDef(name, duration * (1f - skip));
        if (inserted) plan.Add(ActionStepKind.MagOut, data.reloadMagOutAt);
        plan.Add(ActionStepKind.MagIn, Remap(data.reloadMagInAt));
        if (chamber) plan.Add(ActionStepKind.Chamber, Remap(data.reloadBoltAt));
        return plan;
    }

    private void StartReload()
    {
        var plan = PlanReload(out bool swap, out bool chamber);
        if (plan == null) return;

        reloadSwapMag = swap;
        reloadChamber = chamber;
        reloadMagOutDone = !swap || !inst.HasMagazine;   // 抜けていれば、抜く手順はいらない
        reloadMagInDone = !swap;
        reloadChamberDone = !chamber;

        BeginAction(ActionKind.Reload, plan, !CurrentWeaponData.reloadSoundsFromAnimation);
        player.TriggerAnim("Reload");
    }

    /// <summary>リロードが終わった(または時間が来た): アニメのイベントが来なかった手順も、ここで必ず済ませる</summary>
    private void FinishReload()
    {
        if (!reloadMagOutDone) DoMagOut();
        if (!reloadMagInDone) DoMagIn();
        if (!reloadChamberDone) DoChamber();
    }

    // ============================================================
    // 手順の実行(WeaponInstance の状態を動かす。音と部品の動きは、WireInstance のイベントが行う)
    // ============================================================

    /// <summary>マガジンを抜く</summary>
    private void DoMagOut()
    {
        reloadMagOutDone = true;
        if (inst.HasMagazine) inst.EjectMagazine();
    }

    /// <summary>マガジンを差す(いちばん弾の多いマガジン。今のマガジンより多くなければ、今のマガジンを差し直す)</summary>
    private void DoMagIn()
    {
        if (!reloadMagOutDone) DoMagOut();
        reloadMagInDone = true;
        if (inst.HasMagazine || mags == null || mags.Count == 0) return;
        Magazine best = BestOtherMagazine();
        if (best != null && (CurrentMag == null || best.currentAmmo > CurrentMag.currentAmmo)) magIndex = mags.IndexOf(best);
        inst.InsertMagazine(CurrentMag);
    }

    /// <summary>
    /// 薬室へ弾を送る。ボルトが後ろで止まっていれば、ボルトリリース(ボルトストップを押す)。
    /// ボルトが前にあれば、チャージングハンドルを引いて戻す
    /// </summary>
    private void DoChamber()
    {
        reloadChamberDone = true;
        if (!CurrentWeaponData.hasChamber || inst.HasChamberedRound) return;
        if (inst.BoltLocked) inst.ReleaseBolt();   // 空のマガジンのままなら、ボルトストップは掛かったまま
        else inst.ChargeRound();
    }

    private Magazine BestOtherMagazine()
    {
        Magazine best = null;
        for (int i = 0; i < mags.Count; i++)
        {
            if (i == magIndex || mags[i].IsEmpty) continue;
            if (best == null || mags[i].currentAmmo > best.currentAmmo) best = mags[i];
        }
        return best;
    }
}
