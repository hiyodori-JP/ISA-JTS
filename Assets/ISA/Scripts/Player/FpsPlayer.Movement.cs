using UnityEngine;

/// <summary>
/// FpsPlayer の、移動・姿勢・ジャンプ・接地・坂道・スタミナ
/// </summary>
public partial class FpsPlayer
{
    // ---------------- 接地 ----------------
    private void UpdateGrounded()
    {
        if (motionGrounded) lastGroundedTime = Time.time;
        // 段差などで1〜2フレームだけ浮いても接地扱いにして、ADSやダッシュが途切れないようにする
        IsGrounded = motionGrounded || (Time.time - lastGroundedTime < 0.08f && velocity.y <= 0f);
        if (IsGrounded && IsJumping && velocity.y <= 0f) IsJumping = false;
        if (!IsGrounded) groundNormal = Vector3.up;
    }

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        // 足元付近の接触だけを地面として扱う
        float footY = transform.position.y + controller.radius;   // ルートが足元
        if (hit.normal.y > 0.1f && hit.point.y <= footY + 0.05f) groundNormal = hit.normal;
    }

    private float GroundAngle => Vector3.Angle(groundNormal, Vector3.up);
    /// <summary>滑り落ちる急な斜面の上にいる(FirstPersonBody の足の IK も、この間は使わない)</summary>
    public bool OnSteepSlope => IsGrounded && GroundAngle > controller.slopeLimit;

    // ---------------- 姿勢 / ダッシュ ----------------
    private void HandleStance()
    {
        if (!IsChangingStance)
        {
            if (FpsInput.CrouchPressed)
                TrySetStance(stance == PlayerState.Crouch ? PlayerState.Stand : PlayerState.Crouch);
            else if (FpsInput.PronePressed && IsGrounded)
                TrySetStance(stance == PlayerState.Prone ? PlayerState.Stand : PlayerState.Prone);
        }

        // ダッシュは「前方向が主」のときだけ。斜め後ろや横では走れない
        Vector2 moveInput = FpsInput.Move;
        float v = moveInput.y, h = moveInput.x;
        bool forwardMostly = v > 0.5f && v >= Mathf.Abs(h);
        bool canSprint = stance == PlayerState.Stand && !IsChangingStance && IsGrounded && !OnSteepSlope && stamina > 0f;
        isSprinting = FpsInput.SprintHeld && forwardMostly && canSprint && !UsingItem && !(condition != null && condition.SprintBlocked);   // アイテム使用中・脚の負傷・超瀕死は、ダッシュできない

        if (isSprinting)
        {
            IsAiming = false;
            stamina = Mathf.Max(0f, stamina - sprintStaminaCost * Time.deltaTime);
            ResetStaminaRegen();
        }
    }

    /// <summary>姿勢を変える。頭上に十分な空間がなければ変えない(天井にめり込まない)。</summary>
    private bool TrySetStance(PlayerState newStance)
    {
        // アイテム(包帯など)を使っている間は、伏せるのも、伏せから立つのも(しゃがむのも)できない
        if (UsingItem && newStance != stance && (newStance == PlayerState.Prone || stance == PlayerState.Prone))
            return false;

        float height = HeightOf(newStance);
        if (height > controller.height + 0.01f && !HasHeadroom(height, RadiusOf(newStance)))
            return false;

        bool involvesProne = newStance == PlayerState.Prone || stance == PlayerState.Prone;
        float duration = involvesProne ? proneTransitionTime : crouchTransitionTime;

        if (newStance != stance) stanceHeadFollowUntil = Time.time + stanceHeadFollowDuration;   // 切り替え中は、カメラを頭にぴったり付ける
        stance = newStance;
        targetHeight = height;
        targetRadius = RadiusOf(newStance);
        stanceSmoothTime = Mathf.Max(duration * 0.35f, 0.01f);   // SmoothDampで約durationかけて収まる
        stanceLockUntil = Time.time + (involvesProne ? duration : 0f);   // 伏せ絡みの間は撃てない・ADS不可
        if (involvesProne) IsAiming = false;
        return true;
    }

    /// <summary>
    /// ルート(足元)を、真下の地面にのせる。ルートの 2m 上から下へ探すので、少し埋まっていても見つかる。
    /// 見つからなければ動かさない(そのまま落ちて、地面に着く)
    /// </summary>
    private void SnapToGround()
    {
        Vector3 from = transform.position + Vector3.up * 2f;
        float nearest = float.MaxValue;
        Vector3 ground = transform.position;
        foreach (RaycastHit hit in Physics.RaycastAll(from, Vector3.down, 102f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.transform.IsChildOf(transform)) continue;   // 自分自身は除く
            if (hit.distance < nearest) { nearest = hit.distance; ground = hit.point; }
        }
        if (nearest == float.MaxValue) return;
        bool wasEnabled = controller.enabled;
        controller.enabled = false;   // CharacterController が有効なままだと、位置を直接変えても戻される
        transform.position = new Vector3(transform.position.x, ground.y + 0.01f, transform.position.z);
        controller.enabled = wasEnabled;
    }

    private float HeightOf(PlayerState s) => s == PlayerState.Crouch ? crouchHeight : s == PlayerState.Prone ? proneHeight : standHeight;
    private float RadiusOf(PlayerState s) => s == PlayerState.Crouch ? crouchRadius : s == PlayerState.Prone ? proneRadius : standRadius;

    private bool HasHeadroom(float height, float radius)
    {
        Vector3 feet = transform.position;   // ルートが足元
        float r = radius * 0.95f;
        Vector3 bottom = feet + Vector3.up * (r + 0.05f);
        Vector3 top = feet + Vector3.up * Mathf.Max(height - r, r + 0.05f);
        foreach (Collider c in Physics.OverlapCapsule(bottom, top, r, ~0, QueryTriggerInteraction.Ignore))
            if (!c.transform.IsChildOf(transform)) return false;
        return true;
    }

    private float CurrentMaxSpeed(Vector3 localInput)
    {
        float speed;
        switch (State)
        {
            case PlayerState.Crouch: speed = crouchSpeed; break;
            case PlayerState.Prone: speed = proneSpeed; break;
            case PlayerState.Sprint: speed = sprintSpeed; break;
            default: speed = walkSpeed; break;
        }
        if (IsAiming) speed *= adsMoveSpeedMultiplier;
        if (UsingItem) speed *= itemUseSpeedMultiplier;          // アイテムを使っている間は、その姿勢の速さの半分
        if (condition != null) speed *= condition.SpeedMultiplier;   // 脚の負傷・超瀕死・サプレッション
        if (IsChangingStance) speed *= 0.2f;                    // 伏せる/起きる最中はほぼ動けない
        if (Time.time < landSlowUntil) speed *= landSlowdownMultiplier;

        // 向きによる速さ: 前 > 横 > 後ろ(入力方向で補間)
        if (localInput.sqrMagnitude > 0.0001f)
        {
            Vector3 dir = localInput.normalized;
            float forwardBack = dir.z >= 0f ? 1f : backwardSpeedMultiplier;
            float dirScale = Mathf.Lerp(strafeSpeedMultiplier, forwardBack, dir.z * dir.z);
            speed *= dirScale;
        }
        return speed;
    }

    /// <summary>坂の上り下りで速度を変える。上りは遅く、下りは少し速い。</summary>
    private float SlopeSpeedScale(Vector3 worldMoveDir)
    {
        if (!IsGrounded || worldMoveDir.sqrMagnitude < 0.0001f) return 1f;
        float angle = GroundAngle;
        if (angle < 2f) return 1f;

        Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, groundNormal).normalized;
        float along = Vector3.Dot(worldMoveDir.normalized, downhill);   // +1 = 真下り, -1 = 真上り
        float steep = Mathf.Clamp01(angle / Mathf.Max(controller.slopeLimit, 1f));
        return along >= 0f
            ? Mathf.Lerp(1f, downhillSpeedMultiplier, steep * along)
            : Mathf.Lerp(1f, uphillSpeedMultiplier, steep * -along);
    }

    // ---------------- 水平移動 ----------------
    // しくみ: 体は、力(加速度の上限)でしか、速さを変えられない。目標の速さへ、1 フレームに変えられる量が決まっている。
    //  - 同じ向きに速くなる: 加速(acceleration / sprintAcceleration)
    //  - 止まる・減速する・逆向きへ変わる(速度の変化が、今の速度と逆向き): ブレーキ(deceleration)
    //  - 横へ曲がる: その間の割合で、加速とブレーキを混ぜる
    // 速く動いているほど、向きを変える(速度の差が大きい)のに時間がかかるのは、この上限から、自然に決まる。
    private void HandleMovement()
    {
        Vector2 raw = FpsInput.Move;
        Vector3 input = new Vector3(raw.x, 0f, raw.y);
        if (input.sqrMagnitude > 1f) input.Normalize();
        IsMoving = input.sqrMagnitude > 0.0025f;

        Vector3 worldDir = transform.right * input.x + transform.forward * input.z;
        Vector3 target = worldDir * CurrentMaxSpeed(input) * SlopeSpeedScale(worldDir);

        Vector3 delta = target - moveVelocity;
        float distance = delta.magnitude;
        if (distance > 1e-5f)
        {
            float rate;
            if (!IsGrounded)
            {
                rate = IsMoving ? airAcceleration : 0f;   // 空中: ほぼ慣性のまま
            }
            else
            {
                float opposing = moveVelocity.sqrMagnitude > 1e-4f
                    ? Mathf.Clamp01(-Vector3.Dot(delta / distance, moveVelocity.normalized)) : 0f;   // 1 = 完全にブレーキ
                rate = Mathf.Lerp(isSprinting ? sprintAcceleration : acceleration, deceleration, opposing);
            }
            // 力は、0 から一気に最大へ跳ばず、accelRampTime かけて立ち上がる(動き出し・停止のガクッを防ぐ)
            float maxRate = Mathf.Max(acceleration, sprintAcceleration, deceleration, 0.01f);
            accelNow = accelRampTime > 0.001f ? Mathf.MoveTowards(accelNow, rate, maxRate / accelRampTime * Time.deltaTime) : rate;
            moveVelocity = Vector3.MoveTowards(moveVelocity, target, accelNow * Time.deltaTime);
        }
        else accelNow = 0f;
        if (IsGrounded && !IsMoving && moveVelocity.sqrMagnitude < 0.0001f) moveVelocity = Vector3.zero;
    }

    private float accelNow;   // 今かけている力(m/秒²)

    // ---------------- ジャンプ / 重力 ----------------
    private void HandleJump()
    {
        // 猶予(coyote time): 足場の端を離れた直後の短い間は、まだ跳べる
        bool canStandOn = IsGrounded || (!IsJumping && velocity.y <= 0f && Time.time - lastGroundedTime < coyoteTime);
        bool canJump = canStandOn && !(IsGrounded && OnSteepSlope) && !IsChangingStance
                       && Time.time - lastJumpTime > jumpCooldown
                       && Time.time >= jumpLockedUntil;   // 着地直後は踏ん張り直すまで跳べない

        // 先行入力: 着地の少し前や、踏ん張り中に押したジャンプも、跳べるようになった瞬間に実行する
        if (FpsInput.JumpPressed) lastJumpPressTime = Time.time;
        bool jumpRequested = Time.time - lastJumpPressTime <= jumpBufferTime;

        if (jumpRequested && canJump)
        {
            lastJumpPressTime = -10f;   // 入力を使い切る
            if (stance != PlayerState.Stand) TrySetStance(PlayerState.Stand);   // しゃがみ/伏せからは立つだけ
            else if (stamina >= jumpStaminaCost)
            {
                velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);
                // 踏み切りの「タメ」: 頭が少し沈み、視線が少しうなずいてから戻る(着地の衝撃と同じバネ)
                KickHead(Mathf.Min(jumpTakeoffDip, landDipMax), Mathf.Min(jumpTakeoffPitch, landPitchMax));
                stamina -= jumpStaminaCost;
                lastJumpTime = Time.time;
                IsJumping = true;
                IsAiming = false;
                ResetStaminaRegen();
                PlaySurfaceClip(jumpAudioSource, jumpVolume, 1f,
                    jumpConcreteClips, jumpGrassClips, jumpWoodClips, jumpMetalClips, jumpDefaultClips);
                PlayGear(1.2f);
                SoundEvents.Emit(transform.position, footstepHearingRadius, gameObject, SoundKind.Footstep);
            }
        }

        if (motionGrounded && velocity.y < 0f)
        {
            velocity.y = -2f;   // 地面に押し付けて接地を安定させる
        }
        else
        {
            float g = velocity.y < 0f ? gravity * fallGravityMultiplier : gravity;
            velocity.y = Mathf.Max(velocity.y + g * Time.deltaTime, maxFallSpeed);
        }
    }

    // ---------------- 急斜面で滑る ----------------
    private void HandleSlide()
    {
        if (OnSteepSlope)
        {
            Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, groundNormal).normalized;
            float accel = -gravity * Mathf.Sin(GroundAngle * Mathf.Deg2Rad) * slideAcceleration;
            slideVelocity += downhill * accel * Time.deltaTime;
        }
        else
        {
            slideVelocity = Vector3.Lerp(slideVelocity, Vector3.zero, 1f - Mathf.Exp(-8f * Time.deltaTime));
        }
    }

    private void ApplyMotion()
    {
        float preMoveVy = velocity.y;
        controller.Move((moveVelocity + slideVelocity + velocity) * Time.deltaTime);
        motionGrounded = controller.isGrounded;

        // 空中にいる間の、いちばん高い位置(どれだけ落ちたかを測る)
        if (!motionGrounded)
        {
            if (controllerWasGrounded) { airPeakY = transform.position.y; airStartTime = Time.time; }
            else airPeakY = Mathf.Max(airPeakY, transform.position.y);
        }

        // 着地: 空中 → 接地 になった瞬間の落下速度で、音・カメラの沈み・減速を決める。
        // 坂道を下る・滑り落ちるときは、地面から一瞬離れて付くのをくり返すので、本当に落ちたとき(Land Min Fall Height 以上)か、
        // ジャンプしたあとだけを、着地とみなす(接地中に押し付けている下向きの速さを、落下とまちがえない)
        bool landed = motionGrounded && !controllerWasGrounded;
        bool jumped = lastJumpTime >= airStartTime - 0.05f;
        bool fell = airPeakY - transform.position.y >= landMinFallHeight;
        if (landed && preMoveVy < -1f && (jumped || fell) && Time.time - lastLandTime > 0.15f)
        {
            OnLanded(-preMoveVy);
            lastLandTime = Time.time;
            // 落下のけが: 空中でいちばん高かった位置から、落ちた高さで決まる(Health)
            if (health == null) health = GetComponent<Health>();
            if (health != null) health.TakeFall(airPeakY - transform.position.y);
        }
        controllerWasGrounded = motionGrounded;
    }

    private Health health;

    private void OnLanded(float impactSpeed)
    {
        PlayLandSound(impactSpeed);
        jumpLockedUntil = Time.time + landJumpRecovery + impactSpeed * landJumpRecoveryPerSpeed;

        float over = impactSpeed - landImpactMinSpeed;
        if (over <= 0f) return;
        KickHead(Mathf.Min(over * landDipPerSpeed, landDipMax), Mathf.Min(over * landPitchPerSpeed, landPitchMax));   // 頭が沈み、視線が下へうなずいて戻る(狙いの向きは変えない)
        landSlowUntil = Time.time + over * landSlowdownPerSpeed;
    }

    // ---------------- スタミナ ----------------
    private void ResetStaminaRegen()
    {
        staminaRegenTimer = 0f;
        staminaRegenDelayed = true;
    }

    private void HandleStamina()
    {
        if (isSprinting || !IsGrounded) { ResetStaminaRegen(); return; }

        if (staminaRegenDelayed)
        {
            staminaRegenTimer += Time.deltaTime;
            if (staminaRegenTimer >= staminaRegenDelay) staminaRegenDelayed = false;
            return;
        }
        float cap = maxStamina * (condition != null ? condition.StaminaCap : 1f);   // 超瀕死で、最大が下がる
        if (Time.time >= staminaRegenBlockedUntil)
            stamina = Mathf.Min(stamina + staminaRegenRate * Time.deltaTime, cap);
        if (stamina > cap) stamina = cap;
    }
}
