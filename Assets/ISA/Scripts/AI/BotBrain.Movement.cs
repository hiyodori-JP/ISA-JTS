using UnityEngine;
using UnityEngine.AI;

/// <summary>BotBrain の、向き・速さ・動きの情報・足音</summary>
public partial class BotBrain
{
    // ============================================================
    // 向き・速さ・動きの情報・足音
    // ============================================================
    /// <summary>いま進もうとしている向き(平面)。進む道が無ければ、ゼロ</summary>
    private Vector3 SteerDirection()
    {
        Vector3 d = agent.hasPath ? agent.steeringTarget - transform.position : agent.desiredVelocity;
        d.y = 0f;
        return d;
    }

    private void UpdateRotation()
    {
        Vector3 look = Vector3.zero;
        if (Current == State.Combat && perception.Target != null)
        {
            look = perception.TargetAimPoint - transform.position;   // 敵のほうを向く(動きながらでも)
            // 狙いは、ぴたりとは合わない。ゆっくりふらつく(下手なほど大きい)
            float tremor = fear != null ? fear.TremorMultiplier : 1f;   // 怖いと、手が震える
            float wander = (Mathf.PerlinNoise(Time.time * (0.8f + FearLevel * 3f), noiseSeed) - 0.5f) * 2f * aimWander * tremor / Skill;
            look = Quaternion.Euler(0f, wander, 0f) * look;
        }
        else if (Current == State.Treat)
        {
            return;   // 手当て中は、向きを変えない
        }
        else if (IsBlindFiring && perception.HasLastKnown)
        {
            look = perception.LastKnownPosition - transform.position;   // あてずっぽうに撃つ向き
        }
        else if (IsSuspicious)
        {
            look = perception.SuspectPosition - transform.position;   // 「何かいる」: そちらを、じっと見る
        }
        else if (lookAroundUntil > 0f)
        {
            // 見回す: ゆっくり左右へ振る
            float swing = Mathf.Sin((Time.time - stateEnter) * 1.5f) * 70f;
            look = Quaternion.Euler(0f, swing, 0f) * transform.forward;
        }
        else if (Current == State.Idle && !agent.hasPath && Time.time < glanceUntil)
        {
            look = Quaternion.Euler(0f, glanceYaw, 0f) * transform.forward;   // 立ち止まって、横を見る
        }
        else
        {
            look = SteerDirection();
        }
        look.y = 0f;
        if (look.sqrMagnitude < 0.0001f) return;
        Quaternion target = Quaternion.LookRotation(look);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, target, turnSpeed * Time.deltaTime);
    }

    private void SetStance(int stance)
    {
        if (stance == Stance) return;
        Stance = stance;
        stanceChangeUntil = Time.time + stanceChangeTime;
    }

    /// <summary>姿勢に合わせて、目と胸の高さを変える(低い姿勢では、見える高さも、狙われる点も低くなる。弾がかすめる頭の位置も低くなる)</summary>
    private void UpdateBodyHeight()
    {
        if (team == null) return;
        float eye = Stance == 2 ? 0.45f : Stance == 1 ? 1.1f : 1.6f;
        float aim = Stance == 2 ? 0.3f : Stance == 1 ? 0.8f : 1.2f;
        float k = 1f - Mathf.Exp(-6f * Time.deltaTime);   // 姿勢の変わる間、なめらかに
        team.eyeHeight = Mathf.Lerp(team.eyeHeight, eye, k);
        team.aimHeight = Mathf.Lerp(team.aimHeight, aim, k);
    }

    private bool LegBroken => health != null && (health.IsFractured(BodyRegion.LeftLeg) || health.IsFractured(BodyRegion.RightLeg));

    /// <summary>
    /// 基本の速さに、人間らしい補正を掛けて、エージェントの速さにする:
    /// 個性(足の速さ)、姿勢(しゃがみ・伏せは、その速さが上限)、構え中、横向き・後ろ向き、向きが進行方向と合っていない間(体を回してから歩く)、
    /// 脚の骨折(走れない・遅い)、大量出血(遅い)、ひるみ(ほとんど動けない)、姿勢を変えている間(動けない)
    /// </summary>
    private void ApplySpeed()
    {
        float speed = targetSpeed * speedScale;
        if (Stance == 1) speed = Mathf.Min(speed, crouchSpeed);
        else if (Stance == 2) speed = Mathf.Min(speed, proneSpeed);
        speed *= Mathf.Lerp(1f, adsMoveFactor, AdsBlend);

        Vector3 d = SteerDirection();
        if (d.sqrMagnitude > 0.01f)
        {
            Vector3 local = transform.InverseTransformDirection(d.normalized);
            speed *= Mathf.Lerp(1f, strafeFactor, Mathf.Abs(local.x));
            if (local.z < 0f) speed *= Mathf.Lerp(1f, backwardFactor, -local.z);
            // 戦闘以外では、進む向きへ体を向けてから歩く(向きが大きくずれているほど、ゆっくり)
            if (Current != State.Combat)
            {
                float angle = Vector3.Angle(transform.forward, d);
                speed *= Mathf.Lerp(0.2f, 1f, Mathf.InverseLerp(110f, 25f, angle));
            }
        }

        bool legBroken = LegBroken;
        if (legBroken) speed = Mathf.Min(speed, walkSpeed * 0.5f);              // 脚が折れていると、走れない・遅い
        if (health != null && health.IsCritical) speed *= 0.7f;                  // 血が足りないと、ふらつく
        if (IsFlinching) speed *= 0.3f;
        if (Current != State.Retreat) speed *= Mathf.Lerp(1f, 0.8f, FearLevel);   // 怖いと、足がすくんで、遅い(逃げるときは別)
        if (Time.time < stanceChangeUntil) speed = 0f;   // 姿勢を変えている間は、止まる

        agent.speed = speed;
        IsSprinting = !legBroken && Stance == 0 && AdsBlend < 0.1f && targetSpeed >= runSpeed - 0.01f && PlanarSpeed > walkSpeed * 1.2f;
        if (IsSprinting) lastSprintTime = Time.time;
    }

    private void UpdateMotionInfo()
    {
        Vector3 v = agent.velocity;
        v.y = 0f;
        PlanarSpeed = v.magnitude;
        LocalVelocity = transform.InverseTransformDirection(v);
    }

    private void EmitFootsteps()
    {
        if (PlanarSpeed < 0.5f || Time.time < nextStride) return;
        nextStride = Time.time + strideInterval / Mathf.Max(PlanarSpeed / walkSpeed, 0.5f);
        // プレイヤーと同じ: ダッシュ 2 倍、しゃがみ 0.6 倍、伏せ 0.3 倍
        float radius = footstepRadius * (IsSprinting ? 2f : Stance == 1 ? 0.6f : Stance == 2 ? 0.3f : 1f);
        SoundEvents.Emit(transform.position, radius, gameObject, SoundKind.Footstep);
    }
}
