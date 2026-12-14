using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// WeaponSystem の、射撃(射撃モード、撃てるか、弾・ゼロイン、マズルフラッシュ・光、薬莢)
/// </summary>
public partial class WeaponSystem
{
    // ============================================================
    // 射撃
    // ============================================================
    private void CycleFireMode()
    {
        var modes = CurrentWeaponData.availableModes;
        if (modes == null || modes.Length <= 1) return;
        modeIndex = (modeIndex + 1) % modes.Length;
        CurrentFireMode = modes[modeIndex];
        burstRemaining = 0;
        PlayHandling(CurrentWeaponData.selectorSound);
        if (parts != null) parts.SetFireMode(CurrentFireMode, false);   // セレクターを回す
    }

    private bool CanShoot =>
        State == WeaponState.Idle && HasAmmo
        && player.State != FpsPlayer.PlayerState.Sprint
        && Time.time - lastSprintTime >= CurrentWeaponData.sprintToFireDelay   // ダッシュ直後は構え直すまで撃てない
        && !player.IsChangingStance;

    private void HandleShooting()
    {
        var data = CurrentWeaponData;
        // 弾が無いのに引き金を引いた「カチッ」
        if (FpsInput.FirePressed && burstRemaining == 0 && State == WeaponState.Idle && !HasAmmo
            && player.State != FpsPlayer.PlayerState.Sprint)
            PlayHandling(data.dryFireSound);
        bool ready = Time.time >= nextFireTime && CanShoot;

        if (burstRemaining > 0)
        {
            if (!CanShoot) { burstRemaining = 0; return; }
            if (ready) { Shoot(); burstRemaining--; }
            return;
        }

        switch (CurrentFireMode)
        {
            case FireMode.FullAuto:
                if (ready && FpsInput.FireHeld) Shoot();
                break;
            case FireMode.SemiAuto:
                if (ready && FpsInput.FirePressed) Shoot();
                break;
            case FireMode.Burst:
                if (ready && FpsInput.FirePressed) { Shoot(); burstRemaining = Mathf.Max(data.burstCount - 1, 0); }
                break;
        }
    }

    private void Shoot()
    {
        var data = CurrentWeaponData;

        nextFireTime = Time.time + data.FireInterval;
        lastShotTime = Time.time;
        shotCount++;

        // 薬室の弾を撃ち、ボルトが次の弾を薬室へ送る(マガジンが空なら、ボルトが後ろで止まる)。
        // ボルトの動き・音は、WeaponInstance の Fired イベント(WireInstance)が行う
        AmmoTypeDef fired = null;
        if (inst != null) inst.FireRound(out fired);

        ApplyRecoil();
        PlayMuzzleEffects();
        SpawnBullet(fired);
        EjectShell();
        player.TriggerAnim("Fire");
        OnWeaponFired?.Invoke();
    }

    // ============================================================
    // マズルフラッシュの光
    // ============================================================
    private void CreateMuzzleLight()
    {
        muzzleLight = null;
        if (!CurrentWeaponData.muzzleLight) return;

        var go = new GameObject("MuzzleLight");
        go.transform.SetParent(firePoint != null ? firePoint : WeaponTransform, false);
        go.transform.localPosition = Vector3.forward * CurrentWeaponData.muzzleLightForwardOffset;   // 銃口より前に置く(銃身に近いと、手前の部品だけ強く光る)
        muzzleLight = go.AddComponent<Light>();
        muzzleLight.type = LightType.Point;
        muzzleLight.shadows = CurrentWeaponData.muzzleLightShadows ? LightShadows.Soft : LightShadows.None;   // 影なしだと、部品のすき間や裏側にも光が回り込む
        muzzleLight.lightUnit = UnityEngine.Rendering.LightUnit.Lumen;   // HDRP は、光の強さを、物理単位で指定する
        muzzleLight.enabled = false;
    }

    private void FlashMuzzleLight()
    {
        if (muzzleLight == null) return;
        var data = CurrentWeaponData;
        muzzleLight.color = data.muzzleLightColor;
        muzzleLight.range = data.muzzleLightRange;
        muzzleLight.intensity = data.muzzleLightLumens * Random.Range(0.8f, 1.2f);   // 毎回少し明るさを変える
        muzzleLight.enabled = true;
        muzzleLightOffTime = Time.time + data.muzzleLightDuration;
    }

    // ============================================================
    // 薬莢
    // ============================================================
    private void EjectShell()
    {
        var data = CurrentWeaponData;
        if (!data.ejectShells) return;

        // 出る位置: EjectionPort があればそこ、なければ銃の右側
        Vector3 pos = ejectionPort != null ? ejectionPort.position : WeaponTransform.position + WeaponTransform.right * 0.04f;
        Quaternion rot = WeaponTransform.rotation * Quaternion.Euler(0f, 0f, 90f);   // 横倒しで飛ぶ

        // 薬莢は使い回す(Pool)。数が Shell Max Count を超えたら、いちばん古い薬莢を使い回す
        GameObject shellSource = data.shellPrefab != null ? data.shellPrefab : DefaultShellTemplate(data);
        GameObject shell = Pool.Spawn(shellSource, pos, rot, data.shellLifetime, data.shellMaxCount);

        var rb = shell.GetComponent<Rigidbody>();
        if (rb == null) rb = shell.AddComponent<Rigidbody>();
        rb.mass = 0.012f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        // 武器から見て 右・上・前 に飛ばし、プレイヤーの移動速度も引き継ぐ
        Vector3 local = data.shellEjectVelocity;
        local += Vector3.Scale(local, Random.insideUnitSphere) * data.shellEjectRandomness;
        Vector3 inherit = GetComponent<CharacterController>() != null ? GetComponent<CharacterController>().velocity : Vector3.zero;
        rb.linearVelocity = WeaponTransform.TransformDirection(local) + inherit;
        rb.angularVelocity = Random.onUnitSphere * data.shellSpin;

        // 自分の体や武器とはぶつからない
        foreach (Collider shellCol in shell.GetComponentsInChildren<Collider>())
            foreach (Collider own in ownColliders)
                if (own != null) Physics.IgnoreCollision(shellCol, own);

        var casing = shell.GetComponent<ShellCasing>();
        if (casing == null) casing = shell.AddComponent<ShellCasing>();
        casing.dropClips = null;   // 薬莢の落下音は鳴らさない(武器データの Shell Drop Clips は使わない)
    }

    // 簡易な薬莢のひな形(大きさごとに一つ。見えない。Pool がこれを複製して使い回す)
    private static readonly Dictionary<Vector2, GameObject> shellTemplates = new Dictionary<Vector2, GameObject>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetShellTemplates() => shellTemplates.Clear();

    private static GameObject DefaultShellTemplate(WeaponDef data)
    {
        if (shellTemplates.TryGetValue(data.shellSize, out GameObject t) && t != null) return t;
        t = CreateDefaultShell(Vector3.zero, Quaternion.identity, data);
        t.name = "ShellTemplate";
        t.SetActive(false);
        shellTemplates[data.shellSize] = t;
        return t;
    }

    private static GameObject CreateDefaultShell(Vector3 pos, Quaternion rot, WeaponDef data)
    {
        GameObject shell = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        shell.name = "Shell";
        shell.transform.SetPositionAndRotation(pos, rot);
        // Unity の Cylinder は高さ2・直径1なので、それに合わせて縮める
        shell.transform.localScale = new Vector3(data.shellSize.x, data.shellSize.y * 0.5f, data.shellSize.x);

        var renderer = shell.GetComponent<Renderer>();
        var mat = renderer.material;
        mat.color = new Color(0.78f, 0.6f, 0.25f);   // 真鍮色
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.9f);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.6f);
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return shell;
    }

    private void PlayMuzzleEffects()
    {
        var data = CurrentWeaponData;
        Vector3 muzzle = firePoint != null ? firePoint.position : WeaponTransform.position;

        if (data.muzzleFlash != null)
        {
            // 使い回す(Pool)。出すたびに最初から再生し、出し終わったらしまう
            Pool.Spawn(data.muzzleFlash.gameObject, muzzle, firePoint != null ? firePoint.rotation : WeaponTransform.rotation);
        }
        // 銃声は、銃声の係(GunshotAcoustics)が鳴らす。自分の銃なので、位置なし・遅れなし。こだまと残響も、係が足す
        Vector3 muzzleDirection = firePoint != null ? firePoint.forward : WeaponTransform.forward;   // 銃口の向き(前の壁ほど、強く返る)
        GunshotAcoustics.Play(muzzle, muzzleDirection, data, true);
        // 撃つ人の耳には、機関部の金属音も聞こえる
        if (data.mechanicalSounds != null && data.mechanicalSounds.Length > 0)
        {
            AudioClip mech = data.mechanicalSounds[Random.Range(0, data.mechanicalSounds.Length)];
            if (mech != null) mechSfx.PlayOneShot(mech, data.mechanicalVolume);
        }
        SoundEvents.Emit(muzzle, data.gunshotHearingRadius * data.hearingLoudness, gameObject, SoundKind.Gunshot);
        FlashMuzzleLight();
    }

    /// <summary>
    /// 銃の軸に沿って distance 先の、軸から height だけ上の点に、重力 g(正の値)で落ちながら届くための、
    /// 軸からの仰角(度。低い弾道のほう)。届かないときは、直線で向ける角度。
    /// </summary>
    private static float SolveElevationDegrees(float distance, float height, float speed, float g)
    {
        float direct = Mathf.Atan2(height, distance);
        if (g <= 0f) return direct * Mathf.Rad2Deg;

        float v2 = speed * speed;
        float disc = v2 * v2 - g * (g * distance * distance + 2f * height * v2);
        if (disc < 0f) return direct * Mathf.Rad2Deg;

        return Mathf.Atan((v2 - Mathf.Sqrt(disc)) / (g * distance)) * Mathf.Rad2Deg;
    }

    private void SpawnBullet(AmmoTypeDef ammoType)
    {
        var data = CurrentWeaponData;
        if (data.bulletPrefab == null) return;

        Vector3 pos = firePoint != null ? firePoint.position : WeaponTransform.position;
        Quaternion muzzleRot = firePoint != null ? firePoint.rotation : WeaponTransform.rotation;

        // ゼロイン: 銃口の向きを MOA(1/60度) だけ上・横へ補正する。武器ローカルの軸で回すので、どこを向いても正しく効く
        Quaternion zeroing = Quaternion.Euler(-data.zeroingVerticalMOA / 60f, data.zeroingHorizontalMOA / 60f, 0f);
        Quaternion baseRot = muzzleRot;

        // 自動ゼロイン(上下): 銃口の向きを基準にして(銃の反動・スウェイはそのまま弾道に出る)、
        // 「銃口から見た、カメラの中心線の高さ」と弾の落下から、上下の補正角だけを計算して足す。
        // 左右とレティクルとのずれは、MOA の手動補正で合わせる。
        Camera eyeCam = player.PlayerCamera;
        if (data.autoZeroing && eyeCam != null && data.bulletSpeed > 1f)
        {
            Vector3 muzzleUp = muzzleRot * Vector3.up;
            // 銃口から見た照準線の高さ(サイトハイト)。ADS のときの値を基準にして、腰だめでも同じ補正角を使う。
            // 照準の目印があれば、銃に固定された値。無ければ、ADS で撃ったときのカメラの高さを覚えておく(最初は 6cm)
            float sightHeight;
            if (hasSight) sightHeight = Vector3.Dot(WeaponTransform.TransformPoint(sightLocal) - pos, muzzleUp);
            else
            {
                if (aimBlend > 0.95f) adsSightHeight = Vector3.Dot(eyeCam.transform.position - pos, muzzleUp);
                sightHeight = adsSightHeight;
            }
            float gravity = -Physics.gravity.y * data.bulletGravityMultiplier;
            float tilt = Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow((muzzleRot * Vector3.forward).y, 2f)));   // 銃が傾いているほど、銃の軸に垂直な重力は小さい
            float elevation = SolveElevationDegrees(Mathf.Max(data.zeroDistance, 1f), sightHeight,
                data.AverageBulletSpeed(Mathf.Max(data.zeroDistance, 1f)), gravity * tilt);   // 空気抵抗で遅くなる分は、平均の速さで見込む
            baseRot = muzzleRot * Quaternion.Euler(-elevation, 0f, 0f);
        }

        Quaternion rot = baseRot * zeroing;
        Vector3 dir = rot * Vector3.forward;

        GameObject bullet = Pool.Spawn(data.bulletPrefab, pos, rot, data.bulletLifeTime);   // 使い回す(Pool)。Bullet Life Time 秒でしまう
        // 自分の体や武器とはぶつからない(伏せ・リーンで、銃口が体の近くにあるとき)
        if (ownColliders != null)
            foreach (Collider bulletCol in bullet.GetComponentsInChildren<Collider>())
                foreach (Collider own in ownColliders)
                    if (own != null) Physics.IgnoreCollision(bulletCol, own);
        var rb = bullet.GetComponent<Rigidbody>();
        float velocityScale = ammoType != null ? ammoType.velocityMultiplier : 1f;   // 弾種ごとの初速
        if (rb != null) rb.linearVelocity = dir * (data.bulletSpeed * velocityScale);

        var projectile = bullet.GetComponent<Projectile>();
        if (projectile != null)
        {
            projectile.severity = AmmoLevel.Severity(data.ammoLevel) * (ammoType != null ? ammoType.damageMultiplier : 1f);   // 弾薬のレベルと弾種で、傷の重さが決まる
            projectile.gravityMultiplier = data.bulletGravityMultiplier;
            projectile.dragPerMeter = data.BulletDragPerMeter;   // 空気抵抗で遅くなる
            projectile.owner = gameObject;   // 自分の弾は、自分のサプレッションに効かない
            projectile.crackSound = data.crackSound;   // ほかの人の耳の近くを通ったときの衝撃波の音
            projectile.weapon = data;   // 跳弾の決まり
        }
        // 曳光弾の光の筋(弾は使い回すので、前に付けたものがあれば、それを使い直す)
        var tracer = bullet.GetComponent<BulletTracer>();
        // 曳光弾は、何発かに 1 発(Tracer Interval)。持ち替えても、撃った数は数え続ける
        tracerRoundCounter++;
        bool isTracer = (data.tracer && (data.tracerInterval <= 1 || tracerRoundCounter % data.tracerInterval == 0))
                        || (ammoType != null && ammoType.tracer);   // 曳光弾の弾種は、毎発光る
        if (isTracer)
        {
            if (tracer == null) tracer = bullet.AddComponent<BulletTracer>();
            tracer.Init(pos, data);
        }
        else if (tracer != null)
        {
            tracer.Hide();
        }
    }
}
