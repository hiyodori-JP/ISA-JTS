using UnityEngine;

/// <summary>
/// WeaponSystem の、反動と揺れ(手続き型)。
/// 銃の『体』を、3 本のバネの動き(MotionChannel)で表す:
///   recoil … 撃つたびに蹴られる(反動)
///   jolt   … 着地・姿勢の変更で蹴られる
///   sway   … 歩き・加速・視点・リーンから決まる『目標』を、バネで追う
/// それに、呼吸・ふらつき・手の震え(波とノイズ)を足す。数値は WeaponDef の 反動・揺れ の項目。
/// </summary>
public partial class WeaponSystem
{
    private MotionChannel recoil;   // 撃った反動(LensRecoilDisplacementWorld が、これだけを取り出して使う)
    private MotionChannel jolt;     // 着地・姿勢変更の揺れ
    private MotionChannel sway;     // 歩き・慣性・視点・リーン
    private Vector3 accelSmooth;     // ならした加速度(慣性の入力)
    private Vector2 lookRate;       // 視点を回している速さ(度/秒。x = 右、y = 上)。なめらかにならした値

    // ============================================================
    // 反動: 1 発ごとに、銃の体へ蹴りを 1 回与える
    // ============================================================
    private void ApplyRecoil()
    {
        var d = CurrentWeaponData;
        bool ads = player.IsAiming;

        float stance = d.stanceRecoilStand;
        switch (player.State)
        {
            case FpsPlayer.PlayerState.Crouch: stance = d.stanceRecoilCrouch; break;
            case FpsPlayer.PlayerState.Prone: stance = d.stanceRecoilProne; break;
        }

        // 連射が続くほど、1 発ぶんが、落ち着く大きさへ近づく
        float build = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((shotCount - 1) / (float)Mathf.Max(d.recoilBuildShots, 1)));
        float k = stance * Mathf.Lerp(1f, d.recoilSustainedScale, build) * (ads ? d.adsRecoilScale : 1f);

        // クセ: 武器ごとに決まった、なめらかに続くパターン(Perlin)と、毎発のランダムを混ぜる
        float pattern = (Mathf.PerlinNoise(shotCount * 0.37f, CurrentIndex * 17.3f + 3.1f) - 0.5f) * 2f;
        float random = Random.Range(-1f, 1f);
        float side = Mathf.Lerp(pattern, random, d.recoilRandomness);
        float rise = 1f + Random.Range(-0.3f, 0.3f) * d.recoilRandomness;

        float pitch = d.recoilPitch * k * rise;
        float yaw = d.recoilYaw * k * side;
        float back = d.recoilBack * k * (1f + Random.Range(-0.3f, 0.3f) * d.recoilRandomness);

        // ADS: 銃自体を大きく跳ね上げると、連射で照準(照星)が視界の外へ出て、狙えなくなる。
        // そこで、跳ねのうち adsRecoilGunShare だけを銃の回転にし、残りは視点(カメラ)の跳ねに回す(跳ねの合計は同じ。銃は、構えたまま目の前に残る)
        float gunShare = ads ? d.adsRecoilGunShare : 1f;
        float toView = d.recoilCameraShare + (1f - gunShare);

        // 銃の体: 銃口が上へ(X が負)、左右へ、少し傾き、後ろへ下がる
        recoil.Kick(new Vector3(0f, 0f, -back), new Vector3(-pitch * gunShare, yaw * gunShare, yaw * gunShare * 0.25f),
                    d.recoilSpeed * WeightFrequencyScale(d), d.recoilDamping, d.recoilAttack);

        // 視点: 銃口の跳ねのうち、recoilCameraShare の割合(ADS では、銃に残さなかった分も)だけ、視点も動く
        player.AddCameraRecoil(pitch * toView, yaw * toView);
    }

    // ============================================================
    // 揺れ全体: pos / rot に、反動以外の揺れ(sway + jolt + 呼吸・震え)を返す
    // ============================================================
    private void UpdateMotion(WeaponDef data, float dt, out Vector3 pos, out Vector3 rot)
    {
        float w = WeightFrequencyScale(data);
        float strength = data.swayStrength;
        float adsScale = Mathf.Lerp(1f, data.adsSwayScale, aimBlend);   // 歩き・慣性・視点の、ADS での倍率
        moveSwayDebuffSmooth = Mathf.Lerp(moveSwayDebuffSmooth, condition != null ? condition.MoveSwayScale : 1f, 1f - Mathf.Exp(-dt / 0.3f));

        // ---- 反動: 何もしなければ、バネで戻る ----
        recoil.Step(data.recoilSpeed * w, data.recoilDamping, dt);
        recoil.Limit(0.4f, 20f);

        // ---- 着地・姿勢の変更: 蹴り 1 回 → バネが揺らす ----
        UpdateJolt(data, dt, w);

        // ---- 歩き・慣性・視点・リーン: 目標を計算して、バネで追う ----
        ComputeSwayTarget(data, dt, strength * adsScale * moveSwayDebuffSmooth, out Vector3 targetPos, out Vector3 targetRot);
        float swayDamping = Mathf.Lerp(data.swayDamping, 1f, aimBlend);   // ADS では行き過ぎない(照準が泳がない)
        sway.Chase(targetPos, targetRot, data.swayResponse * w, swayDamping, dt);

        // ---- 呼吸・ふらつき・手の震え ----
        ComputeBreath(data, dt, out Vector3 breathPos, out Vector3 breathRot);

        pos = sway.pos + jolt.pos + breathPos;
        rot = sway.rot + jolt.rot + breathRot;
    }

    private void UpdateJolt(WeaponDef data, float dt, float w)
    {
        bool grounded = player.IsGrounded;
        float scale = Mathf.Lerp(1f, data.adsJoltScale, aimBlend);
        float f = data.joltSpeed * w;

        // 着地: 空中にいた間の、最後の落下速度で強さを決める(5m/秒で、設定の大きさ)
        if (grounded && !wasGrounded)
        {
            float impact = Mathf.Clamp(-lastAirVerticalSpeed, 0f, 12f) / 5f * scale;
            jolt.Kick(new Vector3(0f, -data.landingDipPosition * impact, 0f), new Vector3(data.landingDipRotation * impact, 0f, 0f), f, data.joltDamping);
        }
        if (!grounded) lastAirVerticalSpeed = player.VerticalSpeed;
        wasGrounded = grounded;

        // 立つ・しゃがむ・伏せるの切り替え(ダッシュは姿勢の変更に含めない)
        FpsPlayer.PlayerState stanceNow = player.State == FpsPlayer.PlayerState.Sprint ? FpsPlayer.PlayerState.Stand : player.State;
        if (stanceNow != lastStance)
        {
            lastStance = stanceNow;
            jolt.Kick(new Vector3(0f, -data.stanceDipPosition * scale, 0f), new Vector3(data.stanceDipRotation * scale, 0f, 0f), f, data.joltDamping);
        }

        jolt.Step(f, data.joltDamping, dt);
    }

    /// <summary>
    /// 揺れの目標(位置・回転)。体の動きから決まる:
    ///  歩数 → 1 歩ごとの上下 / 横移動 → 逆向きの遅れと傾き / 加速度 → 慣性 / 空中 → 上下の速さ /
    ///  視点の動き → 逆向きの遅れ / リーンの速さ → 傾き
    /// scale: 揺れ全体 × ADS の倍率 × 負傷などの倍率
    /// </summary>
    private void ComputeSwayTarget(WeaponDef data, float dt, float scale, out Vector3 targetPos, out Vector3 targetRot)
    {
        dt = Mathf.Max(dt, 1e-4f);
        Vector3 lv = player.LocalMoveVelocity;
        lv.y = 0f;
        float speed = lv.magnitude;
        bool grounded = player.IsGrounded;
        float stride = grounded ? Mathf.Clamp01(speed / 5f) : 0f;                       // 歩幅(0 = 止まっている)
        Vector2 dir = speed > 0.05f ? new Vector2(lv.x, lv.z) / speed : Vector2.zero;   // x = 右, y = 前
        float fwd = Mathf.Abs(dir.y), strafe = dir.x;
        float directionScale = dir.y < 0f ? 0.7f : 1f;                                   // 後ろ歩きは小さい

        float stance = 1f;
        switch (player.State)
        {
            case FpsPlayer.PlayerState.Crouch: stance = 0.5f; break;
            case FpsPlayer.PlayerState.Prone: stance = 0.2f; break;
            case FpsPlayer.PlayerState.Sprint: stance = 1.5f; break;
        }
        moveStanceSmooth = Mathf.Lerp(moveStanceSmooth, stance, 1f - Mathf.Exp(-dt / 0.15f));   // 姿勢が変わっても、揺れの大きさが飛ばない
        float amp = data.walkBobPosition * moveStanceSmooth * scale;
        float rotAmp = data.walkBobRotation * moveStanceSmooth * scale;

        // 人間らしさ: 1歩ごとの大きさのばらつきと、左右の足の差
        float h = data.swayHumanness;
        int stepIndex = Mathf.FloorToInt(player.StepPhase);
        if (stepIndex != lastStepIndex)
        {
            lastStepIndex = stepIndex;
            stepVarTarget = 1f + Random.Range(-0.2f, 0.2f) * h;
            footBias = ((stepIndex & 1) == 0 ? 1f : -1f) * 0.2f * h;
        }
        stepVar = Mathf.Lerp(stepVar, stepVarTarget, 1f - Mathf.Exp(-12f * dt));
        footBiasSmooth = Mathf.Lerp(footBiasSmooth, footBias, 1f - Mathf.Exp(-12f * dt));
        float humanAmp = stepVar * (1f + footBiasSmooth);

        // 歩数(足音・カメラの揺れと同じ位相)。足が着く瞬間が鋭く、持ち上がりはなだらか
        float a = player.StepPhase * 2f * Mathf.PI;
        float bob = Mathf.Sin(a) - 0.25f * h * Mathf.Sin(2f * a);
        float bobRot = Mathf.Sin(a - 0.5f * h) - 0.25f * h * Mathf.Sin(2f * (a - 0.5f * h));   // 回転は、位置より少し遅れる

        targetPos = new Vector3(
            -strafe * stride * amp * 0.6f,                                                 // 横移動: 進む向きと反対に遅れる
            bob * amp * stride * (0.6f + 0.4f * fwd) * directionScale * humanAmp,
            -Mathf.Abs(bob) * amp * stride * fwd * 0.3f - dir.y * stride * amp * 0.4f);    // 前へ進むほど、わずかに後ろへ引かれる
        targetRot = new Vector3(
            bobRot * rotAmp * stride * (0.4f + 0.6f * fwd) * directionScale * 0.5f * humanAmp,
            0f,
            -strafe * stride * rotAmp * 0.5f);

        // 慣性: 体から見た加速度。動き出しは後ろ・上へ、止まると前・下へ振られる
        // 動き出しは、加速度が 0 から一気に最大へ跳ぶので、そのまま使うと、銃がビクンと蹴られる。0.12 秒でならして、なめらかに立ち上げる
        Vector3 accelRaw = Vector3.ClampMagnitude((lv - prevLocalMoveVelocity) / dt, 40f);
        prevLocalMoveVelocity = lv;
        accelSmooth = Vector3.Lerp(accelSmooth, accelRaw, 1f - Mathf.Exp(-dt / 0.12f));
        Vector3 accel = accelSmooth;
        // ADS 中は、慣性を別に弱める(adsInertiaScale): 動き出しの加速で、銃が後ろ・上へ振られると、照準がビクンとずれる
        float inertia = data.inertiaDegrees * 0.1f * scale * Mathf.Lerp(1f, data.adsInertiaScale, aimBlend);   // 加速度 1 あたりの度
        targetRot += new Vector3(-accel.z, -accel.x * 0.6f, -accel.x) * inertia;
        targetPos += new Vector3(-accel.x, 0f, -accel.z) * (inertia * 0.004f);

        // 空中: 上昇中は銃が沈み、落下中は浮く
        if (!grounded)
        {
            float vy = Mathf.Clamp(player.VerticalSpeed / 6f, -1f, 1f);
            targetPos.y -= vy * data.walkBobPosition * 0.6f * scale;
            targetRot.x += vy * data.walkBobRotation * 0.3f * scale;
        }

        // 視点の動き: 速く動かすと、銃が逆向きに遅れて振れる。撃っている間は、下向きの動きを無視(反動で上がった銃を、引き戻さない)
        bool firing = FpsInput.FireHeld || Time.time - lastShotTime < 0.15f;
        // 視点を回す速さ(度/秒)で決める。マウスの 1 フレームの移動量ではなく、角速度なので、ゆっくり動かせば、ほとんど振れない
        Vector2 degrees = player != null ? player.EffectiveLookDegrees : Vector2.zero;
        lookRate = Vector2.Lerp(lookRate, degrees / dt, 1f - Mathf.Exp(-dt / 0.05f));   // 細かいマウスの揺れをならす(50 ミリ秒)
        Vector2 look = lookRate / Mathf.Max(data.lookSwayFullSpeed, 1f);
        if (firing && look.y < 0f) look.y = 0f;
        float lookScale = data.lookSway * Mathf.Lerp(1f, data.adsLookSwayScale, aimBlend) * data.swayStrength * moveSwayDebuffSmooth;
        targetRot += new Vector3(Saturate(look.y), -Saturate(look.x), 0f) * lookScale;

        // リーン: 動いている間だけ、リーンの速さに比例して傾く(ADS 中は、傾き(Z)だけ。上下・左右はスコープが目から外れる)
        float lean = player.CurrentLean;
        float leanSpeedNow = (lean - prevLean) / dt;
        prevLean = lean;
        float keepOffAxis = 1f - Mathf.Clamp01(aimBlend);
        Vector3 leanRot = data.leanMotionRotation * (leanSpeedNow * Mathf.Lerp(1f, data.adsLeanMotionScale, aimBlend));
        leanRot.x *= keepOffAxis;
        leanRot.y *= keepOffAxis;
        targetRot += leanRot;

        // 上限(ADS 中は小さく)
        float limit = Mathf.Lerp(1f, 0.3f, aimBlend);
        targetPos = Vector3.ClampMagnitude(targetPos, 0.1f * limit);
        targetRot = Vector3.ClampMagnitude(targetRot, 20f * limit);
    }

    /// <summary>
    /// 呼吸(吸う→吐く。一番下で止まらず、ゆっくり折り返す)・ゆっくりしたふらつき・手の細かな震え。
    /// スタミナが減ると大きく・速くなる。姿勢で小さくなり(伏せが一番)、動いている間は弱まる。
    /// </summary>
    private void ComputeBreath(WeaponDef data, float dt, out Vector3 pos, out Vector3 rot)
    {
        // 呼吸ごとに、深さと長さが少し違う(人間らしさ)。倍率は、一気に変えず、なめらかに近づける
        int breathIndex = Mathf.FloorToInt(breathPhase);
        if (breathIndex != lastBreathIndex)
        {
            lastBreathIndex = breathIndex;
            breathAmpTarget = 1f + Random.Range(-0.25f, 0.25f) * data.swayHumanness;
            breathRateVar = 1f + Random.Range(-0.15f, 0.15f) * data.swayHumanness;
        }
        breathAmpVar = Mathf.Lerp(breathAmpVar, breathAmpTarget, 1f - Mathf.Exp(-dt / 0.8f));
        breathPhase += dt / Mathf.Max(data.breathPeriod, 0.5f) * BreathRateScale * breathRateVar;   // 位相を積分するので、速さが変わっても跳ねない
        float cycle = breathPhase - Mathf.Floor(breathPhase);
        float wave = (BreathWave(cycle) - 0.4f) * 2f;   // おおよそ -0.8〜1.2

        float stance = player.State == FpsPlayer.PlayerState.Prone ? 0.6f
                     : player.State == FpsPlayer.PlayerState.Crouch ? 0.8f : 1f;
        float moving = 1f - 0.7f * Mathf.Clamp01(player.CurrentSpeed / 3f);
        float scaleTarget = SwayFatigueScale * stance * moving * data.swayStrength * breathAmpVar * BreathDebuff;
        // 姿勢・負傷・疲労の倍率は段差で変わる。波が 0 でない位置で変わると、銃が一瞬でずれるので、全体をなめらかに追う
        breathScaleSmooth = breathScaleSmooth < 0f ? scaleTarget : Mathf.Lerp(breathScaleSmooth, scaleTarget, 1f - Mathf.Exp(-dt / 0.25f));
        float adsK = Mathf.Lerp(1f, data.adsBreathScale, aimBlend);

        float amp = data.breathRotation * breathScaleSmooth * adsK;
        float t = Time.time;
        // ゆっくりした不規則なふらつきと、筋肉の細かな震え(ノイズ)
        float driftX = (Mathf.PerlinNoise(t * 0.35f, 3.7f) - 0.5f) * 2f;
        float driftY = (Mathf.PerlinNoise(t * 0.3f, 9.1f) - 0.5f) * 2f;
        float driftV = (Mathf.PerlinNoise(t * 0.45f, 5.3f) - 0.5f) * 2f;
        float drift = data.driftRotation * Mathf.Lerp(1f, 3f, Mathf.Clamp01(Fatigue)) * BreathDebuff * data.swayStrength * adsK;
        // 震えは、疲れたときだけ大きい: 元気なときは 2 割、スタミナ 0 で handTremor いっぱい(緊張・負傷でも増える)
        float tremor = data.handTremor * Mathf.Lerp(0.02f, 1f, Mathf.Clamp01(Fatigue)) * Mathf.Min(BreathDebuff, 2f) * data.swayStrength * Mathf.Lerp(1f, 0.7f, aimBlend);   // 震えは、ADS でも 7 割残す(呼吸・ふらつきの adsBreathScale には従わない)
        float tx = (Mathf.PerlinNoise(t * 6f, 1.3f) - 0.5f) * 2f;
        float ty = (Mathf.PerlinNoise(t * 7.5f, 7.7f) - 0.5f) * 2f;

        // 吸うと銃口が上へ(X が負)
        rot = new Vector3(-wave * amp + driftV * drift * 0.5f + ty * tremor,
                          driftY * drift + tx * tremor,
                          driftX * drift * 0.5f + tx * tremor * 0.5f);
        pos = new Vector3(driftX * drift * 0.0004f, wave * amp * 0.0004f, 0f);   // 0.4mm / 度

        // 心拍の脈動: 緊張が高いと、心拍に合わせて、銃口が小さく上下に脈打つ(ADS で強い)
        if (condition != null) rot.x -= condition.PulseDegreesNow(aimBlend);
    }

    /// <summary>
    /// 呼吸の 1 周期(0〜1)の波形(0〜1): 0.0-0.4 吸う(0→1)、0.4-1.0 吐く(1→0)。
    /// 余弦の山と谷で、吸う・吐くの速さを切り替えるので、速さは途切れない。
    /// </summary>
    private static float BreathWave(float c)
    {
        float g = c < 0.4f ? c / 0.4f * 0.5f : 0.5f + (c - 0.4f) / 0.6f * 0.5f;
        return 0.5f - 0.5f * Mathf.Cos(g * 2f * Mathf.PI);
    }

    private static float Saturate(float value) => (float)System.Math.Tanh(value);
}
