using UnityEngine;

/// <summary>
/// FpsPlayer の、リーン(Q / E)。腰から上を横に曲げる角度、頭を横へ出す量、壁際の制限
/// </summary>
public partial class FpsPlayer
{
    private void HandleLean()
    {
        float target = 0f;
        if (FpsInput.LeanLeftHeld) target = -leanAngle;
        if (FpsInput.LeanRightHeld) target = leanAngle;

        // 武器データに姿勢ごとのリーン速度があればそれを使う
        float speed = leanSpeed;
        var data = weapons != null ? weapons.CurrentWeaponData : null;
        if (data != null)
            speed = stance == PlayerState.Crouch ? data.leanSpeedCrouch : stance == PlayerState.Prone ? data.leanSpeedProne : data.leanSpeedStand;
        // 壁が近いときは、頭が壁に入らないところまで。リーンしている間に壁が近づいたら、急いで戻す
        float limit = LeanWallLimit(target);
        if (limit < 1f)
        {
            target *= limit;
            if (Mathf.Abs(currentLean) > Mathf.Abs(target)) speed *= 4f;
        }
        currentLean = Mathf.MoveTowards(currentLean, target, speed * Time.deltaTime);
    }

    /// <summary>
    /// リーンの向き(target の符号)に、壁があるか。頭(半径 Lean Head Radius の球)を、リーンしていない位置から横へ動かして、
    /// 壁に当たらずに動ける割合(0〜1)。自分の体と、動く物(弾・薬莢)は数えない
    /// </summary>
    private float LeanWallLimit(float target)
    {
        if (!leanWallCheck || Mathf.Approximately(target, 0f) || Mathf.Approximately(leanAngle, 0f)) return 1f;
        float shift = leanFullShift;
        if (shift < 0.01f) return 1f;
        Vector3 dir = transform.right * Mathf.Sign(target / leanAngle);   // 頭が動く横の向き(Lean Angle の符号が、傾く向き)
        Vector3 start = transform.TransformPoint(new Vector3(0f, currentCameraHeight, currentCameraForward));
        int n = Physics.SphereCastNonAlloc(start, leanHeadRadius, dir, leanHits, shift, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float free = shift;
        for (int i = 0; i < n; i++)
        {
            Collider c = leanHits[i].collider;
            if (c.transform.IsChildOf(transform)) continue;
            if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
            free = Mathf.Min(free, leanHits[i].distance);   // 初めから重なっていれば 0
        }
        return Mathf.Clamp01(free / shift);
    }

    /// <summary>
    /// リーンの曲げの倍率を決める: リーンしきったときに、頭が横へ Lean Head Offset だけ出る曲げの角度を、
    /// 関節の位置から探す(角度を半分ずつ絞っていく)。キャラの背の高さや関節の位置が変わっても、頭の出る量は同じ。
    /// eyeNoLean = リーンしていないときの目の位置(足元から)
    /// </summary>
    private void UpdateLeanBendScale(Vector3 eyeNoLean)
    {
        leanBendScale = 1f;
        if (firstPersonBody == null) firstPersonBody = GetComponent<FirstPersonBody>();
        // 壁の判定に使う、リーンしきったときに頭が横へ出る量
        if (!leanBendsBody) leanFullShift = leanOffset;
        else if (leanHeadOffset <= 0f) leanFullShift = LeanHeadShift(eyeNoLean, Mathf.Abs(leanAngle)) + Mathf.Abs(leanExtraOffset);
        if (!leanBendsBody || leanHeadOffset <= 0f || Mathf.Abs(leanAngle) < 0.01f) return;
        float angle = leanMaxBendAngle;
        if (LeanHeadShift(eyeNoLean, angle) > leanHeadOffset)
        {
            float lo = 0f, hi = angle;
            for (int k = 0; k < 18; k++)
            {
                float mid = (lo + hi) * 0.5f;
                if (LeanHeadShift(eyeNoLean, mid) < leanHeadOffset) lo = mid; else hi = mid;
            }
            angle = (lo + hi) * 0.5f;
        }
        leanBendScale = angle / Mathf.Abs(leanAngle);
        dbgLeanBendAngle = angle;
        dbgLeanHeadShift = LeanHeadShift(eyeNoLean, angle);
        leanFullShift = dbgLeanHeadShift + Mathf.Abs(leanExtraOffset);
    }

    /// <summary>腰から上を、合計 total 度だけ横に曲げたときに、頭(目)が横へ出る量(m)。曲げ方はカメラ・体と同じ</summary>
    private float LeanHeadShift(Vector3 eyeNoLean, float total)
    {
        LoadSpinePivots(eyeNoLean, leanPivots);
        Vector3 eye = Vector3.zero;
        for (int i = 0; i < leanPivots.Length; i++)
        {
            Quaternion r = BendRotation(0f, total * leanSpineShares[i]);
            Vector3 p = leanPivots[i];
            for (int j = i + 1; j < leanPivots.Length; j++) leanPivots[j] = p + r * (leanPivots[j] - p);
            eye = p + r * (eye - p);
        }
        return Mathf.Abs(eye.x);
    }

    /// <summary>
    /// 背骨の関節一つの曲げ(プレイヤーから見た回転)。pitch = 上下の曲げ(度、体の右の向きが軸)、lean = リーンの横曲げ(度、体の前の向きが軸)。
    /// 体のモデルの骨(FirstPersonBody)も、これと同じ回転で曲げる
    /// </summary>
    public static Quaternion BendRotation(float pitch, float lean)
    {
        return Quaternion.AngleAxis(lean, Vector3.forward) * Quaternion.AngleAxis(pitch, Vector3.right);
    }

    /// <summary>
    /// リーンで、背骨の4つの関節(腹・胸・胸の上・首)を横に曲げる角度(度。カメラの傾きと同じ向き)。
    /// リーンの角度を Lean Spine Shares で配る。Lean Bends Body がオフなら 0。カメラ(SpineHeadOffset)と体のモデル(FirstPersonBody)が使う
    /// </summary>
    public void GetLeanBendAngles(float[] angles)
    {
        // 倍率(Lean Head Offset から決める)を掛けても、向きは currentLean のまま(Lean Angle の符号が、傾く向き)
        for (int i = 0; i < 4; i++) angles[i] = leanBendsBody ? currentLean * leanBendScale * leanSpineShares[i] : 0f;
    }
}
