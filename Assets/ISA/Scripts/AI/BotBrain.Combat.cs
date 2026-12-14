using UnityEngine;
using UnityEngine.AI;

/// <summary>BotBrain の、戦闘(撃つ・動く・姿勢)と、恐怖による行動(あてずっぽうの射撃・逃げる)</summary>
public partial class BotBrain
{
    // ============================================================
    // 恐怖による行動: あてずっぽうの射撃 / 逃げる
    // ============================================================
    /// <summary>
    /// 怖くて、敵が見えない(見失った)とき、最後に見た場所へ、身を低くして、あてずっぽうに撃つ。
    /// 狙いは大きくばらつき、弾を無駄に使う。撃っている間は、その場から動かない。撃ったら true
    /// </summary>
    private bool TryBlindFire()
    {
        if (fear == null || !fear.Scared || weapon.weapon == null || !weapon.HasAmmo) return false;
        if (!perception.HasLastKnown || perception.TimeSinceSeen > blindFireWindow) return false;

        holdCrouch = true;
        targetSpeed = 0f;
        if (agent.hasPath) agent.ResetPath();
        IsBlindFiring = true;

        Vector3 aim = perception.LastKnownPosition + Vector3.up * 1.1f;
        Vector3 flat = Vector3.ProjectOnPlane(aim - transform.position, Vector3.up);
        if (Vector3.Angle(transform.forward, flat) > fireAngle * 2f) return true;   // まだ、そちらを向いていない
        if (Time.time < stanceChangeUntil || IsFlinching) return true;

        if (burstLeft <= 0)
        {
            if (Time.time < burstResumeTime) return true;
            burstLeft = Random.Range(burstSize.x, burstSize.y + 1) + Mathf.RoundToInt(fear.Level * 4f);   // 怖いほど、長く撃つ
        }
        if (!weapon.CanFire) return true;

        float spread = spreadUnsettled * blindFireSpread * fear.SpreadMultiplier / Skill;
        if (weapon.Fire(aim, spread))
        {
            burstLeft--;
            if (burstLeft <= 0) burstResumeTime = Time.time + Random.Range(burstPause.x, burstPause.y) * 0.5f;
        }
        return true;
    }

    /// <summary>逃げる向きと場所を決める: 脅威(敵・音・かすめた弾の来た向き)と反対へ、retreatDistance だけ</summary>
    private void BeginRetreat()
    {
        Vector3 threat;
        if (perception.Target != null) threat = perception.Target.transform.position;
        else if (perception.HasLastKnown) threat = perception.LastKnownPosition;
        else if (perception.HasHeard) threat = perception.HeardPosition;
        else threat = transform.position + transform.forward * 10f;

        Vector3 away = transform.position - threat;
        away.y = 0f;
        away = away.sqrMagnitude < 1f ? -transform.forward : away.normalized;

        Vector3 dest = transform.position;
        for (float d = retreatDistance; d >= 6f; d *= 0.6f)   // 行けるところまで、距離を縮めて探す
        {
            if (NavMesh.SamplePosition(transform.position + away * d, out NavMeshHit hit, 6f, NavMesh.AllAreas)) { dest = hit.position; break; }
        }
        if (Stance != 0 && Time.time >= stanceChangeUntil) SetStance(0);   // 走って逃げる
        GoTo(dest, runSpeed);
    }

    private void UpdateRetreat()
    {
        bool calm = fear == null || fear.Level < fear.scaredAt;
        if (Arrived())
        {
            holdCrouch = true;   // 着いたら、身を低くして、落ち着くまで待つ
            targetSpeed = 0f;
            if (calm) { retreatReadyTime = Time.time + retreatCooldown; Enter(State.Idle); }
        }
        else targetSpeed = runSpeed;
        if (Time.time - stateEnter > 30f) { retreatReadyTime = Time.time + retreatCooldown; Enter(State.Idle); }   // 長すぎたら、あきらめる
    }

    /// <summary>目的地に近づいたら、しゃがんで慎重に進む(足音も小さくなる)。着いて、見回している間も、しゃがんだまま</summary>
    private void Cautious()
    {
        if (lookAroundUntil > 0f) { holdCrouch = true; return; }
        if (!agent.hasPath || agent.pathPending) return;
        float limit = Stance == 1 ? cautiousRange + 8f : cautiousRange;   // 行ったり来たりしないように、余裕をもたせる
        if (agent.remainingDistance < limit) holdCrouch = true;
    }

    private void UpdateCombat()
    {
        Team target = perception.Target;
        if (target == null) return;
        Vector3 toTarget = target.transform.position - transform.position;
        float dist = new Vector2(toTarget.x, toTarget.z).magnitude;
        float sup = suppression != null ? suppression.Level : 0f;
        float F = FearLevel;
        bool scared = fear != null && fear.Scared;

        // 敵を見つけた直後、怖くてすくんでいる間は、動けず、撃てない
        if (Time.time < freezeUntil) { targetSpeed = 0f; if (agent.hasPath) agent.ResetPath(); return; }

        // 距離に応じて、動く: 遠い → 走って近づく。範囲の中 → 止まって、ときどき横へ。近い → 止まる
        bool pinned = sup > 0.5f || scared;   // 激しく撃たれている・怖いときは、頭を上げて走って近づかない(釘付け)
        if (dist > maxEngageRange && !pinned)
        {
            if (Stance != 0 && Time.time >= stanceChangeUntil) SetStance(0);   // 近づくときは、立って走る
            GoTo(target.transform.position, runSpeed);
        }
        else
        {
            // 姿勢: 遠い敵には、しゃがむ・伏せる。撃たれた直後・弾がかすめているときは、しゃがむ。近ければ、立つ
            int desired = dist >= proneMinRange ? 2 : dist >= crouchMinRange ? 1 : 0;
            if (Time.time - lastHitTime < hitCrouchTime || sup > suppressedCrouchLevel) desired = Mathf.Max(desired, 1);
            // 怖いほど、身を低くする(とても怖いと、伏せて、頭を出さない)
            if (F >= 0.5f) desired = Mathf.Max(desired, 1);
            if (F >= 0.8f && dist > 20f) desired = 2;
            if (desired != Stance && Time.time >= stanceChangeUntil) SetStance(desired);

            // 怖いボットは、横へ動かない(その場で、すくんで撃つ)
            if (!scared && dist >= minEngageRange && strafeInterval.y > 0f && Time.time >= nextStrafe)
            {
                nextStrafe = Time.time + Random.Range(strafeInterval.x, strafeInterval.y);
                Vector3 side = Vector3.Cross(toTarget.normalized, Vector3.up) * (Random.value < 0.5f ? -1f : 1f);
                Vector3 p = transform.position + side * strafeDistance;
                if (NavMesh.SamplePosition(p, out NavMeshHit hit, 2f, NavMesh.AllAreas)) { targetSpeed = walkSpeed; agent.SetDestination(hit.position); }
            }
            else if (agent.hasPath && agent.remainingDistance <= arriveDistance) agent.ResetPath();
        }

        // 狙いは、見えている間に、だんだん定まる(怖いと、定まるのが遅い)
        aimSettle = Mathf.Clamp01(aimSettle + Time.deltaTime / Mathf.Max(aimSettleTime, 0.01f) / (1f + F * 1.5f));

        // 遠い敵には、銃を構える(ADS)。構え終わるまで撃たない。構えている間は、ゆっくりしか動けない。怖いと、構えずに、腰だめで撃つ
        bool wantAds = weapon.weapon != null && dist >= adsMinRange && !weapon.IsReloading && !scared;
        float adsTime = weapon.weapon != null ? Mathf.Max(weapon.weapon.adsInTime, 0.02f) : 0.2f;
        AdsBlend = Mathf.MoveTowards(AdsBlend, wantAds ? 1f : 0f, Time.deltaTime / adsTime);

        if (weapon.weapon == null) return;
        if (!weapon.HasAmmo && !weapon.IsReloading) { weapon.Reload(); return; }   // 弾切れ: リロード(予備が無ければ撃てないまま)

        // 敵のほうへ向いていて、撃てるなら、連射する
        Vector3 aimPoint = LeadPoint(target, dist);
        Vector3 flat = Vector3.ProjectOnPlane(aimPoint - transform.position, Vector3.up);
        float aimError = Vector3.Angle(transform.forward, flat);
        if (aimError > fireAngle * (1f + F * 2f)) return;   // 怖いと、狙いが合う前に、引き金を引く
        if (wantAds && AdsBlend < 0.9f) return;   // 構え終わるまで撃たない
        // 射撃の判断: 落ち着いているボットは、遠い敵には、狙いが定まるまで撃たない。怖いボットは、すぐ撃つ(弾を無駄にする)
        if (F < 0.3f && dist > 25f && aimSettle < holdFireUntilSettled) return;
        if (Time.time < stanceChangeUntil) return;   // 姿勢を変えている間は撃てない(プレイヤーと同じ)
        if (IsFlinching) return;                     // ひるんでいる間は撃てない
        if (Time.time - lastSprintTime < weapon.weapon.sprintToFireDelay) return;   // ダッシュのすぐあとは、構え直すまで撃てない

        if (burstLeft <= 0)
        {
            if (Time.time < burstResumeTime) return;
            // 連射の長さ: 怖いほど、ばらまくように、長く撃つ
            burstLeft = Mathf.RoundToInt(Random.Range(burstSize.x, burstSize.y + 1) * (1f + F * 1.5f));
        }
        if (!weapon.CanFire) return;

        // ばらつき: 狙いが定まるほど小さい。走る・弾がかすめる・個性(下手)・恐怖で大きい。構えれば小さい
        float spread = Mathf.Lerp(spreadUnsettled, spreadSettled, aimSettle) * (1f + PlanarSpeed * spreadPerSpeed)
                       * Mathf.Lerp(1f, adsSpreadMultiplier, AdsBlend) * (1f + sup * 1.5f) * (fear != null ? fear.SpreadMultiplier : 1f) / Skill;
        if (weapon.Fire(aimPoint, spread))
        {
            burstLeft--;
            // 連射のあいだの休み: 怖いほど、短い(落ち着いて、間を置けない)
            if (burstLeft <= 0) burstResumeTime = Time.time + Random.Range(burstPause.x, burstPause.y) * Mathf.Lerp(1f, 0.4f, F);
        }
    }

    /// <summary>動く敵の、弾が届くころの位置(先読み)</summary>
    private Vector3 LeadPoint(Team target, float distance)
    {
        Vector3 p = perception.TargetAimPoint;   // 見えている体の点(胸が隠れていれば、腰・頭・脚)
        if (weapon.weapon != null && leadFactor > 0f)
        {
            float t = distance / Mathf.Max(weapon.weapon.AverageBulletSpeed(Mathf.Max(distance, 1f)), 1f);
            p += perception.TargetVelocity * (t * leadFactor * (1f - FearLevel * 0.6f));   // 怖いと、先を読めない
        }
        return p;
    }

    private bool Arrived()
    {
        return !agent.pathPending && (!agent.hasPath || agent.remainingDistance <= arriveDistance);
    }

    private void GoTo(Vector3 position, float speed)
    {
        targetSpeed = speed;
        if (NavMesh.SamplePosition(position, out NavMeshHit hit, 8f, NavMesh.AllAreas)) agent.SetDestination(hit.position);
    }
}
