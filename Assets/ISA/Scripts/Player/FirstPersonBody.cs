using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 一人称で、自分の体と腕を見せる。
///  - 頭を消す(カメラが頭の中に入って、内側が見えないように)。頭まわりのメッシュ(頭・ヘルメット・ゴーグルなど)を「影だけ描く」にするので、
///    自分の画面には映らず、影には頭が残る。マルチでは、ほかの人のパソコンでは、この体は普通に描かれるので、頭も映る
///  - 視点の上下に合わせて、背骨を傾ける(下を見ると、胸と腕が下がる)
///  - 両腕を、武器の握り位置へ、IK(関節を目標へ合わせる計算)で届かせる
///  - 坂道・段差で、両足を地面に付ける(足の IK。低いほうの足が届くように、腰を下げる)
/// アニメーションの再生後(LateUpdate)に動くので、アニメが何であっても、腕は武器を握る。
/// FpsPlayer が、再生開始時に自動で付ける。
/// </summary>
[DefaultExecutionOrder(200)]   // Animator と、武器の姿勢(WeaponSystem.LateUpdate)の後
public class FirstPersonBody : MonoBehaviour
{
    [Header("=== 頭 ===")]
    [Tooltip("自分の画面に、頭を映さない。頭まわりのメッシュを「影だけ描く」にする(影には頭が残る)。頭まわりのメッシュが見つからないときは、頭の骨を縮めて消す")]
    public bool hideHead = true;
    [Tooltip("頭まわりのメッシュとみなす名前(どれかを含めば、頭まわり)。名前で見つからなくても、首より上にある小さなメッシュは、頭まわりとみなす")]
    public string[] headPartNames = { "Head", "Helmet", "Hair", "Beard", "Mask", "Goggle", "Glass", "NVG", "Visor", "Headset", "Cap", "Hat", "Hood", "Eye" };
    [Tooltip("(確認用)影だけ描くにした、頭まわりのメッシュ")]
    public string dbgHiddenHeadParts;

    private readonly List<Renderer> headParts = new List<Renderer>();
    private readonly List<ShadowCastingMode> headPartModes = new List<ShadowCastingMode>();
    private bool headPartsHidden;

    [Header("=== 視点の上下に合わせた体の傾き ===")]
    [Tooltip("視点の上下の角度のうち、背骨に配る割合(胸・腹・首に分ける)。0 なら体は傾かない")]
    [Range(0f, 1f)] public float spinePitchFollow = 0.6f;

    [Header("=== 腕のIK ===")]
    [Tooltip("オンにすると、両手が武器の握り位置へ届く。再生中は、プレイヤーの設定(PlayerData の Arm IK)に合わせて切り替わる")]
    public bool armIK = false;
    [Range(0f, 1f)] public float ikWeight = 1f;
    [Tooltip("握った手の向きのずれ(度)。握りの目印(Transform)の向きと、手の骨の向きが合わないときに調整する")]
    public Vector3 rightHandRotationOffset = Vector3.zero;
    public Vector3 leftHandRotationOffset = Vector3.zero;
    [Tooltip("肘が向く方向のヒント(体から見た 右・下・後ろ)。肘が外へ開きすぎる/内へ入りすぎるときに調整する")]
    public Vector3 rightElbowHint = new Vector3(0.35f, -0.5f, -0.25f);
    public Vector3 leftElbowHint = new Vector3(-0.35f, -0.5f, -0.25f);

    private Animator animator;
    private FpsPlayer player;
    private WeaponSystem weapons;

    private Transform head, neck, chest, upperChest, spine;
    private Transform hips, rThigh, rShin, rFoot, lThigh, lShin, lFoot;
    // 足の IK: なめらかに追う値
    private float footWeight;                 // 0 = アニメのまま、1 = 地面に合わせる
    private float rFootDelta, lFootDelta, rFootDeltaVel, lFootDeltaVel;   // 足を上げ下げする量(m)
    private float pelvisOffset, pelvisVel;    // 腰を下げる量(m。負)
    private Vector3 rFootNormal = Vector3.up, lFootNormal = Vector3.up;
    private readonly RaycastHit[] footHits = new RaycastHit[8];
    private Transform rUpper, rLower, rHand, lUpper, lLower, lHand;
    // 指の骨(親指・人差し指・中指・薬指・小指 × 付け根・真ん中・先)。無い骨は null
    private readonly Transform[] rFingers = new Transform[15];
    private readonly Transform[] lFingers = new Transform[15];
    private static readonly HumanBodyBones[] RightFingerBones =
    {
        HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal,
        HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
        HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
        HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
        HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal,
    };
    private static readonly HumanBodyBones[] LeftFingerBones =
    {
        HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
        HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
        HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
        HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
        HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
    };
    // 指の関節ごとの、いっぱいに曲げたときの角度(度。付け根・真ん中・先)
    private static readonly float[] FingerMaxBend = { 70f, 90f, 60f };
    private static readonly float[] ThumbMaxBend = { 30f, 40f, 50f };

    public bool Ready { get; private set; }

    /// <summary>骨を探して準備する。人型(Humanoid)のアバターが必要。</summary>
    public void Init(Animator targetAnimator, FpsPlayer owner, WeaponSystem weaponSystem)
    {
        animator = targetAnimator;
        player = owner;
        weapons = weaponSystem;
        if (animator == null || !animator.isHuman) { Ready = false; return; }

        head = animator.GetBoneTransform(HumanBodyBones.Head);
        neck = animator.GetBoneTransform(HumanBodyBones.Neck);
        chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        upperChest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
        spine = animator.GetBoneTransform(HumanBodyBones.Spine);
        hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        rThigh = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        rShin = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        rFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        lThigh = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        lShin = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        lFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        rUpper = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        rLower = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        lUpper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        lLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        for (int i = 0; i < 15; i++)
        {
            rFingers[i] = animator.GetBoneTransform(RightFingerBones[i]);
            lFingers[i] = animator.GetBoneTransform(LeftFingerBones[i]);
        }
        FindHeadParts();
        Ready = true;
    }

    void LateUpdate()
    {
        if (!Ready || player == null) return;

        ApplyFootIK();      // 先に腰と足を地面に合わせる(背骨・腕・カメラの高さは、そのあとの体で決まる)
        ApplySpinePitch();
        armIK = player.armIK;   // プレイヤーの設定(PlayerData)で切り替える

        if (armIK && weapons != null && weapons.WeaponTransform != null && ikWeight > 0f)
        {
            if (weapons.TryGetGrip(false, out Vector3 rPos, out Quaternion rRot))
                SolveHand(true, rUpper, rLower, rHand, rFingers, rPos, rRot, rightHandRotationOffset, rightElbowHint);
            if (weapons.TryGetGrip(true, out Vector3 lPos, out Quaternion lRot))
                SolveHand(false, lUpper, lLower, lHand, lFingers, lPos, lRot, leftHandRotationOffset, leftElbowHint);
        }

        // 頭を消す: 頭まわりのメッシュを「影だけ描く」にする。見つからなければ、頭の骨を 0 に縮める(頭のメッシュが点になる)
        SetHeadPartsHidden(hideHead && headParts.Count > 0);
        if (hideHead && headParts.Count == 0 && head != null) head.localScale = Vector3.zero;
    }

    // ---------------- 頭まわりのメッシュ ----------------

    /// <summary>
    /// 頭まわりのメッシュ(頭・ヘルメット・ゴーグル・ヘッドセットなど)を探す。名前(Head Part Names)か、
    /// 首より上にある小さなメッシュ(高さ 50cm 未満)を、頭まわりとみなす。いまは使っていない(非表示の)着せ替えの部品も含める
    /// </summary>
    private void FindHeadParts()
    {
        headParts.Clear();
        headPartModes.Clear();
        float neckY = neck != null ? neck.position.y : (head != null ? head.position.y - 0.1f : float.MaxValue);
        var names = new List<string>();
        foreach (Renderer r in animator.GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;
            if (weapons != null && weapons.weaponHolder != null && r.transform.IsChildOf(weapons.weaponHolder)) continue;   // 武器は除く
            bool byName = false;
            foreach (string key in headPartNames)
                if (!string.IsNullOrEmpty(key) && r.name.IndexOf(key, System.StringComparison.OrdinalIgnoreCase) >= 0) { byName = true; break; }
            Bounds b = r.bounds;
            bool byPlace = r.gameObject.activeInHierarchy && b.size.y < 0.5f && b.center.y > neckY + 0.02f;
            if (!byName && !byPlace) continue;
            headParts.Add(r);
            headPartModes.Add(r.shadowCastingMode);
            names.Add(r.name);
        }
        dbgHiddenHeadParts = string.Join(", ", names);
    }

    /// <summary>頭まわりのメッシュを、影だけ描く(hidden)か、元に戻すか</summary>
    private void SetHeadPartsHidden(bool hidden)
    {
        if (hidden == headPartsHidden) return;
        headPartsHidden = hidden;
        for (int i = 0; i < headParts.Count; i++)
        {
            if (headParts[i] == null) continue;
            headParts[i].shadowCastingMode = hidden ? ShadowCastingMode.ShadowsOnly : headPartModes[i];
        }
    }

    void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        SetHeadPartsHidden(false);   // 外したときは、頭を元に戻す
    }

    /// <summary>
    /// カメラごとに、頭を消すかを決める(描く直前に呼ばれる)。ゲームのカメラ(プレイヤーの目・スコープ)では消し、
    /// エディタのシーンのカメラ(Scene ビュー)とプレビューでは、頭を見せる
    /// </summary>
    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        if (headParts.Count == 0) return;
        bool editorView = cam.cameraType == CameraType.SceneView || cam.cameraType == CameraType.Preview;
        SetHeadPartsHidden(hideHead && !editorView);
    }

    // ---------------- 視点の上下 → 背骨 ----------------
    private readonly float[] bendAngles = new float[4];
    private readonly float[] leanAngles = new float[4];

    /// <summary>背骨の4つの関節(腹・胸・胸の上・頭の付け根)の、曲げる前の位置(プレイヤーから見た位置)。カメラの動き(FpsPlayer)が使う</summary>
    public readonly Vector3[] JointPositions = new Vector3[4];
    public bool HasJointPositions { get; private set; }
    /// <summary>頭の骨の高さ(プレイヤーから見た、アニメのとおりの今の高さ。背骨を曲げる前)。空中では、地上の最後の値のまま。カメラの高さ(FpsPlayer)が使う</summary>
    public float HeadHeight { get; private set; }

    [Tooltip("カメラの動きに使う関節の位置を、アニメの動きからどれだけゆっくり追うか(秒)。大きいほど、アニメの揺れ(呼吸・歩き)にカメラが引っ張られない。空中では、追わずに止める(ジャンプのアニメに引っ張られないように)")]
    public float jointFollowTime = 0.3f;

    /// <summary>
    /// 曲げる前の関節の位置を覚える(胸の上の骨がなければ、胸の位置。そこで曲げるため)。
    /// カメラは、この位置を中心に回るので、アニメの動きをそのまま使うと、カメラがアニメに引っ張られる。
    /// 地上では、ゆっくり追い(Joint Follow Time)、空中では止めて、地上で覚えた位置を使い続ける
    /// </summary>
    private void RecordJointPositions()
    {
        if (spine == null || chest == null || neck == null) { HasJointPositions = false; return; }
        Transform root = player.transform;
        Vector3 p0 = root.InverseTransformPoint(spine.position);
        Vector3 p1 = root.InverseTransformPoint(chest.position);
        Vector3 p2 = root.InverseTransformPoint((upperChest != null ? upperChest : chest).position);
        Vector3 p3 = root.InverseTransformPoint((head != null ? head : neck).position);   // 首の分は、頭の付け根で曲げる
        if (!HasJointPositions)
        {
            JointPositions[0] = p0; JointPositions[1] = p1; JointPositions[2] = p2; JointPositions[3] = p3;
            HeadHeight = p3.y;
            HasJointPositions = true;
            return;
        }
        if (!player.IsGrounded) return;   // 空中では、ジャンプのアニメに引っ張られないよう、覚え直さない
        HeadHeight = p3.y;   // 高さは、遅らせずに渡す(カメラの側で、なめらかに追う)
        // 姿勢の切り替え中は、関節も頭の高さと同じ速さで追う(関節だけが遅れると、上下を向いたときに、カメラが頭からずれる)
        float followTime = player.StanceHeadFollowActive ? Mathf.Min(jointFollowTime, player.stanceHeadFollowTime) : jointFollowTime;
        float k = 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(followTime, 0.01f));
        JointPositions[0] = Vector3.Lerp(JointPositions[0], p0, k);
        JointPositions[1] = Vector3.Lerp(JointPositions[1], p1, k);
        JointPositions[2] = Vector3.Lerp(JointPositions[2], p2, k);
        JointPositions[3] = Vector3.Lerp(JointPositions[3], p3, k);
    }

    private void ApplySpinePitch()
    {
        RecordJointPositions();
        // 曲げる角度は、カメラの動きと同じ計算(FpsPlayer)を使う。腰だめでは Spine Pitch Follow の割合を、腹 25%・胸 25%・胸の上 20%・首 30% に配る。
        // ADS 中は、腰から曲げる配り方へ混ぜる(FpsPlayer の Ads Waist Bend)
        player.GetSpineBendAngles(bendAngles);
        // リーン: 腰から上を横に曲げる(FpsPlayer の Lean Bends Body)。カメラの動きと同じ角度・同じ回し方なので、頭とカメラが合う
        player.GetLeanBendAngles(leanAngles);
        Rotate(spine, bendAngles[0], leanAngles[0]);
        if (upperChest != null)
        {
            Rotate(chest, bendAngles[1], leanAngles[1]);
            Rotate(upperChest, bendAngles[2], leanAngles[2]);
        }
        else
        {
            Rotate(chest, bendAngles[1] + bendAngles[2], leanAngles[1] + leanAngles[2]);   // 胸の上の骨がなければ、胸で曲げる
        }
        Rotate(head != null ? head : neck, bendAngles[3], leanAngles[3]);   // 首の分は、頭の付け根(目のすぐ近く)で曲げる。首の付け根で曲げると、頭が後ろへ大きく動きすぎる
    }

    private void Rotate(Transform bone, float pitch, float lean)
    {
        if (bone == null || (Mathf.Approximately(pitch, 0f) && Mathf.Approximately(lean, 0f))) return;
        // 体の向きを基準に曲げる(上下 = 体の右の向きが軸、リーン = 体の前の向きが軸)。骨ごとの軸の違いに影響されない。
        // カメラの動き(FpsPlayer.SpineHeadOffset)と同じ回転(FpsPlayer.BendRotation)を、体の向きで使う
        Quaternion local = FpsPlayer.BendRotation(pitch, lean);
        bone.rotation = transform.rotation * local * Quaternion.Inverse(transform.rotation) * bone.rotation;
    }

    // ---------------- 手と指 ----------------

    /// <summary>
    /// 片手を、握りの目印へ届かせる。手の向きは、手の骨の形から計算して、指の向き・手の甲の向きを、目印に合わせる(Hand Auto Align)。
    /// 目印は手のひらの真ん中とみなし、手首(手の骨の原点)は、指の向きの反対へ下げる。そのあと、指を曲げて握る形にする
    /// </summary>
    private void SolveHand(bool right, Transform upper, Transform lower, Transform hand, Transform[] fingers,
        Vector3 gripPos, Quaternion gripRot, Vector3 rotOffset, Vector3 elbowHint)
    {
        Quaternion targetRot = gripRot * Quaternion.Euler(rotOffset);
        Vector3 targetPos = gripPos;
        if (player.handAutoAlign && TryHandFrame(right, hand, fingers, out Vector3 f, out Vector3 back))
        {
            Vector3 wantF = gripRot * (right ? player.rightHandFingerDirection : player.leftHandFingerDirection);
            Vector3 wantB = gripRot * (right ? player.rightHandBackDirection : player.leftHandBackDirection);
            if (wantF.sqrMagnitude > 1e-6f && wantB.sqrMagnitude > 1e-6f)
            {
                // 今の手の向き(指・甲)を、目印の向き(指・甲)へ回す回転を、手の骨に掛ける。Hand Rotation Offset は、手から見た微調整
                Quaternion now = Quaternion.LookRotation(f, back);
                Quaternion want = Quaternion.LookRotation(wantF, wantB);
                targetRot = want * Quaternion.Inverse(now) * hand.rotation * Quaternion.Euler(rotOffset);
                float palm = fingers[6] != null ? Vector3.Distance(hand.position, fingers[6].position) : 0.09f;   // 手首から中指の付け根まで
                targetPos = gripPos - wantF.normalized * palm * Mathf.Clamp01(player.gripPalmOffset);
            }
        }
        SolveTwoBone(upper, lower, hand, targetPos, targetRot, RelativeHint(upper, elbowHint));
        CurlFingers(right, hand, fingers);
    }

    /// <summary>手の向き: f = 手首から中指の付け根への向き、back = 手の甲の向き。指の骨が足りなければ false</summary>
    private static bool TryHandFrame(bool right, Transform hand, Transform[] fingers, out Vector3 f, out Vector3 back)
    {
        f = back = Vector3.zero;
        Transform index = fingers[3], middle = fingers[6];
        Transform outer = fingers[12] != null ? fingers[12] : fingers[9];   // 小指(無ければ薬指)の付け根
        if (hand == null || index == null || middle == null || outer == null) return false;
        f = middle.position - hand.position;
        Vector3 across = index.position - outer.position;   // 小指側から、人差し指側へ
        if (f.sqrMagnitude < 1e-8f || across.sqrMagnitude < 1e-8f) return false;
        f.Normalize();
        // 手のひらの向き: 右手と左手で、人差し指と小指の並びが逆なので、掛ける順を変える
        Vector3 palm = right ? Vector3.Cross(f, across) : Vector3.Cross(across, f);
        if (palm.sqrMagnitude < 1e-8f) return false;
        back = -palm.normalized;
        return true;
    }

    /// <summary>
    /// 指を曲げて、握る形にする(PlayerData の 〜Curl)。指ごとに、付け根の向きと手のひらの向きから、曲げる軸を決め、
    /// 付け根・真ん中・先の関節を、同じ軸で、手のひらの側へ曲げる
    /// </summary>
    private void CurlFingers(bool right, Transform hand, Transform[] fingers)
    {
        if (!TryHandFrame(right, hand, fingers, out Vector3 f, out Vector3 back)) return;
        Vector3 palm = -back;
        float thumb = right ? player.rightThumbCurl : player.leftThumbCurl;
        float index = right ? player.rightIndexCurl : player.leftIndexCurl;
        float rest = right ? player.rightFingerCurl : player.leftFingerCurl;
        for (int finger = 0; finger < 5; finger++)
        {
            float curl = (finger == 0 ? thumb : finger == 1 ? index : rest) * ikWeight;
            if (curl <= 0f) continue;
            Transform root = fingers[finger * 3];
            Transform next = fingers[finger * 3 + 1];
            if (root == null || next == null) continue;
            Vector3 dir = next.position - root.position;
            Vector3 axis = Vector3.Cross(dir, palm);   // この軸で回すと、指先が手のひらの側へ動く
            if (axis.sqrMagnitude < 1e-10f) continue;
            axis.Normalize();
            float[] max = finger == 0 ? ThumbMaxBend : FingerMaxBend;
            for (int j = 0; j < 3; j++)
            {
                Transform bone = fingers[finger * 3 + j];
                if (bone == null) break;
                bone.rotation = Quaternion.AngleAxis(max[j] * curl, axis) * bone.rotation;
            }
        }
    }

    // ---------------- 足の IK(坂道・段差) ----------------

    /// <summary>
    /// 坂道・段差で、両足を地面に付ける。
    ///  1. 足ごとに、真上から地面へ線を飛ばし、足の下の地面の高さを測る。足元(プレイヤーの位置)の高さとの差だけ、足を上げ下げする
    ///     (アニメで足を上げている歩き・走りでも、その上げ方はそのまま残る)
    ///  2. 低いほうの足が届くように、腰(Hips)を下げる(上げはしない。高いほうの足は、膝を曲げて上げる)
    ///  3. 太もも・すね・足を、2 つの骨の IK で目標へ。足の裏は、地面の傾きに合わせる
    /// 空中(ジャンプ・飛び降り)・急な斜面を滑り落ちている間・伏せ・オフのときは、なめらかにアニメのままへ戻す。
    /// 崖のふちなど、足の下の地面が Foot Max Adjust より深い・高いときは、その足は合わせない(腰が急に落ちないように)
    /// </summary>
    private void ApplyFootIK()
    {
        if (hips == null || rFoot == null || lFoot == null) return;
        float dt = Time.deltaTime;
        // 空中(ジャンプ・飛び降り)・急な斜面を滑り落ちている間・伏せでは、地面に合わせず、アニメのままへ戻す
        bool active = player.footIK && player.IsGrounded && !player.OnSteepSlope && player.State != FpsPlayer.PlayerState.Prone;
        footWeight = Mathf.MoveTowards(footWeight, active ? 1f : 0f, dt / 0.15f);
        if (footWeight <= 0.001f && Mathf.Abs(pelvisOffset) < 0.001f) return;

        float follow = Mathf.Max(player.footFollowTime, 0.01f);
        // 基準: 体の真下の地面の高さ(CharacterController は地面から少し浮くので、プレイヤーの位置ではなく、真下の地面と比べる。平らなら差は 0)
        float rootY = transform.position.y;
        if (active && GroundUnder(transform.position, transform.position.y, out float centerGround, out _)) rootY = centerGround;
        Vector3 rPos = rFoot.position, lPos = lFoot.position;   // アニメのとおりの足の位置(腰を下げる前)
        float rTarget = 0f, lTarget = 0f;
        Vector3 rNormal = Vector3.up, lNormal = Vector3.up;
        if (active)
        {
            if (GroundUnder(rPos, rootY, out float rGround, out rNormal)) rTarget = Mathf.Clamp(rGround - rootY, -player.footMaxAdjust, player.footMaxAdjust);
            if (GroundUnder(lPos, rootY, out float lGround, out lNormal)) lTarget = Mathf.Clamp(lGround - rootY, -player.footMaxAdjust, player.footMaxAdjust);
        }
        rFootDelta = Mathf.SmoothDamp(rFootDelta, rTarget, ref rFootDeltaVel, follow);
        lFootDelta = Mathf.SmoothDamp(lFootDelta, lTarget, ref lFootDeltaVel, follow);
        rFootNormal = Vector3.Slerp(rFootNormal, rNormal, 1f - Mathf.Exp(-dt / follow));
        lFootNormal = Vector3.Slerp(lFootNormal, lNormal, 1f - Mathf.Exp(-dt / follow));

        // 腰: 低いほうの足が届くように下げる(上げない)
        float pelvisTarget = Mathf.Min(0f, Mathf.Min(rFootDelta, lFootDelta)) * footWeight;
        pelvisOffset = Mathf.SmoothDamp(pelvisOffset, pelvisTarget, ref pelvisVel, follow);
        hips.position += transform.up * pelvisOffset;

        // 足: アニメの位置から、地面の高さの差だけ上げ下げした所へ。
        // 平らな所(高さの差が 1cm ほど・傾きが 3 度ほどより小さい)では、IK を効かせず、アニメのまま(膝の向きも変えない)。差が大きいほど、しっかり効かせる
        float rNeed = FootNeed(rFootDelta, rFootNormal), lNeed = FootNeed(lFootDelta, lFootNormal);
        SolveFoot(rThigh, rShin, rFoot, rPos + transform.up * (rFootDelta * footWeight), rFootNormal, 0.1f, footWeight * rNeed);
        SolveFoot(lThigh, lShin, lFoot, lPos + transform.up * (lFootDelta * footWeight), lFootNormal, -0.1f, footWeight * lNeed);
    }

    /// <summary>その足に IK を効かせる割合(0〜1)。地面の高さの差が 1〜3cm、傾きが 3〜8 度で、0 から 1 へ</summary>
    private static float FootNeed(float delta, Vector3 normal)
    {
        float byHeight = Mathf.InverseLerp(0.01f, 0.03f, Mathf.Abs(delta));
        float bySlope = Mathf.InverseLerp(3f, 8f, Vector3.Angle(Vector3.up, normal));
        return Mathf.Max(byHeight, bySlope);
    }

    /// <summary>足の下の地面(真上から線を飛ばす)。自分の体の当たり判定と、動く物(弾・薬莢)は飛ばす。足元から ±Foot Max Adjust の中に無ければ false</summary>
    private bool GroundUnder(Vector3 foot, float rootY, out float groundY, out Vector3 normal)
    {
        groundY = rootY;
        normal = Vector3.up;
        float up = player.footMaxAdjust + 0.3f;
        Vector3 origin = new Vector3(foot.x, rootY + up, foot.z);
        int n = Physics.RaycastNonAlloc(origin, Vector3.down, footHits, up + player.footMaxAdjust, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            Collider c = footHits[i].collider;
            if (c.transform.IsChildOf(transform)) continue;   // 自分の体
            if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;   // 弾・薬莢など
            float d = footHits[i].point.y - rootY;
            if (d > player.footMaxAdjust || d < -player.footMaxAdjust) continue;   // 高すぎる段差・壁、深すぎる穴・崖は、合わせない
            if (footHits[i].distance < best)
            {
                best = footHits[i].distance;
                groundY = footHits[i].point.y;
                normal = footHits[i].normal;
            }
        }
        return best < float.MaxValue;
    }

    /// <summary>太もも・すね・足を、足が target に届くように曲げる。膝は前(side で少し外)へ。足の裏を地面の傾きに合わせる</summary>
    private void SolveFoot(Transform thigh, Transform shin, Transform foot, Vector3 target, Vector3 groundNormal, float side, float weight)
    {
        if (thigh == null || shin == null || foot == null || weight <= 0.001f) return;
        Quaternion animRot = foot.rotation;
        Vector3 kneeHint = thigh.position + transform.forward * 0.6f + transform.right * side - transform.up * 0.2f;
        // 足の裏の傾き: 地面の傾き(35 度まで)を、Foot Align To Ground の割合だけ
        Vector3 n = Vector3.RotateTowards(transform.up, groundNormal, 35f * Mathf.Deg2Rad, 0f);
        Quaternion tilt = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(transform.up, n), player.footAlignToGround);
        SolveTwoBone(thigh, shin, foot, target, tilt * animRot, kneeHint, weight);
    }

    // ---------------- 腕のIK(2つの骨) ----------------
    /// <summary>肩の位置を基準に、体の向きで測った(右・下・後ろ)のヒントを、ワールド座標にする</summary>
    private Vector3 RelativeHint(Transform shoulder, Vector3 local)
    {
        // z は、前がプラス・後ろがマイナス
        Vector3 offset = transform.right * local.x + transform.up * local.y + transform.forward * local.z;
        return shoulder.position + offset;
    }

    /// <summary>
    /// 肩-肘-手 を、手が目標の位置・向きに届くように曲げる。
    /// 肘の向きは、hintPos の方向を向く。腕が届かないときは、まっすぐ伸ばして、できるだけ近づく。
    /// </summary>
    private void SolveTwoBone(Transform upper, Transform lower, Transform hand, Vector3 targetPos, Quaternion targetRot, Vector3 hintPos)
    {
        SolveTwoBone(upper, lower, hand, targetPos, targetRot, hintPos, ikWeight);
    }

    /// <summary>2 つの骨の IK(weight = 効かせる割合)。腕と足で使う</summary>
    private void SolveTwoBone(Transform upper, Transform lower, Transform hand, Vector3 targetPos, Quaternion targetRot, Vector3 hintPos, float weight)
    {
        if (upper == null || lower == null || hand == null) return;

        Vector3 a = upper.position;
        Vector3 b = lower.position;
        Vector3 c = hand.position;
        float lenAB = (b - a).magnitude;
        float lenBC = (c - b).magnitude;
        if (lenAB < 1e-4f || lenBC < 1e-4f) return;

        Vector3 toTarget = targetPos - a;
        float dist = toTarget.magnitude;
        if (dist < 1e-4f) return;
        Vector3 dir = toTarget / dist;

        // 余弦定理で、肘の位置を決める(届かないときは、伸ばしきる)
        float reach = Mathf.Clamp(dist, Mathf.Abs(lenAB - lenBC) + 1e-3f, lenAB + lenBC - 1e-3f);
        float cosA = Mathf.Clamp((lenAB * lenAB + reach * reach - lenBC * lenBC) / (2f * lenAB * reach), -1f, 1f);
        float sinA = Mathf.Sqrt(1f - cosA * cosA);

        Vector3 hintDir = Vector3.ProjectOnPlane(hintPos - a, dir);
        if (hintDir.sqrMagnitude < 1e-6f) hintDir = Vector3.ProjectOnPlane(-transform.up, dir);
        hintDir.Normalize();

        Vector3 elbow = a + dir * (cosA * lenAB) + hintDir * (sinA * lenAB);

        // 上腕を回して、肘へ向ける
        Quaternion upperRot = Quaternion.FromToRotation(b - a, elbow - a) * upper.rotation;
        upper.rotation = Quaternion.Slerp(upper.rotation, upperRot, weight);

        // 前腕を回して、手を目標へ向ける(上腕を回したあとの位置で計算し直す)
        Vector3 b2 = lower.position;
        Quaternion lowerRot = Quaternion.FromToRotation(hand.position - b2, targetPos - b2) * lower.rotation;
        lower.rotation = Quaternion.Slerp(lower.rotation, lowerRot, weight);

        // 手の向きを、握りの向きに合わせる
        hand.rotation = Quaternion.Slerp(hand.rotation, targetRot, weight);
    }
}
