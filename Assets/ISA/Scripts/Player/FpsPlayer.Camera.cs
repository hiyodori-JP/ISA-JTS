using UnityEngine;

/// <summary>
/// FpsPlayer の、視点(振り向き・上下)、ADS、頭の揺れ、着地の沈み、カメラの高さ、背骨の曲げに合わせた目の位置
/// </summary>
public partial class FpsPlayer
{
    /// <summary>プレイヤーの目のカメラ。プレイヤーが無い、またはカメラが無いときは、MainCamera</summary>
    public static Camera ViewCameraOf(FpsPlayer player) => player != null && player.PlayerCamera != null ? player.PlayerCamera : Camera.main;

    // ---------------- 視点 ----------------
    private void HandleLook()
    {
        float sensitivity = mouseSensitivity;
        if (IsAiming && weapons != null && weapons.CurrentWeaponData != null)
            sensitivity *= weapons.CurrentWeaponData.adsSensitivityMultiplier;

        Vector2 look = FpsInput.Look;
        float yaw = look.x * sensitivity;
        float yawShare = 1f;   // 実際に回れた割合(マウススウェイに渡す)
        if (stance == PlayerState.Prone && proneMaxTurnSpeed > 0f)
        {
            // 伏せ: 振り向く速さに上限(はみ出した分は捨てる)
            float maxStep = proneMaxTurnSpeed * Time.deltaTime;
            float clamped = Mathf.Clamp(yaw, -maxStep, maxStep);
            yawShare = Mathf.Abs(yaw) > 1e-6f ? clamped / yaw : 1f;
            yaw = clamped;
        }
        TurnAroundHead(yaw);

        // 反動は滑らかに視点を持ち上げる(フレームレートに依存しない)
        float kick = pendingRecoilPitch * (1f - Mathf.Exp(-30f * Time.deltaTime));
        pendingRecoilPitch -= kick;
        recoilYawOffset = Mathf.Lerp(recoilYawOffset, 0f, 1f - Mathf.Exp(-12f * Time.deltaTime));

        // 上下の限界で止められた分は、実際には動いていないので、マウススウェイに渡さない
        float lo = minVerticalAngle, hi = maxVerticalAngle;
        AdsPitchLimits(ref lo, ref hi);   // ADS 中は、上下の限界を狭める
        float wanted = -look.y * sensitivity;
        float applied = Mathf.Clamp(verticalRotation + wanted, lo, hi) - verticalRotation;
        float verticalShare = Mathf.Abs(wanted) > 1e-6f ? Mathf.Clamp01(applied / wanted) : 1f;
        EffectiveLook = new Vector2(look.x * yawShare, look.y * verticalShare);   // 回れなかった分は、銃の揺れにも渡さない

        EffectiveLookDegrees = new Vector2(yaw, -applied);   // 度(回れた分だけ)
        verticalRotation = Mathf.Clamp(verticalRotation - look.y * sensitivity - kick, lo, hi);

        if (PlayerCamera == null) return;
        Spring.Step(ref hitRoll, ref hitRollVel, 2.5f, 0.45f, Time.deltaTime);   // 被弾の傾き: バネで揺れて、元に戻る
        if (leanBendsBody)
        {
            // リーン: 体(腰から上)と同じく、体の前の向きを軸に傾ける。頭の傾き = 背骨に配った角度の合計
            GetLeanBendAngles(leanAngles);
            float leanRoll = leanAngles[0] + leanAngles[1] + leanAngles[2] + leanAngles[3];
            PlayerCamera.transform.localRotation = Quaternion.AngleAxis(leanRoll, Vector3.forward)
                * Quaternion.Euler(verticalRotation + bobPitch + head.rot.x, recoilYawOffset, bobRoll + hitRoll);
        }
        else
        {
            PlayerCamera.transform.localRotation = Quaternion.Euler(verticalRotation + bobPitch + head.rot.x, recoilYawOffset, currentLean + bobRoll + hitRoll);
        }
    }

    /// <summary>
    /// 左右に振り向く。
    ///  - turnAroundBody ON : プレイヤー(体の中心)を軸に回る。カメラは前方のオフセット分だけ円を描いて動く。
    ///  - turnAroundBody OFF: カメラ(頭)の位置を軸に体が回るので、カメラは同じ場所に残る。
    ///    体の移動は CharacterController.Move で行うので、壁にめり込まない。
    /// </summary>
    private void TurnAroundHead(float yawDegrees)
    {
        if (Mathf.Approximately(yawDegrees, 0f)) return;

        if (turnAroundBody || PlayerCamera == null)
        {
            transform.Rotate(0f, yawDegrees, 0f);
            return;
        }

        Vector3 head = PlayerCamera.transform.position;
        Vector3 turned = head + Quaternion.AngleAxis(yawDegrees, Vector3.up) * (transform.position - head);
        transform.Rotate(0f, yawDegrees, 0f);
        controller.Move(turned - transform.position);   // 頭が動かないよう、体の位置を補正
    }

    // ---------------- ADS ----------------
    private void HandleAiming()
    {
        if (!IsGrounded || AimLocked || IsChangingStance) IsAiming = false;
        else if (FpsInput.AimPressed && !isSprinting && Time.time - lastAimToggleTime >= adsToggleCooldown)
        {
            IsAiming = !IsAiming;
            lastAimToggleTime = Time.time;   // 連打しても、Ads Toggle Cooldown より速くは切り替えない
        }

        var data = weapons != null ? weapons.CurrentWeaponData : null;
        float targetFOV = IsAiming && data != null ? data.adsFOV : normalFOV;
        float speed = 10f;
        if (data != null)
            speed = stance == PlayerState.Crouch ? data.adsSpeedCrouch : stance == PlayerState.Prone ? data.adsSpeedProne : data.adsSpeedStand;
        if (data != null && weapons != null)
        {
            // 視野は、銃の ADS の動き(AimBlend)と同じ進み方にする。動き出しがゼロから始まり、銃とずれずに、ガクッとならない
            currentFOV = Mathf.Lerp(normalFOV, data.adsFOV, weapons.AimBlend);
        }
        else
        {
            currentFOV = Mathf.Lerp(currentFOV, targetFOV, 1f - Mathf.Exp(-speed * Time.deltaTime));
        }
        if (PlayerCamera != null) PlayerCamera.fieldOfView = currentFOV;
    }

    // ---------------- 歩幅 → 足音と頭の揺れ ----------------
    private void UpdateStepsAndBob()
    {
        float speed = new Vector3(moveVelocity.x, 0f, moveVelocity.z).magnitude;
        bool walking = IsGrounded && speed > 0.1f;

        float stepLength, bobAmp;
        switch (State)
        {
            case PlayerState.Sprint: stepLength = stepLengthSprint; bobAmp = bobVerticalSprint; break;
            case PlayerState.Crouch: stepLength = stepLengthCrouch; bobAmp = bobVerticalCrouch; break;
            case PlayerState.Prone: stepLength = stepLengthProne; bobAmp = bobVerticalProne; break;
            default: stepLength = stepLengthWalk; bobAmp = bobVerticalWalk; break;
        }

        if (walking)
        {
            // 進んだ距離で歩数を数える(時間ではない)ので、速さが変わっても足音と揺れがずれない
            float before = stepPhase;
            stepPhase += speed * Time.deltaTime / Mathf.Max(stepLength, 0.05f);
            if (Mathf.Floor(stepPhase) > Mathf.Floor(before)) PlayFootstep();
        }

        // 歩くほど揺れる。止まると滑らかに消える
        float targetWeight = walking ? Mathf.Clamp01(speed / Mathf.Max(walkSpeed, 0.1f)) : 0f;
        bobWeight = Mathf.Lerp(bobWeight, targetWeight, 1f - Mathf.Exp(-8f * Time.deltaTime));

        float amp = bobAmp * bobWeight * (IsAiming ? adsBobScale : 1f);
        // 足が着く瞬間(歩数が整数)に一番低く、1歩の真ん中で一番高い。左右は2歩で1往復
        float vertical = -amp * (0.5f + 0.5f * Mathf.Cos(stepPhase * 2f * Mathf.PI));
        float side = Mathf.Sin(stepPhase * Mathf.PI) * amp * bobHorizontalRatio;
        bobOffset = new Vector3(side, vertical, 0f);
        bobRoll = Mathf.Sin(stepPhase * Mathf.PI) * amp * 100f * bobRollPerCm;

        // ダッシュ中だけ、視線も上下に揺らす(足が着く瞬間に下、1歩の真ん中で上)
        sprintBobWeight = Mathf.Lerp(sprintBobWeight, State == PlayerState.Sprint ? 1f : 0f, 1f - Mathf.Exp(-6f * Time.deltaTime));
        bobPitch = bobPitchSprint * sprintBobWeight * bobWeight * Mathf.Cos(stepPhase * 2f * Mathf.PI);
    }

    // ---------------- 頭のバネ(踏み切り・着地) ----------------
    // 頭(カメラ)を、バネの重りとして扱う。踏み切り・着地で『蹴り』を 1 回だけ与え、あとはバネが、沈んで、揺れて、戻す。
    private void UpdateHead()
    {
        head.Step(headSpringFrequency, headSpringDamping, Time.deltaTime);
        head.pos.x = head.pos.z = 0f;
        head.rot.y = head.rot.z = 0f;
        head.posVel.x = head.posVel.z = 0f;
        head.rotVel.y = head.rotVel.z = 0f;
        head.pos.y = Mathf.Clamp(head.pos.y, -landDipMax, landDipMax);
        head.rot.x = Mathf.Clamp(head.rot.x, -landPitchMax, landPitchMax);
    }

    /// <summary>頭を蹴る: dip = 沈む最大の量(m)、pitch = 下へうなずく最大の角度(度)</summary>
    private void KickHead(float dip, float pitch)
    {
        head.Kick(new Vector3(0f, -dip, 0f), new Vector3(pitch, 0f, 0f), headSpringFrequency, headSpringDamping);
    }

    // ---------------- 体の形 / カメラ高さ ----------------
    private float stanceHeadFollowUntil;   // この時刻まで、頭の高さを速く追う(姿勢の切り替え中)
    /// <summary>姿勢の切り替え中か(頭の高さと、背骨の関節の位置を、速く追う間)。体のモデル(FirstPersonBody)も、関節の位置を速く追うのに使う</summary>
    public bool StanceHeadFollowActive => Time.time < stanceHeadFollowUntil;

    private void UpdateBody()
    {
        controller.height = Mathf.SmoothDamp(controller.height, targetHeight, ref heightVel, stanceSmoothTime);
        controller.radius = Mathf.SmoothDamp(controller.radius, targetRadius, ref radiusVel, stanceSmoothTime);

        if (cameraHeightFollowsHead && TryHeadEyeHeight(out float headEye))
        {
            // 体のモデルの頭の高さに合わせる(しゃがんで止まると低く、歩くと少し高い。アニメのとおり)
            // 姿勢の切り替え中は、追従を速くして、アニメの頭の動きと合わせる(普段は、歩きの細かい上下に引っ張られないよう、ゆっくり)
            float followTime = Time.time < stanceHeadFollowUntil ? stanceHeadFollowTime : headHeightFollowTime;
            currentCameraHeight = Mathf.SmoothDamp(currentCameraHeight, headEye, ref camHeightVel, followTime);
        }
        else
        {
            float targetCam = stance == PlayerState.Crouch ? crouchCameraHeight
                            : stance == PlayerState.Prone ? proneCameraHeight : standCameraHeight;
            currentCameraHeight = Mathf.SmoothDamp(currentCameraHeight, targetCam, ref camHeightVel, stanceSmoothTime);
        }

        // 前後は、姿勢ごとの値へ、姿勢の切り替えと同じ速さで近づく
        float forwardTarget = stance == PlayerState.Crouch ? crouchCameraForwardOffset
                            : stance == PlayerState.Prone ? proneCameraForwardOffset : cameraForwardOffset;
        currentCameraForward = Mathf.SmoothDamp(currentCameraForward, forwardTarget, ref camForwardVel, Mathf.Max(stanceSmoothTime, 0.01f));

        ApplyBodyShape();
    }

    /// <summary>
    /// 体のモデルの、目の高さ(足元 = ルートから)。頭の骨の高さ(アニメの動き。背骨を曲げる前)+ Head Bone To Eye Height。
    /// 頭の骨の高さは FirstPersonBody が渡すもの(空中では止める。ジャンプのアニメに引っ張られない)。ここで Head Height Follow Time でなめらかに追う。
    /// 体のモデルが無ければ false
    /// </summary>
    private bool TryHeadEyeHeight(out float height)
    {
        height = 0f;
        if (firstPersonBody == null) firstPersonBody = GetComponent<FirstPersonBody>();
        if (firstPersonBody == null || !firstPersonBody.HasJointPositions) return false;
        height = firstPersonBody.HeadHeight + headBoneToEyeHeight;
        return true;
    }

    /// <summary>
    /// ADS の頬付け: 構えるとき、頭(カメラ)を銃のほうへ寄せる量(景色が傾かないよう、頭は傾けない)。
    /// 寄せる量は、武器(WeaponSystem.AdsHeadTarget)が決める。銃は上げるだけで、残りの動きは頭が受け持つ。
    /// ここでは、まっすぐ前を向いたときの体から見た量にする。上下を向いたときは、背骨の曲げ(SpineHeadOffset)が、
    /// 体の傾きと一緒に、この寄せも回す(カメラの向きで回すと、体の傾きと二重に回って、銃が肩からずれる)。
    /// </summary>
    private void UpdateAdsHead()
    {
        adsHeadOffset = weapons != null && weapons.CurrentWeaponData != null ? weapons.AdsHeadTarget : Vector3.zero;
    }

    /// <summary>
    /// 頬付けで寄せた量を、武器に渡す(武器は、この分を差し引いて、構えの位置に来る)。
    /// 寄せの動きは、体の曲げで回っているので、カメラから見た向きとは少し違う(上下を向くほど、リーンを足すほど違う)。
    /// その違いを武器に渡すと、構えきっても照準が目の前からずれ、スコープが見えなくなる。
    /// なので、回す前の寄せの量をそのまま渡す: 構えきったとき、照準は必ず目の前(カメラの真ん中)に来る
    /// </summary>
    private void UpdateAppliedAdsHead()
    {
        AppliedAdsHeadOffset = adsHeadOffset;
    }

    /// <summary>
    /// 視点の上下とリーンで、背骨と首が曲がったときの、頭(目)の動き。腹・胸・胸の上・首の関節を、下から順に曲げていき、
    /// その上にある目がどこへ動くかを計算する(下を向くと前下へ、上を向くと後ろへ、リーンでは横へ傾きながら出る)。
    /// 曲げる角度と回し方は、体のモデルの曲げ(FirstPersonBody)と同じ。だから、カメラと頭が同じ所に来る。
    /// </summary>
    private Vector3 SpineHeadOffset(Vector3 eyeBase)
    {
        appliedBendRotation = Quaternion.identity;
        if (firstPersonBody == null) firstPersonBody = GetComponent<FirstPersonBody>();
        if (headFollowsSpine) GetSpineBendAngles(spineAngles);
        else for (int i = 0; i < 4; i++) spineAngles[i] = 0f;
        GetLeanBendAngles(leanAngles);
        bool pitch = headFollowsSpine && !Mathf.Approximately(verticalRotation, 0f);
        bool lean = leanBendsBody && !Mathf.Approximately(currentLean, 0f);
        if (!pitch && !lean) return Vector3.zero;

        LoadSpinePivots(eyeBase, spinePivots);
        Vector3 eye = Vector3.zero;
        for (int i = 0; i < spinePivots.Length; i++)
        {
            // この関節を曲げると、その上の関節と目が、一緒に回る(上下の曲げ = 体の右の向きが軸、リーン = 体の前の向きが軸)
            Quaternion r = BendRotation(spineAngles[i], leanAngles[i]);
            Vector3 p = spinePivots[i];
            for (int j = i + 1; j < spinePivots.Length; j++) spinePivots[j] = p + r * (spinePivots[j] - p);
            eye = p + r * (eye - p);
            appliedBendRotation = r * appliedBendRotation;
        }
        return eye;
    }

    /// <summary>
    /// 目を原点にした、背骨の関節の位置。体のモデルがあれば、その実際の関節の位置(曲げる前)を使う。
    /// カメラ(と、カメラに付いた銃)が、体のモデルの胸・首と一緒に、まったく同じように動くので、手が銃から離れない。
    /// モデルが無いときは、Spine Joint Depths(目の真下にあるとみなす)を使う
    /// </summary>
    private void LoadSpinePivots(Vector3 eyeBase, Vector3[] pivots)
    {
        if (firstPersonBody != null && firstPersonBody.HasJointPositions)
        {
            for (int i = 0; i < 4; i++) pivots[i] = firstPersonBody.JointPositions[i] - eyeBase;
        }
        else
        {
            pivots[0] = new Vector3(0f, -spineJointDepths.x, 0f);
            pivots[1] = new Vector3(0f, -spineJointDepths.y, 0f);
            pivots[2] = new Vector3(0f, -spineJointDepths.z, 0f);
            pivots[3] = new Vector3(0f, -spineJointDepths.w, 0f);
        }
    }

    /// <summary>
    /// 上下を向いたときに、背骨の4つの関節(腹・胸・胸の上・首)を曲げる角度(度。下を向くとプラス)。
    /// カメラの動き(SpineHeadOffset)と、体のモデルの曲げ(FirstPersonBody)は、どちらもこれを使う。
    /// 腰だめでは、向いた角度 × Spine Pitch Follow を、首まで使って配る。ADS 中は、ADS の曲げ方(腰から、首は曲げない)へ混ぜる
    /// </summary>
    public void GetSpineBendAngles(float[] angles)
    {
        if (firstPersonBody == null) firstPersonBody = GetComponent<FirstPersonBody>();
        float follow = firstPersonBody != null ? firstPersonBody.spinePitchFollow : 0.6f;
        float w = AdsWaistWeight();
        // 上を向くときは(腰だめ・ADS とも)、腰をあまり反らせず、首で上を向く(Look Up With Neck)。0° で角度が 0 なので、上下の境目でも跳ばない
        bool lookUp = lookUpWithNeck && verticalRotation < 0f;
        for (int i = 0; i < 4; i++)
        {
            // 腰だめ: 銃を持っていれば(Hip Waist Bend)、腰から曲げる配り方。持っていない・オフなら、首まで使う元の配り方
            bool holdingGun = hipWaistBend && weapons != null && weapons.CurrentWeaponData != null;
            float hip = holdingGun ? hipSpinePitchFollow * (lookUp ? lookUpSpineShares[i] : hipSpineShares[i]) : follow * SpineShares[i];
            float ads = adsSpinePitchFollow * (lookUp ? lookUpSpineShares[i] : adsSpineShares[i]);   // ADS 中も、上を向くときは首で
            angles[i] = verticalRotation * Mathf.Lerp(hip, ads, w);
        }
    }

    // ---- ADS の腰曲げ(外すときは、Ads Waist Bend をオフ。コードごと消すときは、この2つの関数と、呼んでいる所を消す)----

    /// <summary>ADS の腰曲げを混ぜる割合(0 = 腰だめの曲げ方、1 = ADS の曲げ方)。頭が銃に寄る動きと同じ進み具合</summary>
    private float AdsWaistWeight()
    {
        if (!adsWaistBend || weapons == null || weapons.CurrentWeaponData == null) return 0f;
        return weapons.AdsHeadWeight;
    }

    /// <summary>ADS 中の上下の限界を、混ぜる割合に合わせて狭める。すでに外を向いていたら押し戻さず、それ以上外へ向けないだけ</summary>
    private void AdsPitchLimits(ref float lo, ref float hi)
    {
        float w = AdsWaistWeight();
        if (w <= 0f) return;
        lo = Mathf.Lerp(lo, Mathf.Max(lo, adsMinVerticalAngle), w);
        hi = Mathf.Lerp(hi, Mathf.Min(hi, adsMaxVerticalAngle), w);
        lo = Mathf.Min(lo, verticalRotation);
        hi = Mathf.Max(hi, verticalRotation);
    }

    // ---- ADS の腰曲げ ここまで ----

    private void ApplyBodyShape()
    {
        float centerY = controller.height / 2f;   // ルートが足元なので、体の中心は、高さの半分だけ上
        var center = controller.center;
        center.y = centerY;
        controller.center = center;

        if (modelTransform != null)
        {
            modelTransform.localPosition = new Vector3(0f, Mathf.Max(centerY - 0.85f, 0f), 0f) + bodyModelOffset;
            modelTransform.localRotation = Quaternion.Euler(0f, bodyModelYaw, 0f) * modelBaseRotation;
        }

        if (PlayerCamera == null) return;
        float leanRatio = leanAngle != 0f ? currentLean / leanAngle : 0f;
        float leanX = leanRatio * (leanBendsBody ? leanExtraOffset : leanOffset);   // 体を曲げるときは、曲げた分で頭が横へ出る
        UpdateAdsHead();
        Vector3 eyeBase = new Vector3(leanX, currentCameraHeight + head.pos.y, currentCameraForward) + bobOffset + adsHeadOffset;   // 足元(= ルート)からの高さ
        // 頭を横へ出す量に届く、リーンの曲げの角度。目の位置は、揺れ(歩きの上下・着地の沈み・頬付けの寄せ)を入れない落ち着いた位置で計算する
        // (揺れを入れると、曲げの角度がフレームごとに変わり、リーン中にカメラと銃が細かく揺れる)
        UpdateLeanBendScale(new Vector3(0f, currentCameraHeight, currentCameraForward));
        PlayerCamera.transform.localPosition = eyeBase + SpineHeadOffset(eyeBase);   // 頬付けの寄せも、体と一緒に曲がる
        UpdateAppliedAdsHead();
    }
}
