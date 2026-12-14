#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// 調整用のデバッグ表示。F3(ゲームパッドは Select)で表示/非表示。
/// シーンに置かなくても、再生開始時に自動で作られる。
/// </summary>
public class DebugOverlay : MonoBehaviour
{
    public bool visible;

    private FpsPlayer player;
    private WeaponSystem weapons;
    private PipScope scope;
    private readonly StringBuilder sb = new StringBuilder(1024);
    private GUIStyle style;
    private float fps;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (FindFirstObjectByType<DebugOverlay>() != null) return;
        var go = new GameObject("DebugOverlay");
        DontDestroyOnLoad(go);
        go.AddComponent<DebugOverlay>();
    }

    void Update()
    {
        if (FpsInput.DebugTogglePressed) visible = !visible;
        if (FpsInput.DebugShotPressed) SaveScreenshot();
        fps = Mathf.Lerp(fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-5f), 0.1f);

        if (player == null) player = FindFirstObjectByType<FpsPlayer>();
        if (player != null)
        {
            if (weapons == null) weapons = player.GetComponent<WeaponSystem>();
            if (scope == null) scope = player.GetComponent<PipScope>();
        }
    }

    /// <summary>F4: 今の画面を プロジェクト直下の DebugShots フォルダ に保存する(調査用)</summary>
    private void SaveScreenshot()
    {
        string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "DebugShots");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"shot_{System.DateTime.Now:HHmmss}.png");
        ScreenCapture.CaptureScreenshot(path);
        Debug.Log($"[DebugOverlay] スクリーンショットを保存: {path}");
    }

    void OnGUI()
    {
        if (!visible) return;
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14, richText = true };
            style.normal.textColor = Color.white;
        }

        sb.Clear();
        sb.AppendLine($"<b>DEBUG</b>  (F3 で閉じる)   FPS {fps:F0}");

        if (player != null)
        {
            sb.AppendLine("<b>— プレイヤー —</b>");
            sb.AppendLine($"状態 {player.State}   接地 {player.IsGrounded}   ジャンプ中 {player.IsJumping}");
            sb.AppendLine($"カメラの高さ {player.CameraHeight:F2} m   体の高さ {player.BodyHeight:F2} m   プレイヤーのY {player.WorldY:F2} m");
            sb.AppendLine($"速度 {player.CurrentSpeed:F2} m/s   縦速度 {player.VerticalSpeed:F2}   坂 {player.SlopeAngle:F1}°");
            if (player.targetAnimator != null)
            {
                var anim = player.targetAnimator;
                var clips = anim.GetCurrentAnimatorClipInfo(0);
                string clipName = clips.Length > 0 ? clips[0].clip.name : "-";
                sb.AppendLine($"アニメーター Speed {player.AnimSpeed:F2}  MoveX {player.AnimMove.x:F2}  MoveZ {player.AnimMove.y:F2}   再生中 {clipName}{(anim.IsInTransition(0) ? "  (遷移中)" : "")}");
            }
            sb.AppendLine($"スタミナ {player.Stamina:F0}" + (weapons != null ? $"   疲労 {weapons.Fatigue:F2}   ブレ倍率 x{weapons.SwayFatigueScale:F2}   呼吸 x{weapons.BreathRateScale:F2}" : ""));
            sb.AppendLine($"ADS {player.IsAiming}   姿勢変更中 {player.IsChangingStance}   リーン {player.CurrentLean:F1}°   ジャンプ不可 {player.JumpLockRemaining:F2}s");
        }

        if (weapons != null && weapons.CurrentWeaponData != null)
        {
            sb.AppendLine("<b>— 武器 —</b>");
            sb.AppendLine($"{weapons.CurrentWeaponData.weaponName}   状態 {weapons.State}   モード {weapons.CurrentFireMode}");
            sb.AppendLine($"弾 {weapons.MagazineAmmo}{(weapons.HasChamberedRound ? "+1" : "")}   マガジン {weapons.MagazineCount}本   合計 {weapons.TotalAmmo}");
            var wd = weapons.CurrentWeaponData;
            sb.AppendLine($"照準の目印: {weapons.SightSource}" + (weapons.HasSight ? $"  位置 ({weapons.SightLocal.x:F3}, {weapons.SightLocal.y:F3}, {weapons.SightLocal.z:F3})" : "") +
                          $"   ADS の前後の位置 {weapons.AdsForwardOffset * 100f:F1}cm   ADS自動合わせ {(wd.autoAlignAds ? (weapons.HasSight ? "有効" : "オンだが目印なし(手動の位置を使用)") : "オフ")}   自動ゼロイン {(wd.autoZeroing ? $"有効(ADS基準・腰だめも同じ補正 {wd.zeroDistance:F0}m)" : "オフ")}");
            sb.AppendLine(weapons.DebugSightEyeDistance >= 0f
                ? $"頭の前後: 目から照準 {weapons.DebugEyeToSight * 100f:F1}cm → 照準器の距離 {weapons.DebugSightEyeDistance * 100f:F1}cm   頭を前へ {(weapons.DebugEyeToSight - weapons.DebugSightEyeDistance) * 100f:F1}cm"
                : $"頭の前後: 照準器(Is Optic / Is Iron)の目印ではないので動かない   目から照準 {weapons.DebugEyeToSight * 100f:F1}cm");
            sb.AppendLine($"連射数 {weapons.ShotCount}   ダッシュ後 {weapons.SprintToFireRemaining:F2}s");
        }

        if (scope != null && scope.IsActive)
        {
            Vector3 e = scope.EyeOffset;
            sb.AppendLine("<b>— スコープ —</b>");
            sb.AppendLine($"ターゲット距離 {scope.TargetDistance:F1} m");
            sb.AppendLine($"目のズレ 横 {e.x * 1000f:F1} mm / 縦 {e.y * 1000f:F1} mm   目とレンズ {e.z * 100f:F1} cm");
            sb.AppendLine($"レティクルのずれ ({scope.ReticleShift.x:F3}, {scope.ReticleShift.y:F3}) UV");
            sb.AppendLine($"傾き {scope.TiltDegrees:F1}°");
        }

        var content = new GUIContent(sb.ToString());
        Vector2 size = style.CalcSize(content);
        GUI.Box(new Rect(10, 10, size.x + 10, size.y + 6), content, style);
    }
}

#endif
