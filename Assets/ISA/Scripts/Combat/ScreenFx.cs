using UnityEngine;

/// <summary>画面全体にかける、簡単な色の演出(周辺が濃い円形のぼかし、または、全面の色)。被弾・サプレッションの演出が使う。</summary>
public static class ScreenFx
{
    private static Texture2D vignette;

    /// <summary>中心が透明で、周辺ほど濃い画像(白。色は、描くときに掛ける)</summary>
    public static Texture2D Vignette
    {
        get
        {
            if (vignette == null) Create();
            return vignette;
        }
    }

    private static void Create()
    {
        const int n = 128;
        vignette = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f;
                float dy = (y + 0.5f) / n * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);          // 中心 0、四隅 約 1.41
                float a = Mathf.SmoothStep(0.3f, 1.25f, d);       // 中心の近くは、透明のまま
                vignette.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }
        vignette.Apply();
    }

    /// <summary>画面全体に、色を重ねる。alpha が 0 に近ければ、何もしない。</summary>
    public static void Draw(Color color, float alpha, bool vignetteShape = true)
    {
        if (alpha <= 0.005f) return;
        GUI.color = new Color(color.r, color.g, color.b, Mathf.Clamp01(alpha));
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), vignetteShape ? Vignette : Texture2D.whiteTexture, ScaleMode.StretchToFill);
        GUI.color = Color.white;
    }
}
