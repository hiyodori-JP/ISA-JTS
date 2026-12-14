using UnityEngine;

/// <summary>
/// FpsPlayer の、診断ログと、スタミナの表示
/// </summary>
public partial class FpsPlayer
{
    // ---------------- 診断ログ(原因調査用。Editor.log に出る) ----------------
    private float nextDiagTime = 0.5f;
    private int diagCount;
    private PlayerState lastDiagStance = PlayerState.Stand;

    private void LogDiagnostics()
    {
        bool stanceChanged = stance != lastDiagStance;
        lastDiagStance = stance;
        if (!stanceChanged && (Time.timeSinceLevelLoad < nextDiagTime || diagCount >= 6)) return;
        if (!stanceChanged) { diagCount++; nextDiagTime = Time.timeSinceLevelLoad + 1.5f; }

        Transform cam = PlayerCamera != null ? PlayerCamera.transform : null;
        Transform holder = weapons != null ? weapons.weaponHolder : null;
        Transform wt = weapons != null ? weapons.WeaponTransform : null;
        Debug.Log(
            $"[FpsPlayer診断] t={Time.timeSinceLevelLoad:F1}s 姿勢={stance} 接地={IsGrounded} " +
            $"| Player pos={transform.position} scale={transform.lossyScale} " +
            $"| CC height={controller.height:F2} radius={controller.radius:F2} center={controller.center} " +
            $"| カメラ local={(cam != null ? cam.localPosition.ToString() : "なし")} world={(cam != null ? cam.position.ToString() : "なし")} " +
            $"| 目標高さ={currentCameraHeight:F2} headDip={head.pos.y:F2} " +
            $"| Swat local={(modelTransform != null ? modelTransform.localPosition.ToString() : "なし")} " +
            $"| 子の一覧={DescribeChildren()} " +
            $"| 体のモデル={DescribeBody()} " +
            $"| FOV={(PlayerCamera != null ? PlayerCamera.fieldOfView.ToString("F0") : "?")} ADS={IsAiming} " +
            $"| 画面に映るカメラ={DescribeCameras()} " +
            $"| 武器ホルダー world={(holder != null ? holder.position.ToString() : "なし")} 武器 world={(wt != null ? wt.position.ToString() : "なし")}");
    }

    /// <summary>Player の子(2階層まで)の名前と世界座標。MainCamera が本当にどこにあるかを確かめる</summary>
    private string DescribeChildren()
    {
        var sb = new System.Text.StringBuilder();
        foreach (Transform child in transform)
        {
            sb.Append($"[{child.name} y={child.position.y:F2} local={child.localPosition}");
            foreach (Transform grand in child)
                if (grand.GetComponent<Camera>() != null || grand.name.ToLowerInvariant().Contains("cam"))
                    sb.Append($" >{grand.name} y={grand.position.y:F2}");
            sb.Append("] ");
        }
        return sb.ToString();
    }

    /// <summary>体のモデル(Swat)の見た目の範囲を、世界座標のYで表す(足元 〜 頭のてっぺん)</summary>
    private string DescribeBody()
    {
        bool any = false;
        Bounds total = new Bounds();
        foreach (Renderer r in GetComponentsInChildren<Renderer>())
        {
            if (weapons != null && weapons.weaponHolder != null && r.transform.IsChildOf(weapons.weaponHolder)) continue;  // 武器は除く
            if (!any) { total = r.bounds; any = true; } else total.Encapsulate(r.bounds);
        }
        if (!any) return "(描画物なし)";
        string animInfo = targetAnimator != null
            ? $" Animator rootMotion={targetAnimator.applyRootMotion} animator.y={targetAnimator.transform.position.y:F2} lossyScale={targetAnimator.transform.lossyScale}"
            : "";
        return $"足元Y={total.min.y:F2} 頭Y={total.max.y:F2} 高さ={total.size.y:F2}m{animInfo}";
    }

    /// <summary>有効なカメラを全部列挙する(名前 / 深度 / 世界座標 / 出力先 / 上下の向き)</summary>
    private static string DescribeCameras()
    {
        var sb = new System.Text.StringBuilder();
        foreach (Camera c in Camera.allCameras)
        {
            string path = c.name;
            for (Transform t = c.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
            sb.Append($"[{path} depth={c.depth:F0} pos={c.transform.position} 上下={c.transform.eulerAngles.x:F0}° " +
                      $"出力={(c.targetTexture != null ? "RenderTexture" : "画面")}] ");
        }
        return sb.Length > 0 ? sb.ToString() : "(なし)";
    }

    // ============================================================
    // スタミナ表示
    // ============================================================
    private float barShown = 1f;      // 表示中の残量(なめらかに追従)
    private float barTrail = 1f;      // 減った分の残像(遅れて縮む)
    private float barAlpha = 0f;      // 満タンで何もしていないときは消える
    private GUIStyle barLabelStyle;

    private static void Fill(Rect r, Color c)
    {
        Color old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = old;
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;

        float dt = Time.unscaledDeltaTime;
        float ratio = StaminaRatio;
        float redRatio = staminaRedThreshold / Mathf.Max(maxStamina, 1f);

        // 増えるときは即座、減るときは本体がすぐ減り、残像が遅れて追いかける
        barShown = ratio < barShown ? ratio : Mathf.MoveTowards(barShown, ratio, 2.5f * dt);
        barTrail = barTrail < barShown ? barShown : Mathf.MoveTowards(barTrail, barShown, 0.35f * dt);

        bool active = ratio < 0.999f || isSprinting;
        barAlpha = Mathf.MoveTowards(barAlpha, active ? 1f : 0f, (active ? 6f : 1.2f) * dt);
        if (barAlpha <= 0.01f) return;

        const float w = 280f, h = 8f;
        float x = 28f, y = Screen.height - 46f;
        float a = barAlpha;

        // 色: ふだんは冷たい白、残りが少ないと橙→赤。赤い間はゆっくり点滅
        bool low = ratio <= redRatio;
        Color main = Color.Lerp(new Color(1f, 0.25f, 0.2f), new Color(0.85f, 0.95f, 1f), Mathf.Clamp01((ratio - redRatio * 0.5f) / Mathf.Max(0.5f - redRatio * 0.5f, 0.01f)));
        if (low) main = Color.Lerp(main, Color.white, 0.25f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 8f)));

        // 背景(外枠 + 暗い下地)
        Fill(new Rect(x - 2f, y - 2f, w + 4f, h + 4f), new Color(0f, 0f, 0f, 0.55f * a));
        Fill(new Rect(x - 2f, y - 2f, w + 4f, 1f), new Color(1f, 1f, 1f, 0.25f * a));
        Fill(new Rect(x - 2f, y + h + 1f, w + 4f, 1f), new Color(1f, 1f, 1f, 0.12f * a));

        // 減った分の残像 → 本体 → 上端のハイライト
        if (barTrail > barShown)
            Fill(new Rect(x, y, w * barTrail, h), new Color(1f, 0.7f, 0.3f, 0.55f * a));
        float fillW = w * Mathf.Clamp01(barShown);
        if (fillW >= 1f)
        {
            Fill(new Rect(x, y, fillW, h), new Color(main.r, main.g, main.b, 0.95f * a));
            Fill(new Rect(x, y, fillW, 2f), new Color(1f, 1f, 1f, 0.35f * a));
        }

        // 目盛り(25% / 50% / 75%)
        for (int i = 1; i <= 3; i++)
            Fill(new Rect(x + w * i * 0.25f - 0.5f, y, 1f, h), new Color(0f, 0f, 0f, 0.6f * a));

        // 小さなラベル
        if (barLabelStyle == null)
            barLabelStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold };
        barLabelStyle.normal.textColor = new Color(1f, 1f, 1f, 0.7f * a);
        GUI.Label(new Rect(x - 2f, y - 20f, w, 18f), "STAMINA", barLabelStyle);
    }
}
