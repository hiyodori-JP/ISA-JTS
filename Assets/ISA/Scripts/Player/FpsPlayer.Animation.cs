using UnityEngine;

/// <summary>
/// FpsPlayer の、体のアニメーション(パラメータ、足の滑り止め、調査用ログ)
/// </summary>
public partial class FpsPlayer
{
    private string lastTraceClip = "";
    private bool lastTraceTransition;
    private int animTraceCount;

    private void TraceAnimator(float speed, float scaledSpeed, float target, float direction)
    {
        if (!animTraceLog || animTraceCount >= 200 || targetAnimator == null) return;
        var clips = targetAnimator.GetCurrentAnimatorClipInfo(0);
        string clip = clips.Length > 0 ? clips[0].clip.name : "-";
        bool inTrans = targetAnimator.IsInTransition(0);
        if (clip == lastTraceClip && inTrans == lastTraceTransition) return;
        lastTraceClip = clip; lastTraceTransition = inTrans;
        animTraceCount++;
        Vector3 lv = transform.InverseTransformDirection(moveVelocity);
        Debug.Log($"[AnimTrace] t={Time.time:F2} clip={clip} 遷移中={inTrans} | Speed={animSpeed:F2} 目標={target:F2} 向き={direction:F0} " +
                  $"| 入力=({FpsInput.Move.x:F2},{FpsInput.Move.y:F2}) 体から見た速度=({lv.x:F2},{lv.z:F2}) 速さ={speed:F2}(姿勢補正後 {scaledSpeed:F2}) " +
                  $"| 姿勢={stance} 接地={IsGrounded} ダッシュ={isSprinting}");
    }

    private void UpdateFootSync(float speed)
    {
        float target = 1f;
        if (footSync && IsGrounded && !IsJumping)
        {
            Vector2 raw = FpsInput.Move;
            Vector3 input = new Vector3(raw.x, 0f, raw.y);
            if (input.sqrMagnitude > 1f) input.Normalize();
            float expected = CurrentMaxSpeed(input);   // 今の入力で、最終的に出る速さ
            if (expected > 0.1f && speed > 0.1f) target = Mathf.Clamp(speed / expected, footSyncMin, footSyncMax);
        }
        footSyncScale = Mathf.SmoothDamp(footSyncScale, target, ref footSyncVel, 0.08f);
        if (targetAnimator != null) targetAnimator.speed = footSyncScale;
    }

    // ---------------- アニメーション ----------------
    private void UpdateAnimator()
    {
        if (targetAnimator == null) return;

        Vector3 horizontal = new Vector3(moveVelocity.x, 0f, moveVelocity.z);
        float speed = horizontal.magnitude;
        float direction = 0f;
        if (speed > 0.05f)
        {
            float z = FpsInput.Move.y;
            if (Mathf.Abs(z) > 0.05f)
            {
                direction = Mathf.Sign(z);
                // 斜め後ろ(後ろ + 横)は、前向き扱い(Speed をプラス)にして、Walk の中の 2D ブレンドで、後ろ歩きと横を混ぜる。
                // 真後ろだけが、後ろ歩きの状態(Speed がマイナス)になる
                if (z < 0f && Mathf.Abs(FpsInput.Move.x) > 0.3f) direction = 1f;
            }
            else
            {
                // 入力が無い(止まりかけ)/真横の移動: 体から見た前後の速度が、速さの3割以上、後ろ向きのときだけ「後退」にする。
                // 真横ではわずかな前後のぶれで符号が反転し、前進と後退のアニメーションが入れ替わり続けていた
                float localZ = transform.InverseTransformDirection(moveVelocity).z;
                direction = localZ < -speed * 0.3f ? -1f : 1f;
            }
        }
        float scaledSpeed = speed;
        if (stance == PlayerState.Crouch) scaledSpeed *= 0.6f;
        else if (stance == PlayerState.Prone) scaledSpeed *= 0.3f;

        // 前進/後退の向きは粘る: 動いている間は、はっきり逆向きになる(速さの3割以上)まで、直前の向きを保つ
        if (direction != 0f)
        {
            if (animDirection == 0f) animDirection = direction;
            else if (direction != animDirection && scaledSpeed > 0.5f) animDirection = direction;   // 十分な速さで逆になったときだけ反転
            direction = animDirection;
        }
        else animDirection = 0f;

        float target = scaledSpeed * direction;
        if (Mathf.Abs(target) < 0.02f) target = 0f;

        // 体から見た移動方向(横 -1〜1、前後 -1〜1)。歩き・走りの4方向のブレンドに使う
        Vector3 local = transform.InverseTransformDirection(horizontal) / Mathf.Max(sprintSpeed, 0.1f);
        local = new Vector3(Mathf.Clamp(local.x, -1f, 1f), 0f, Mathf.Clamp(local.z, -1f, 1f));

        // ちょい押し対策: 動き出したら、キーを離しても animMinMoveTime の間は「動いている」ままにする。
        // 速度が上がりきる前に離すと、アニメーターの遷移(0.1〜0.3 秒かかる)が追いつかず、反応しないように見える
        if (target != 0f)
        {
            animHoldTimer = animMinMoveTime;
            animHoldTarget = target;
            // 方向は、動いている間いちばん大きかった値を覚える。ストレイフに入る目安(0.2)を超える大きさにそろえる
            if (animHoldLocal.sqrMagnitude < 1e-4f || local.sqrMagnitude >= animHoldLocal.sqrMagnitude * 0.9f)
                animHoldLocal = local.sqrMagnitude > 1e-4f ? local.normalized * Mathf.Max(local.magnitude, 0.3f) : animHoldLocal;
        }
        else if (animHoldTimer > 0f)
        {
            animHoldTimer -= Time.deltaTime;
            target = animHoldTarget;
            local = animHoldLocal;
        }
        else animHoldLocal = Vector3.zero;

        animSpeed = Mathf.Lerp(animSpeed, target, 1f - Mathf.Exp(-Time.deltaTime * animSmoothSpeed));   // フレームレートが変わっても、同じ速さで追う

        // アニメーターの遷移の境目(±0.1 付近)でうろつかないよう、境目の帯を飛び越える:
        // 止まるときは 0.3 未満で 0 にし、動き出すときは 0.3 まで一気に上げる
        if (target == 0f) { if (Mathf.Abs(animSpeed) < 0.3f) animSpeed = 0f; }
        else if (Mathf.Abs(animSpeed) < 0.3f) animSpeed = Mathf.Sign(target) * 0.3f;   // 動き出しの小さな値でも、遷移の条件(0.1)を確実に超える

        // 動き出しの小さな値でも、ストレイフに入る目安(0.2)を超えるよう、動いている間は大きさを 0.3 以上にそろえる
        if (target != 0f && local.sqrMagnitude > 1e-4f && local.magnitude < 0.3f) local = local.normalized * 0.3f;
        // ブレンドの値は、animSmoothSpeed とは別に、なめらかに変える(止まったとき、足が一瞬で戻らないように)。
        // 一瞬で 0 になると、ブレンドツリーの重みが、歩きの途中で待機のクリップへ飛んでしまう
        if (moveBlendSmoothTime <= 0.001f)
        {
            animMoveX = local.x; animMoveZ = local.z;
        }
        else
        {
            animMoveX = Mathf.SmoothDamp(animMoveX, local.x, ref animMoveXVel, moveBlendSmoothTime);
            animMoveZ = Mathf.SmoothDamp(animMoveZ, local.z, ref animMoveZVel, moveBlendSmoothTime);
        }

        TraceAnimator(speed, scaledSpeed, target, direction);
        UpdateFootSync(speed);

        // 以前からのパラメータ
        SetAnimFloat("Speed", animSpeed);
        SetAnimBool("IsJumping", IsJumping);
        SetAnimBool("IsGrounded", IsGrounded);
        SetAnimBool("IsCrouching", stance == PlayerState.Crouch);
        SetAnimBool("IsProne", stance == PlayerState.Prone);

        // 新しく用意するアニメ用のパラメータ(コントローラーに無ければ、何もしない)
        SetAnimFloat("MoveX", animMoveX);
        SetAnimFloat("MoveZ", animMoveZ);
        SetAnimFloat("SpeedNormalized", Mathf.Clamp01(speed / Mathf.Max(sprintSpeed, 0.1f)));
        SetAnimInt("Stance", stance == PlayerState.Crouch ? 1 : stance == PlayerState.Prone ? 2 : 0);   // 0=立ち 1=しゃがみ 2=伏せ
        SetAnimBool("IsSprinting", isSprinting);
        SetAnimBool("IsAiming", IsAiming);
        SetAnimBool("IsMoving", IsMoving);
        SetAnimFloat("Lean", leanAngle != 0f ? Mathf.Clamp(currentLean / Mathf.Abs(leanAngle), -1f, 1f) : 0f);
        SetAnimFloat("Pitch", Mathf.Clamp(verticalRotation / 90f, -1f, 1f));   // 下を向くとプラス
        SetAnimBool("IsDead", false);
    }

    // コントローラーに無いパラメータを設定すると、毎フレーム警告が出るので、あるものだけ設定する
    private void SetAnimFloat(string name, float value) { if (animatorParams.Contains(name)) targetAnimator.SetFloat(name, value); }
    private void SetAnimBool(string name, bool value) { if (animatorParams.Contains(name)) targetAnimator.SetBool(name, value); }
    private void SetAnimInt(string name, int value) { if (animatorParams.Contains(name)) targetAnimator.SetInteger(name, value); }

    /// <summary>アニメーションの合図(トリガー)を出す。射撃・リロード・被弾などに使う。無ければ何もしない</summary>
    public void TriggerAnim(string name)
    {
        if (targetAnimator != null && animatorParams.Contains(name)) targetAnimator.SetTrigger(name);
    }
}
