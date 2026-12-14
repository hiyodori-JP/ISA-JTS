using UnityEngine;

/// <summary>
/// 減衰するバネ(重りがバネで 0 に引き戻される)。
///  - frequency: 揺れの速さ(Hz)。大きいほど速く戻る
///  - damping:   減衰比。1 で行き過ぎなし、1 より小さいほど行き過ぎて揺れが残る
/// 1 フレームを細かく分けて計算するので、フレームレートが変わっても動きが変わらない。
/// </summary>
public static class Spring
{
    private const float MaxStep = 1f / 240f;

    public static void Step(ref float x, ref float v, float frequency, float damping, float dt)
    {
        if (dt <= 0f) return;
        float omega = 2f * Mathf.PI * Mathf.Max(frequency, 0.01f);
        float k = omega * omega;                 // 硬さ
        float c = 2f * Mathf.Max(damping, 0f) * omega;   // 減衰

        int steps = Mathf.Clamp(Mathf.CeilToInt(dt / MaxStep), 1, 32);
        float h = dt / steps;
        for (int i = 0; i < steps; i++)
        {
            v += (-k * x - c * v) * h;   // 半陰的オイラー法(速度を先に更新すると安定する)
            x += v * h;
        }
    }

    public static void Step(ref Vector3 x, ref Vector3 v, float frequency, float damping, float dt)
    {
        Step(ref x.x, ref v.x, frequency, damping, dt);
        Step(ref x.y, ref v.y, frequency, damping, dt);
        Step(ref x.z, ref v.z, frequency, damping, dt);
    }
}
