using UnityEngine;
using UnityEngine.AI;

/// <summary>BotBrain の、判断(状態の切り替え・待機・調べる・探す・手当て)</summary>
public partial class BotBrain
{
    // ============================================================
    // 判断
    // ============================================================
    private void Think()
    {
        // 弾がかすめた: 身を低くして、撃ってきた方を警戒する
        float sup = suppression != null ? suppression.Level : 0f;
        if (sup > suppressedCrouchLevel && perception.Target == null) holdCrouch = true;   // 警戒する向きは、BotPerception が、かすめた弾から決める

        if (perception.Target != null) lastTarget = perception.Target;

        // ---- 恐怖 ----
        IsBlindFiring = false;
        bool scared = fear != null && fear.Scared;
        // 怖いと、敵が見えなくても、身を低くしている
        if (scared && Current != State.Retreat && Current != State.Treat && perception.Target == null) holdCrouch = true;
        // パニック: 度胸のあるボットを除いて、逃げる
        if (fear != null && fear.Panicked && Current != State.Retreat && Current != State.Treat
            && Skill < stubbornSkill && Time.time >= retreatReadyTime)
            Enter(State.Retreat);
        // 逃げている間は、敵が見えても、戦わない(落ち着くまで)
        if (Current == State.Retreat) { UpdateRetreat(); return; }

        // 手当て中: 敵が見えたら中断。終わったら、包帯を巻く
        if (Current == State.Treat)
        {
            if (perception.Target != null) { Enter(State.Combat); }
            else if (Time.time >= healUntil)
            {
                if (health != null && health.ApplyBandage()) bandages--;
                Enter(State.Idle);
            }
            else { targetSpeed = 0f; if (agent.hasPath) agent.ResetPath(); return; }
        }

        // 敵が見えれば、戦う。見えなくなったら、最後に見た場所を探す(倒した敵の場所へは、行かない)
        if (perception.Target != null)
        {
            if (Current != State.Combat) Enter(State.Combat);
        }
        else if (Current == State.Combat)
        {
            if (lastTarget != null && !lastTarget.IsActive)
            {
                perception.ForgetLastKnown();   // 倒した。周りを見回して、確かめる
                if (fear != null) fear.Relieve(0.2f);   // ほっとする
                Enter(State.Idle);
                lookAroundUntil = Time.time + lookAroundTime;
                if (agent.hasPath) agent.ResetPath();
            }
            else if (perception.HasLastKnown) Enter(State.Search);
            else Enter(State.Idle);
        }
        else if (perception.HasHeard && scared && (Current == State.Idle || Current == State.Investigate))
        {
            perception.ClearHeard();   // 怖くて、音のしたほうへは、近づけない(その場で、身を低くしている)
        }
        else if (perception.HasHeard && (Current == State.Idle || Current == State.Investigate))
        {
            // 新しく聞こえた音へ向かう(調べている最中でも、音が変われば向きを変える)
            Enter(State.Investigate);
            perception.ClearHeard();
            GoTo(perception.HeardPosition, walkSpeed);
        }
        else if (CanStartTreating()) Enter(State.Treat);

        switch (Current)
        {
            case State.Idle: UpdateIdle(); break;
            case State.Investigate: UpdateInvestigate(); break;
            case State.Combat: UpdateCombat(); break;
            case State.Search: UpdateSearch(); break;
        }

        // 「何かいる」(まだ敵と確信していない): 立ち止まって、そちらを見る。確信したら、戦闘になる
        IsSuspicious = perception.Target == null && perception.HasSuspect
                       && (Current == State.Idle || Current == State.Investigate || Current == State.Search);
        if (IsSuspicious)
        {
            targetSpeed = 0f;
            if (agent.hasPath) agent.ResetPath();
            if (fear != null && fear.Nervous) holdCrouch = true;
        }

        // 敵がいなくて、弾が少なければ、リロードする
        if (perception.Target == null && weapon.weapon != null && !weapon.IsReloading
            && weapon.AmmoInMagazine < weapon.MagazineSize * reloadBelow)
            weapon.Reload();
    }

    /// <summary>出血していて、しばらく敵が見えず、包帯があれば、手当てを始める</summary>
    private bool CanStartTreating()
    {
        if (health == null || bandages <= 0) return false;
        if (Current != State.Idle && Current != State.Investigate && Current != State.Search) return false;
        if (perception.TimeSinceSeen < treatAfterUnseen) return false;
        if (suppression != null && suppression.Level > 0.2f) return false;   // 撃たれている最中は、巻かない
        return health.IsBleedingExternally && health.WorstBandageRegion() != null;
    }

    private void Enter(State s)
    {
        Current = s;
        stateEnter = Time.time;
        lookAroundUntil = -1f;
        if (s == State.Combat)
        {
            burstLeft = 0;
            nextStrafe = Time.time + Random.Range(strafeInterval.x, strafeInterval.y);
            // 敵を見つけた瞬間、怖いと、すくんで、動けず撃てない時間がある(怖いほど長い)
            freezeUntil = fear != null && fear.Nervous ? Time.time + Random.Range(0.1f, 0.6f) * fear.Level * 2f / Skill : 0f;
        }
        if (s == State.Search)
        {
            // 怖いときは、見失った場所へ行かない(その場で、あてずっぽうに撃つ)
            if (perception.HasLastKnown && !(fear != null && fear.Scared)) GoTo(perception.PredictedPosition, runSpeed);   // 敵の進んだ先を予想して向かう
            else if (agent.hasPath) agent.ResetPath();
        }
        if (s == State.Retreat) BeginRetreat();
        if (s == State.Treat) { healUntil = Time.time + bandageTime; if (agent.hasPath) agent.ResetPath(); }
        if (s != State.Combat) aimSettle = 0f;
    }

    private void UpdateIdle()
    {
        targetSpeed = walkSpeed;
        // 倒した敵のあとなど: 立ち止まって、見回す
        if (lookAroundUntil > 0f)
        {
            if (Time.time < lookAroundUntil) return;
            lookAroundUntil = -1f;
        }
        if (agent.hasPath && agent.remainingDistance > arriveDistance) return;

        // 止まっているとき、ときどき、あたりを見る
        if (Time.time >= nextGlance)
        {
            nextGlance = Time.time + Random.Range(glanceInterval.x, glanceInterval.y);
            glanceUntil = Time.time + Random.Range(1f, 2.2f);
            glanceYaw = Random.Range(40f, 100f) * (Random.value < 0.5f ? -1f : 1f);
        }
        if (patrolRadius <= 0f) return;
        if (Time.time < nextPatrolTime || Time.time < glanceUntil) return;
        nextPatrolTime = Time.time + Random.Range(patrolWait.x, patrolWait.y);
        Vector3 p = home + Random.insideUnitSphere * patrolRadius;
        if (NavMesh.SamplePosition(p, out NavMeshHit hit, 6f, NavMesh.AllAreas)) agent.SetDestination(hit.position);
    }

    private void UpdateInvestigate()
    {
        Cautious();
        if (!Arrived()) return;
        // 着いた。あたりを見回して、何もなければ、持ち場へ戻る
        if (lookAroundUntil < 0f) lookAroundUntil = Time.time + lookAroundTime;
        else if (Time.time >= lookAroundUntil) { Enter(State.Idle); }
    }

    private void UpdateSearch()
    {
        if (Time.time - stateEnter > searchTime) { Enter(State.Idle); return; }
        if (TryBlindFire()) return;
        Cautious();
        if (!Arrived()) return;
        if (lookAroundUntil < 0f) lookAroundUntil = Time.time + lookAroundTime;
        else if (Time.time >= lookAroundUntil) Enter(State.Idle);
    }
}
