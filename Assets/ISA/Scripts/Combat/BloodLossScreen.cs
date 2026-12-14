using UnityEngine;

/// <summary>
/// 失血の見え方(プレイヤーだけ。Health が付ける)。血液を 15% 失ったころから、視界の周りが暗くなり、
/// ショック・意識を失う手前ほど狭くなる。意識が無い間と死亡したあとは、画面が真っ暗になる
/// </summary>
[RequireComponent(typeof(Health))]
public class BloodLossScreen : MonoBehaviour
{
    [Tooltip("視界が暗くなり始める、血液の割合")]
    [Range(0.5f, 1f)] public float startRatio = 0.85f;
    [Tooltip("意識を失う手前の、周りの暗さ(0〜1)")]
    [Range(0f, 1f)] public float maxDarkness = 0.9f;

    private Health health;
    private float black;   // 真っ暗の度合い(なめらかに変える)
    private GUIStyle textStyle;

    void Awake() => health = GetComponent<Health>();

    void Update()
    {
        bool out_ = !health.IsAlive || health.IsUnconscious;
        black = Mathf.MoveTowards(black, out_ ? 1f : 0f, Time.deltaTime / (out_ ? 1.5f : 3f));
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        float dark = Mathf.InverseLerp(startRatio, health.Body.unconsciousRatio, health.Ratio) * maxDarkness;
        ScreenFx.Draw(Color.black, dark);
        if (black <= 0.005f) return;
        ScreenFx.Draw(Color.black, black, false);
        if (black < 0.95f) return;
        textStyle ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(Screen.height * 0.025f) };
        textStyle.normal.textColor = new Color(0.55f, 0.55f, 0.55f, 1f);
        GUI.Label(new Rect(0f, 0f, Screen.width, Screen.height), health.IsAlive ? "意識がない" : "死亡", textStyle);
    }
}
