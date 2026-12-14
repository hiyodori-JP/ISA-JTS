#if UNITY_EDITOR
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>銃の状態(WeaponInstance)と動作の進行(ActionRunner)の確かめ(調査用)。バッチ: -executeMethod WeaponStateVerify.Run</summary>
public static class WeaponStateVerify
{
    private static readonly StringBuilder log = new StringBuilder();
    private static int failed;

    private static void Check(string name, bool ok) { log.AppendLine((ok ? "OK   " : "FAIL ") + name); if (!ok) failed++; }

    public static void Run()
    {
        var def = ScriptableObject.CreateInstance<WeaponDef>();
        def.hasChamber = true; def.boltHoldOpen = true; def.magazineSize = 30;

        // 最初: マガジン 30 → 薬室へ 1 発、マガジン 29
        var mag = new Magazine(30, 30);
        var w = new WeaponInstance(def);
        w.LoadInitial(mag);
        Check("初め: 薬室に弾、マガジン 29", w.HasChamberedRound && mag.currentAmmo == 29 && w.CanFire);

        // 撃つ: 薬室が空になり、次の弾が送られる
        int fireEvents = 0; bool lastLocked = false;
        w.Fired += (t, l) => { fireEvents++; lastLocked = l; };
        Check("撃てる", w.FireRound(out _) && fireEvents == 1 && mag.currentAmmo == 28 && w.HasChamberedRound);

        // 全部撃つ: 最後の 1 発でボルトが止まる
        int shots = 1;
        while (w.CanFire) { w.FireRound(out _); shots++; }
        Check("30 発撃てる", shots == 30);
        Check("最後でボルトが後ろで止まる", w.BoltLocked && lastLocked && !w.HasChamberedRound && mag.IsEmpty);
        Check("止まったら撃てない", !w.CanFire);

        // 空のマガジンではボルトリリースしても止まったまま
        Check("空マガジンではリリースできない", !w.ReleaseBolt() && w.BoltLocked);

        // マガジンを抜く → 満タンを差す → ボルトリリース
        Magazine old = w.EjectMagazine();
        Check("抜けた", old == mag && !w.HasMagazine);
        var fresh = new Magazine(30, 30);
        Check("差せた", w.InsertMagazine(fresh) && w.HasMagazine);
        Check("2 本は差せない", !w.InsertMagazine(new Magazine(30, 30)));
        bool released = false; w.BoltReleased += () => released = true;
        Check("ボルトリリースで薬室に弾", w.ReleaseBolt() && released && w.HasChamberedRound && fresh.currentAmmo == 29 && !w.BoltLocked);

        // マガジンが抜けた状態で撃つ: ボルトは前、薬室は空
        w.EjectMagazine();
        w.FireRound(out _);
        Check("マガジン無しで撃つと薬室が空で止まらない", !w.HasChamberedRound && !w.BoltLocked && w.Bolt == BoltState.Closed);
        // チャージングハンドル: マガジンを差して引くと、弾が送られる
        w.InsertMagazine(fresh);
        bool charged = false; w.Charged += () => charged = true;
        w.ChargeRound();
        Check("チャージングハンドルで薬室に弾", charged && w.HasChamberedRound && fresh.currentAmmo == 28);

        // 弾種: 上に込めた弾が先に出る
        var ap = ScriptableObject.CreateInstance<AmmoTypeDef>(); ap.displayName = "AP";
        var m2 = new Magazine(30, 0);
        m2.Load(null, 3); m2.Push(ap);
        Check("上の弾の弾種", m2.TopType == ap && m2.currentAmmo == 4);
        m2.Pop(out var t0);
        Check("Pop は上から", t0 == ap && m2.currentAmmo == 3);
        m2.currentAmmo = 5;
        Check("currentAmmo の互換(増やすと標準弾)", m2.currentAmmo == 5 && m2.TypeFromTop(0) == null);

        // 薬室のない銃: マガジンから直接
        var def2 = ScriptableObject.CreateInstance<WeaponDef>(); def2.hasChamber = false; def2.magazineSize = 10;
        var w2 = new WeaponInstance(def2); var m3 = new Magazine(10, 2); w2.LoadInitial(m3);
        Check("薬室なし: マガジンの数が弾", w2.CanFire && m3.currentAmmo == 2);
        w2.FireRound(out _); w2.FireRound(out _);
        Check("薬室なし: 撃ち切ると撃てない", !w2.CanFire && m3.IsEmpty);

        // ActionRunner: 手順は時刻順、終わりで Finished、途中で Interrupt
        var r = new ActionRunner();
        var order = new StringBuilder(); bool fin = false, intr = false;
        r.StepReached += (d, s) => order.Append(s.kind).Append(',');
        r.Finished += d => fin = true;
        r.Interrupted += d => intr = true;
        var plan = new ActionDef("t", 2f).Add(ActionStepKind.MagIn, 0.5f).Add(ActionStepKind.MagOut, 0.1f).Add(ActionStepKind.Chamber, 0.9f);
        r.Begin(plan, 0f);
        r.Tick(0.1f); Check("始めはまだ何も起きない", order.Length == 0);
        r.Tick(0.3f); Check("0.1 の手順 MagOut", order.ToString() == "MagOut,");
        r.Tick(1.2f); Check("0.5 の手順 MagIn", order.ToString() == "MagOut,MagIn,");
        Check("中断できる", r.Interrupt() && intr && !r.Running && !fin);
        Check("中断したら Chamber は実行されない", order.ToString() == "MagOut,MagIn,");
        r.Begin(plan, 10f); r.Tick(13f);
        Check("時間を飛ばしても、全部の手順が順に出て Finished", order.ToString() == "MagOut,MagIn,MagOut,MagIn,Chamber," && fin && !r.Running);
        var untimed = new ActionRunner(); int steps = 0; bool fin2 = false;
        untimed.StepReached += (d, s) => steps++; untimed.Finished += d => fin2 = true;
        untimed.Begin(plan, 0f, false); untimed.Tick(1f); untimed.Tick(2.1f);
        Check("timed=false は手順を進めず、終わりだけ来る", steps == 0 && fin2);
        var locked = new ActionDef("x", 1f, false);
        var r2 = new ActionRunner(); r2.Begin(locked, 0f);
        Check("中断できない動作は止められない", !r2.Interrupt() && r2.Running);

        Object.DestroyImmediate(def); Object.DestroyImmediate(def2); Object.DestroyImmediate(ap);
        log.AppendLine(failed == 0 ? "全部 OK" : failed + " 件 失敗");
        System.IO.File.WriteAllText("Logs/WeaponStateVerify.txt", log.ToString(), Encoding.UTF8);
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
#endif
