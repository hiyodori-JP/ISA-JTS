using UnityEngine;

/// <summary>
/// 銃の『体』の動き 1 本ぶん(位置 m と回転 度)。バネと重さで動く、物理の考え方で作る。
///  - Kick: 蹴り(力積)を 1 回与える。『どこまで動くか(ピーク)』で指定する
///  - Step: 何もしなければ、バネで 0 へ戻る(行き過ぎて、揺れて落ち着く)
///  - Chase: 目標の姿勢を、バネで追う(目標が 0 になれば、揺れながら戻る)
/// 反動・着地・揺れは、すべてこの部品の組み合わせ。
/// </summary>
public struct MotionChannel
{
    public Vector3 pos, posVel;   // 位置(m)と速度
    public Vector3 rot, rotVel;   // 回転(度)と速度

    public void Clear() { pos = posVel = rot = rotVel = Vector3.zero; }

    /// <summary>
    /// 蹴りを与える。peakPos / peakRot は、このバネ(frequency, damping)で、1 回の蹴りが、最大でどれだけ動くか。
    /// 蹴りの速さは、ピークから逆算する(減衰振動の、最初の山の高さの式)
    /// </summary>
    /// <param name="attack">立ち上がりの鋭さ(0〜1)。0 = 全部を速さで与える(跳ね上がるまで少しかかる)。大きいほど、ピークの一部を、その瞬間の変位として与える(すぐ跳ねる)。1 = 一瞬で跳ねる</param>
    public void Kick(Vector3 peakPos, Vector3 peakRot, float frequency, float damping, float attack = 0f)
    {
        attack = Mathf.Clamp01(attack);
        pos += peakPos * attack;
        rot += peakRot * attack;
        peakPos *= 1f - attack;
        peakRot *= 1f - attack;
        float omega = 2f * Mathf.PI * Mathf.Max(frequency, 0.01f);
        float velocityPerPeak = omega / PeakFactor(damping);
        posVel += peakPos * velocityPerPeak;
        rotVel += peakRot * velocityPerPeak;
    }

    /// <summary>蹴りの速さ v に対する、最初の山の高さ = v / ω × この値(減衰比 ζ から)</summary>
    public static float PeakFactor(float damping)
    {
        float z = Mathf.Max(damping, 0.01f);
        if (z >= 1f) return 0.3679f;   // 1/e(行き過ぎなしのときの、山の高さ)
        float s = Mathf.Sqrt(1f - z * z);
        return Mathf.Exp(-z / s * Mathf.Atan(s / z));
    }

    public void Step(float frequency, float damping, float dt)
    {
        Spring.Step(ref pos, ref posVel, frequency, damping, dt);
        Spring.Step(ref rot, ref rotVel, frequency, damping, dt);
    }

    /// <summary>目標(位置・回転)をバネで追う。目標との差が、バネで 0 へ引かれる</summary>
    public void Chase(Vector3 targetPos, Vector3 targetRot, float frequency, float damping, float dt)
    {
        Vector3 pe = pos - targetPos, re = rot - targetRot;
        Spring.Step(ref pe, ref posVel, frequency, damping, dt);
        Spring.Step(ref re, ref rotVel, frequency, damping, dt);
        pos = targetPos + pe;
        rot = targetRot + re;
    }

    public void Limit(float maxPos, float maxRot)
    {
        pos = Vector3.ClampMagnitude(pos, maxPos);
        rot = Vector3.ClampMagnitude(rot, maxRot);
    }
}
