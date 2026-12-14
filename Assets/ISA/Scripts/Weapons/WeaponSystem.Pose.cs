using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// WeaponSystem の、銃の構え(照準の目印、ADS・頬付け、反動、揺れ、ずれ、リーン、サイトまでの距離)
/// </summary>
public partial class WeaponSystem
{
    /// <summary>照準の目印を探す。照準器の SightPoint → 武器の SightPoint → スコープ付きなら ScopeLens の順。</summary>
    private void ResolveSight()
    {
        var d = CurrentWeaponData;
        hasSight = false;
        sightLocal = Vector3.zero;
        sightMark = null;

        SightSource = "なし";
        // 光学機器(アタッチメント)の照準の目印を先に使う。無ければ、武器自体の目印(アイアンサイトなど)
        Transform t = FindInAttachments("SightPoint");
        string source = "SightPoint(アタッチメント)";
        if (t == null && d.usePipScope) { t = FindInAttachments("ScopeLens"); source = "ScopeLens(アタッチメントのスコープのレンズ)"; }
        if (t == null) { t = FindDeep(WeaponTransform, "SightPoint"); source = "SightPoint(子オブジェクト)"; }
        if (t == null && d.usePipScope) { t = FindDeep(WeaponTransform, "ScopeLens"); source = "ScopeLens(スコープのレンズ)"; }
        if (t != null)
        {
            sightLocal = WeaponTransform.InverseTransformPoint(t.position);   // スケールを含めた、武器ローカルの位置
            sightMark = t;
            hasSight = true;
            SightSource = source;
        }
    }

    /// <summary>
    /// mark の位置を、root から見た位置にする。親をたどって、ローカルの値だけで計算する
    /// (ワールド座標を通すと、原点から遠い場所では細かい誤差が出て、ADS の位置・スコープの映像が震える)
    /// </summary>
    private static Vector3 LocalPointIn(Transform mark, Transform root)
    {
        Vector3 p = Vector3.zero;
        for (Transform t = mark; t != null && t != root; t = t.parent)
            p = t.localPosition + t.localRotation * Vector3.Scale(t.localScale, p);
        return p;
    }

    /// <summary>
    /// ADS の武器の位置。左右・上下は、照準の目印が目の正面に来るように計算で決める。前後は、腰だめの Z + Ads Forward Position Offset。
    /// 自動合わせがオフ、または目印が無いときは、手動の adsPosition を使う。
    /// </summary>
    private Vector3 AdsPosition(WeaponDef data)
    {
        var aim = data.aimOffset;
        if (!data.autoAlignAds || !hasSight) return aim.adsPosition;
        if (sightMark != null) sightLocal = LocalPointIn(sightMark, WeaponTransform);   // 再生中に目印を動かしても、すぐ効く

        // 目の位置(武器の親から見て)。武器の親がカメラ自身なら原点
        Vector3 eye = HolderIsCamera ? Vector3.zero : player.CameraRestPosition - holderLocalPosition;
        Quaternion q = Quaternion.Euler(aim.adsRotationOffset);
        Vector3 sight = q * (sightLocal * data.weaponScale);   // 武器の原点から照準の目印まで(武器の親から見て)
        // 前後: 腰だめの Z から Ads Forward Position Offset だけ前(PageUp/PageDown で実行中に変えられる)。照準器を替えても、銃は動かない
        float z = aim.hipPosition.z + AdsForwardOffset;
        // 左右・上下: 照準の目印が、目の正面(Ads Sight Offset だけずらした所)に来る
        Vector3 pos = new Vector3(eye.x + data.adsSightOffset.x - sight.x, eye.y + data.adsSightOffset.y - sight.y, z);
        adsEyeToSight = pos.z + sight.z - eye.z;   // 頬付け前の目から照準の目印まで(頭が照準器の距離へ前後する量の計算に使う)
        return pos;
    }

    /// <summary>
    /// 腰だめと ADS の間の、武器の位置(カメラから見た位置)。
    /// 腰だめから ADS までの動き(ADS の位置 − 腰だめの位置)を、銃の動き(Ads Gun Share の割合)と、頭の動き(残り)に分ける。
    /// 頭(カメラ)が動いた分は、武器から差し引く(武器はカメラの子なので、そのままだと一緒に動いてしまう)。
    /// こうすると、体から見た銃は、銃の分だけ(初期値では上へだけ)動き、照準は、頭が寄り切ったところで目の正面に来る。
    /// </summary>
    private Vector3 AimPosition(WeaponDef data, float eased, bool ads, float dt)
    {
        Vector3 hip = data.aimOffset.hipPosition;
        Vector3 adsPos = AdsPosition(data);

        // 頭が受け持つ動き(カメラが動く向きと量)。左右・上下は、銃が受け持たない残り。前後は Ads Head Forward で決める。
        // 上限を超える分は、銃が受け持つ
        // 照準器(Is Optic)を付けているとき: 前後は、銃は動かさず、頭が照準器のアイレリーフまで前後する(上限つき)
        // 照準器(Is Optic のアイレリーフ / Is Iron の Iron Sight Distance)で覗くとき: 前後は、銃は動かさず、頭がその距離まで前後する
        float eyeDistance = data.autoAlignAds && hasSight ? SightEyeDistance : -1f;
        Vector3 head = new Vector3(
            (1f - Mathf.Clamp01(data.adsGunShare.x)) * (hip.x - adsPos.x),
            (1f - Mathf.Clamp01(data.adsGunShare.y)) * (hip.y - adsPos.y),
            0f);
        if (head.magnitude > data.adsHeadMaxMove) head = head.normalized * Mathf.Max(data.adsHeadMaxMove, 0f);
        Vector3 gun = (adsPos - hip) + head;   // 銃が受け持つ動き(体から見て)
        if (eyeDistance >= 0f)
        {
            // 照準器が推奨の位置にあるときの、照準までの距離(頬付け前の目から)− 照準器の距離 = 頭を前へ出す量。
            // 銃は前後に動かないので、推奨の位置なら、照準とカメラの距離が照準器の距離になる。
            // レールの上でずらしても、頭はそのまま(照準器を替えたときだけ変わる)。ずらした分、目から遠く(近く)なる
            head.z = adsEyeToSight - SightRailShiftFromRecommended - eyeDistance;
        }
        DebugSightEyeDistance = eyeDistance;
        // 照準器が無ければ、頭は前後に動かない(銃の前後の位置のまま覗く)

        // 頭の動きの速さ: 銃が構え終わるまでの時間(大きな動き Ads In/Out Time + 微調整までの間 + 微調整の時間)をかけて、
        // 0〜1 を進む(× Ads Head Time Scale)。
        // 最初の Ads Head Start の割合は動かさない(構えるときは、銃が上がってから頭が寄る。下ろすときは、頭が先に戻る)
        float headTime = (AimMoveTime(data, ads) + Mathf.Max(data.adsCorrectionDelay, 0f) + Mathf.Max(data.adsCorrectionTime, 0f))
                         * Mathf.Max(data.adsHeadTimeScale, 0.1f);
        headProgress = Mathf.MoveTowards(headProgress, ads ? 1f : 0f, dt / headTime);
        float headWeight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(data.adsHeadStart, 1f, headProgress));
        AdsHeadWeight = headWeight;
        AdsHeadTarget = head * headWeight;

        // 実際にカメラを動かした量(FpsPlayer が、前のフレームの目標で動かしている)を差し引く
        Vector3 applied = player != null ? player.AppliedAdsHeadOffset : Vector3.zero;
        return hip + gun * eased - applied;
    }

    /// <summary>回転の軸に使う、実際の軸の位置(武器のローカル座標)。ストックの端 + rotationPivot</summary>
    private Vector3 EffectivePivot
    {
        get
        {
            var d = CurrentWeaponData;
            Vector3 p = d.rotationPivot;
            if (d.pivotAtStock) p += autoPivot + new Vector3(0f, 0f, d.stockPivotInset);
            return p;
        }
    }

    /// <summary>銃モデルの一番後ろ(ローカルZが最小)の位置。ストック側を軸にして銃口を振る、肩構えの軸に使う。</summary>
    private Vector3 ComputeStockPivot()
    {
        float minZ = float.MaxValue;
        foreach (Renderer r in WeaponTransform.GetComponentsInChildren<Renderer>())
        {
            if (r.name == "ScopeLens") continue;                       // レンズ板は軸の計算に使わない
            Bounds b;
            if (r is MeshRenderer mr && mr.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null) b = mf.sharedMesh.bounds;
            else if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null) b = smr.sharedMesh.bounds;
            else continue;

            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 local = WeaponTransform.InverseTransformPoint(r.transform.TransformPoint(corner));
                if (local.z < minZ) minZ = local.z;
            }
        }
        return minZ == float.MaxValue ? Vector3.zero : new Vector3(0f, 0f, minZ);
    }

    // ============================================================
    // ビューモデルの姿勢(構え + 揺れ + 反動 + ずれ)。反動・揺れの中身は WeaponSystem.Motion.cs
    // ============================================================
    private void UpdatePose()
    {
        var data = CurrentWeaponData;
        float dt = Time.deltaTime;
        bool ads = player.IsAiming;

        UpdateAimBlend(data, ads, dt);
        UpdateSightDistanceInput(data, dt);
        UpdateMotion(data, dt, out Vector3 motionPos, out Vector3 motionRot);
        UpdateAimError(data, ads, dt);

        // 構えの基本ポーズ
        var aim = data.aimOffset;
        // S 字のならしは UpdateAimBlend の2段構えがすでにやっているので、ここでは何もかけない。
        // 行き過ぎで 0〜1 の外に出た値もそのまま使う: ADS で 1 を超えると構えを越え、下ろすとき 0 を下回ると腰だめを越える
        float eased = aimBlendRaw;
        Vector3 pos = AimPosition(data, eased, ads, dt);
        Vector3 rot = Vector3.LerpUnclamped(aim.hipRotationOffset, aim.adsRotationOffset, eased);
        Vector3 baseRot = rot;   // 揺れ・反動の回転を足す前の、基本の向き

        pos += motionPos + recoil.pos + aimErrPos;
        rot += motionRot + recoil.rot + aimErrRot;

        // 回転の軸: 揺れ・反動の回転が、武器の原点ではなく rotationPivot を軸に回るようにする。
        // 軸の点が、基本の向きのときの位置から動かないよう、位置を補正する。
        Vector3 pivot = EffectivePivot * data.weaponScale;
        if (pivot != Vector3.zero)
            pos += Quaternion.Euler(baseRot) * pivot - Quaternion.Euler(rot) * pivot;

        WeaponTransform.localPosition = pos;
        WeaponTransform.localRotation = Quaternion.Euler(rot);
        lastPosePos = pos;
        lastPoseRot = rot;
        lastBaseRot = baseRot;
    }

    /// <summary>PageUp / PageDown で ADS の銃の前後の位置を変える。押している間、ゆっくり動き続ける(1 秒に 5cm。Shift で 5 倍速)</summary>
    private void UpdateSightDistanceInput(WeaponDef data, float dt)
    {
        float direction = (FpsInput.SightDistanceUpHeld ? 1f : 0f) - (FpsInput.SightDistanceDownHeld ? 1f : 0f);
        if (direction == 0f) return;
        if (adsForwardRuntime < 0f) adsForwardRuntime = data.adsForwardPositionOffset;
        float speed = 0.05f * (FpsInput.SprintHeld ? 5f : 1f);
        adsForwardRuntime = Mathf.Clamp(adsForwardRuntime + direction * speed * dt, 0.01f, 0.6f);
        adsForwardToastUntil = Time.time + 1.5f;
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || Time.time > adsForwardToastUntil || CurrentWeaponData == null) return;
        var style = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        style.normal.textColor = Color.white;
        float diff = (AdsForwardOffset - CurrentWeaponData.adsForwardPositionOffset) * 100f;
        string text = $"ADS の前後の位置 {AdsForwardOffset * 100f:F1} cm  (設定値 {CurrentWeaponData.adsForwardPositionOffset * 100f:F1} cm / {diff:+0.0;-0.0;0.0})";
        var rect = new Rect(0f, Screen.height * 0.72f, Screen.width, 28f);
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), text, style);
        GUI.color = Color.white;
        GUI.Label(rect, text, style);
    }

    /// <summary>銃の重さによるバネの速さの倍率。重いほど遅い(3.4kg で 1)</summary>
    private static float WeightFrequencyScale(WeaponDef data)
    {
        return Mathf.Sqrt(3.4f / Mathf.Max(data.weaponWeight, 0.1f));
    }

    /// <summary>ADS の出入りの大きな動きにかかる時間(秒)。姿勢ごとの速さ(adsSpeed*。立ち 10 を基準)で、しゃがみ・伏せは遅くなる</summary>
    private float AimMoveTime(WeaponDef data, bool ads)
    {
        float stanceSpeed = player.State == FpsPlayer.PlayerState.Crouch ? data.adsSpeedCrouch
                          : player.State == FpsPlayer.PlayerState.Prone ? data.adsSpeedProne : data.adsSpeedStand;
        float scale = ads && condition != null ? condition.AdsTimeScale : 1f;   // サプレッション中は、ADS に入るのが遅い
        return Mathf.Max((ads ? data.adsInTime : data.adsOutTime) * scale * 10f / Mathf.Max(stanceSpeed, 0.5f), 0.02f);
    }

    /// <summary>
    /// ADS の出入り(0 = 腰だめ, 1 = ADS)の大きな動き。行き過ぎ(バネ)はなく、動き出しも止まりも、なめらか。
    /// 2段構え: 1段目で目標(0 か 1)を臨界減衰でならし、2段目でそれを追う。動き出しの加速がゼロから始まる。
    /// 人らしい『着地のずれ』と『微調整』は、UpdateAimError が別に足す。
    /// </summary>
    private void UpdateAimBlend(WeaponDef data, bool ads, float dt)
    {
        float target = ads ? 1f : 0f;
        float time = AimMoveTime(data, ads);
        float stageError = aimStage - target;
        Spring.Step(ref stageError, ref aimStageVel, 2f / (time * 0.6f) / (2f * Mathf.PI), 1f, dt);
        aimStage = target + stageError;

        float error = aimBlendRaw - aimStage;
        Spring.Step(ref error, ref aimBlendVel, 2f / time / (2f * Mathf.PI), 1f, dt);
        aimBlendRaw = aimStage + error;
        aimBlend = Mathf.Clamp01(aimBlendRaw);
    }

    /// <summary>
    /// 人は一発で照準を合わせられない。大きく動かし、少しずれた位置に着き、短い間のあと、ゆっくり微調整する。
    ///  1. 切り替えた瞬間に、着地のずれを決める: 動いてきた向きへの行き過ぎ + ランダムな位置・向きのずれ
    ///  2. 大きな動きの進み具合に合わせて、ずれが現れる(着地)
    ///  3. 着いて少し間をおいてから、ずれをなめらかに 0 へ戻す(微調整)
    /// ずれは必ず 0 に戻るので、落ち着いた後の照準は正確。
    /// </summary>
    private void UpdateAimError(WeaponDef data, bool ads, float dt)
    {
        if (ads != lastAdsForError)
        {
            lastAdsForError = ads;
            var aim = data.aimOffset;
            Vector3 travel = ads ? AdsPosition(data) - aim.hipPosition : aim.hipPosition - AdsPosition(data);   // 動いていく向き
            float overshoot = (ads ? data.adsInOvershoot : data.adsOutOvershoot) * Random.Range(0.6f, 1.4f);
            Vector3 rp = ads ? data.adsInRandomError : data.adsOutRandomError;
            Vector3 rr = ads ? data.adsInRotationError : data.adsOutRotationError;
            // ずれの大きさは、これから動く量に合わせる(途中で切り替えたときは、動く量が少ないので、ずれも小さい)。
            // 連打で、毎回いっぱいのずれが出て、銃がブルブルするのを防ぐ
            float remaining = ads ? 1f - aimBlend : aimBlend;
            aimErrGoalPos = (travel * overshoot + new Vector3(Random.Range(-1f, 1f) * rp.x, Random.Range(-1f, 1f) * rp.y, Random.Range(-1f, 1f) * rp.z)) * remaining;
            aimErrGoalRot = new Vector3(Random.Range(-1f, 1f) * rr.x, Random.Range(-1f, 1f) * rr.y, Random.Range(-1f, 1f) * rr.z) * remaining;
            // 今出ているずれを引き継ぐ: 新しい動きは、今のずれから始まり、動くにつれて新しいずれへ移る(途切れない)
            aimErrCarryPos = aimErrPos;
            aimErrCarryRot = aimErrRot;
            aimErrStartBlend = aimBlend;
            aimErrIsIn = ads;
            aimErrTime = 0f;
            aimErrScale = 1f; aimErrScaleVel = 0f; aimErrStage = 1f; aimErrStageVel = 0f;
        }

        // 微調整: 着いて(大きな動きが終わって)少し間をおいたら、ずれを 0 へ戻す。2段構えのなめらかな動き
        aimErrTime += dt;
        float correctStart = AimMoveTime(data, aimErrIsIn) + data.adsCorrectionDelay;
        float scaleTarget = aimErrTime > correctStart ? 0f : 1f;
        float T = Mathf.Max(data.adsCorrectionTime, 0.02f);
        float e1 = aimErrStage - scaleTarget;
        Spring.Step(ref e1, ref aimErrStageVel, 2f / (T * 0.6f) / (2f * Mathf.PI), 1f, dt);
        aimErrStage = scaleTarget + e1;
        float e2 = aimErrScale - aimErrStage;
        Spring.Step(ref e2, ref aimErrScaleVel, 2f / T / (2f * Mathf.PI), 1f, dt);
        aimErrScale = aimErrStage + e2;

        // ずれは、切り替えてからの動きの進み具合(切り替えた位置から着く位置まで、0→1)に合わせて、前のずれから新しいずれへ移る
        float span = (aimErrIsIn ? 1f : 0f) - aimErrStartBlend;
        float progress = Mathf.Abs(span) > 1e-3f ? Mathf.Clamp01((aimBlend - aimErrStartBlend) / span) : 1f;
        Vector3 posTarget = aimErrCarryPos * (1f - progress) + aimErrGoalPos * (aimErrScale * progress);
        Vector3 rotTarget = aimErrCarryRot * (1f - progress) + aimErrGoalRot * (aimErrScale * progress);

        // 切り替えの直後に値が飛ばないよう、すばやくなめらかに追わせる
        float f = 2f / 0.07f / (2f * Mathf.PI);
        Vector3 pe = aimErrPos - posTarget, re = aimErrRot - rotTarget;
        Spring.Step(ref pe, ref aimErrPosVel, f, 1f, dt);
        Spring.Step(ref re, ref aimErrRotVel, f, 1f, dt);
        aimErrPos = posTarget + pe;
        aimErrRot = rotTarget + re;
    }
}
