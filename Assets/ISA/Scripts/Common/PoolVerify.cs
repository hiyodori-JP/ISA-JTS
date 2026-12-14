#if UNITY_EDITOR   // 調査用。エディタだけで使う(ビルドには入れない)
using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;
using Unity.Profiling;
using UnityEngine;

/// <summary>
/// 使い回し(Pool)の確かめ(調査用)。エディタのメニュー Tools / Pool の検証 で、TestMap を開いて再生し、自動で撃って確かめる
/// (Temp/PoolVerify.flag がある再生だけ動く)。下を向いて 400 発撃ち、出ている弾痕・薬莢の数が上限を超えないか、
/// 弾がしまわれるか、撃っている間のゴミ(GC のメモリ)を、Logs/PoolVerify.txt に書く
/// </summary>
public class PoolVerify : MonoBehaviour
{
    public const string FlagPath = "Temp/PoolVerify.flag";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (!File.Exists(FlagPath)) return;
        File.Delete(FlagPath);
        new GameObject("PoolVerify").AddComponent<PoolVerify>();
    }

    void Start() => StartCoroutine(Run());

    private IEnumerator Run()
    {
        var log = new StringBuilder();
        yield return new WaitForSeconds(3f);   // 読み込みが落ち着くまで
        WeaponSystem ws = FindAnyObjectByType<WeaponSystem>();
        FpsPlayer player = FindAnyObjectByType<FpsPlayer>();
        if (ws == null || player == null) { Finish("[PoolVerify] WeaponSystem / FpsPlayer が無い"); yield break; }

        // 下を向く(弾が近くの地面に当たって、弾痕が出るように)
        FieldInfo vr = typeof(FpsPlayer).GetField("verticalRotation", BindingFlags.NonPublic | BindingFlags.Instance);
        MethodInfo shoot = typeof(WeaponSystem).GetMethod("Shoot", BindingFlags.NonPublic | BindingFlags.Instance);
        var gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
        // 撃たない間のゴミ(ゲーム全体のふだんの分)を、先に測る
        long idleTotal = 0;
        int idleFrames = 0;
        for (int i = 0; i < 120; i++)
        {
            vr?.SetValue(player, 50f);
            yield return null;
            idleTotal += gc.LastValue;
            idleFrames++;
        }
        long gcTotal = 0;
        int frames = 0, maxHoles = 0, maxShells = 0, maxBullets = 0;
        int shots = 400;
        for (int i = 0; i < shots; i++)
        {
            vr?.SetValue(player, 50f);
            ws.DebugEnsureChambered();   // 弾切れにならないように(薬室に 1 発あるとみなす)
            shoot.Invoke(ws, null);
            yield return null;
            frames++;
            gcTotal += gc.LastValue;
            if (i % 25 != 24) continue;   // 数えるのは、ときどきだけ(数える処理のゴミを、測る量に入れないように、次のフレームで測る)
            Count(out int holes, out int shells, out int bullets);
            maxHoles = Mathf.Max(maxHoles, holes);
            maxShells = Mathf.Max(maxShells, shells);
            maxBullets = Mathf.Max(maxBullets, bullets);
        }
        yield return new WaitForSeconds(3f);   // 弾が飛び終わって、しまわれるまで
        Count(out int holesAfter, out int shellsAfter, out int bulletsAfter);
        Transform root = GameObject.Find("Pool")?.transform;
        int total = root != null ? root.childCount : 0;

        WeaponDef d = ws.CurrentWeaponData;
        Projectile proj = d.bulletPrefab != null ? d.bulletPrefab.GetComponent<Projectile>() : null;
        log.AppendLine($"[PoolVerify] {shots} 発、{frames} フレーム");
        log.AppendLine($"弾痕: 出ている数の最大 {maxHoles}(上限 {(proj != null ? proj.bulletHoleMaxCount : 0)})、終わったあと {holesAfter}");
        log.AppendLine($"薬莢: 出ている数の最大 {maxShells}(上限 {d.shellMaxCount})、終わったあと {shellsAfter}");
        log.AppendLine($"弾: 飛んでいる数の最大 {maxBullets}、終わったあと {bulletsAfter}(Bullet Life Time {d.bulletLifeTime} 秒)");
        log.AppendLine($"プールの中の物の数(しまってある物も含む): {total}");
        log.AppendLine($"ゴミ(GC のメモリ)の平均: 撃たない間 {(idleFrames > 0 ? idleTotal / idleFrames : 0)} バイト/フレーム、撃っている間 {(frames > 0 ? gcTotal / frames : 0)} バイト/フレーム(数えたフレームも含む)");
        gc.Dispose();

        // 跳弾: 少しだけ下を向いて(地面に浅い角度で当たるように)撃ち、跳ねた弾の数と、跳ねたあとの向きを調べる
        FieldInfo ric = typeof(Projectile).GetField("ricochets", BindingFlags.NonPublic | BindingFlags.Instance);
        var seen = new System.Collections.Generic.HashSet<Projectile>();
        int ricocheted = 0, upward = 0, fired = 60;
        float minUp = 90f, maxUp = -90f;
        for (int i = 0; i < fired; i++)
        {
            vr?.SetValue(player, 4f);
            ws.DebugEnsureChambered();
            shoot.Invoke(ws, null);
            for (int f = 0; f < 3; f++)
            {
                yield return new WaitForFixedUpdate();
                foreach (Projectile p in FindObjectsByType<Projectile>(FindObjectsSortMode.None))
                {
                    if (seen.Contains(p) || (int)ric.GetValue(p) == 0) continue;
                    seen.Add(p);
                    ricocheted++;
                    Vector3 v = p.Velocity;
                    float up = Mathf.Asin(Mathf.Clamp(v.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
                    if (up > 0f) upward++;
                    minUp = Mathf.Min(minUp, up);
                    maxUp = Mathf.Max(maxUp, up);
                }
            }
            if (i == 30) ScreenCapture.CaptureScreenshot(Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs", "TracerVerify.png"));
        }
        yield return new WaitForSeconds(2f);

        // リロードの中断と再開 / アタッチメントの付け外し(動作)の確かめ
        MethodInfo startReload = typeof(WeaponSystem).GetMethod("StartReload", BindingFlags.NonPublic | BindingFlags.Instance);
        for (int i = 0; i < 40 && ws.State != WeaponSystem.WeaponState.Idle; i++) yield return new WaitForSeconds(0.25f);
        ws.DebugEnsureChambered();
        int totalBefore = ws.TotalAmmo;
        startReload.Invoke(ws, null);
        bool started = ws.State == WeaponSystem.WeaponState.Reloading;
        yield return new WaitForSeconds(Mathf.Max(ws.CurrentWeaponData.reloadWithChamberTime * 0.4f, 0.5f));   // マガジンを抜いたあと、差す前
        bool outNow = !ws.MagazineInserted;
        bool interrupted = ws.InterruptAction();
        bool idleAfter = ws.State == WeaponSystem.WeaponState.Idle;
        bool stillOut = !ws.MagazineInserted;
        startReload.Invoke(ws, null);   // 続きから
        bool resumed = ws.State == WeaponSystem.WeaponState.Reloading;
        for (int i = 0; i < 40 && ws.State != WeaponSystem.WeaponState.Idle; i++) yield return new WaitForSeconds(0.25f);
        log.AppendLine($"リロード: 始まった {started}、途中でマガジンが抜けた {outNow}、中断できた {interrupted}、中断後 Idle {idleAfter}、抜けたまま {stillOut}、続きから再開 {resumed}、終わったあとマガジン {ws.MagazineInserted}・薬室 {ws.HasChamberedRound}、弾の合計 {totalBefore} → {ws.TotalAmmo}");

        AttachmentDef acog = UnityEditor.AssetDatabase.LoadAssetAtPath<AttachmentDef>("Assets/ISA/Data/Attachments/Optic/ACOG_M150.asset");
        if (acog != null && ws.CurrentSlotAvailable(acog.slot))
        {
            ws.Inventory.Add(acog);
            AttachmentDef before = ws.GetAttachment(acog.slot);
            int versionBefore = ws.AttachmentVersion;
            bool begun = ws.SetAttachment(acog.slot, acog);
            bool attaching = ws.State == WeaponSystem.WeaponState.Attaching;
            yield return new WaitForSeconds(acog.attachTime * 0.3f);   // 付ける手順(60%)の前
            ws.InterruptAction();
            bool unchanged = ws.GetAttachment(acog.slot) == before && ws.Inventory.Count(acog) >= 1 && ws.AttachmentVersion == versionBefore;
            ws.SetAttachment(acog.slot, acog);
            for (int i = 0; i < 40 && ws.State != WeaponSystem.WeaponState.Idle; i++) yield return new WaitForSeconds(0.25f);
            bool attached = ws.GetAttachment(acog.slot) == acog && ws.AttachmentVersion == versionBefore + 1;
            log.AppendLine($"アタッチ: 動作が始まった {begun && attaching}、手順の前に中断すると何も変わらない {unchanged}、最後まで待つと付く {attached}(Idle {ws.State == WeaponSystem.WeaponState.Idle})");
            ws.SetAttachment(acog.slot, before);   // 元に戻す
            for (int i = 0; i < 40 && ws.State != WeaponSystem.WeaponState.Idle; i++) yield return new WaitForSeconds(0.25f);
            log.AppendLine($"アタッチ: 元に戻した {ws.GetAttachment(acog.slot) == before}");
        }
        else log.AppendLine("アタッチ: ACOG_M150 が無い、または今の銃の上レールに付けられないので、確かめなかった");

        log.AppendLine($"跳弾: 下へ 4 度で {fired} 発 → 跳ねた弾 {ricocheted} 発(跳ねたあと上向き {upward} 発、向き {minUp:F1}〜{maxUp:F1} 度)");
        Finish(log.ToString());
    }

    private static void Count(out int holes, out int shells, out int bullets)
    {
        holes = shells = bullets = 0;
        foreach (PooledObject po in FindObjectsByType<PooledObject>(FindObjectsSortMode.None))
        {
            if (!po.gameObject.activeInHierarchy) continue;
            if (po.GetComponent<Projectile>() != null) bullets++;
            else if (po.GetComponent<ShellCasing>() != null) shells++;
            else if (po.name.Contains("Hole")) holes++;
        }
    }

    private void Finish(string report)
    {
        Debug.Log(report);
        string dir = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "PoolVerify.txt"), report, Encoding.UTF8);
#if UNITY_EDITOR
        if (System.Environment.CommandLine.Contains("PoolVerifyLauncher.Run")) StartCoroutine(ExitSoon());
#endif
    }

#if UNITY_EDITOR
    private IEnumerator ExitSoon()
    {
        yield return new WaitForSecondsRealtime(1f);
        UnityEditor.EditorApplication.isPlaying = false;
        UnityEditor.EditorApplication.delayCall += () => UnityEditor.EditorApplication.Exit(0);
    }
#endif
}

#endif
