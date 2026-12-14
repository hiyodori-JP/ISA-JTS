using UnityEngine;

/// <summary>
/// ラグドール(物理で倒れる体)の切り替え。アセットストアの「Ragdoll Helper」などで作ったラグドール(骨のコライダー + Rigidbody + ジョイント)の、オン/オフを切り替える。キャラクターのルートに付ける。
///  - 通常時: 骨の Rigidbody は Kinematic(物理で動かさない)。アニメーションが体を動かし、コライダーは弾の当たり判定になる
///  - SetRagdoll(true): アニメーターを止め、物理で倒す。倒れる直前の動き(勢い)も引き継ぐ
/// 敵キャラクター用。プレイヤー自身の体には付けない(CharacterController の移動を邪魔するため)。
/// </summary>
public class RagdollSwitch : MonoBehaviour
{
    [Tooltip("ラグドールにするとき止めるアニメーター。空なら、子から探す")]
    public Animator animator;
    [Tooltip("ラグドールにするとき止める CharacterController(あれば)。空なら、親から探す")]
    public CharacterController characterController;

    private Rigidbody[] bodies;
    private Collider[] colliders;
    private Vector3[] lastPositions;

    public bool IsRagdoll { get; private set; }

    void OnEnable() { ISA.Core.WorldSpace.OriginShifted += OnOriginShifted; }
    void OnDisable() { ISA.Core.WorldSpace.OriginShifted -= OnOriginShifted; }
    void OnOriginShifted(Vector3 d)
    {
        if (lastPositions == null) return;
        for (int i = 0; i < lastPositions.Length; i++) lastPositions[i] += d;
    }

    void Awake()
    {
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (characterController == null) characterController = GetComponentInParent<CharacterController>();
        bodies = GetComponentsInChildren<Rigidbody>(true);
        colliders = GetComponentsInChildren<Collider>(true);

        // 骨のコライダーが、自分自身の CharacterController を押さないようにする
        if (characterController != null)
            foreach (Collider c in colliders)
                if (c != characterController) Physics.IgnoreCollision(characterController, c);
        // 骨同士(隣り合う関節)は、ジョイントが処理するので、衝突させない設定は、ツールが付ける(enableCollision off)

        lastPositions = new Vector3[bodies.Length];
        SetRagdoll(false);
    }

    void FixedUpdate()
    {
        // 倒れる直前の速度を覚えておく(CharacterController や、アニメーションで動いている間の速度)
        if (IsRagdoll || bodies == null) return;
        for (int i = 0; i < bodies.Length; i++) lastPositions[i] = bodies[i].position;
    }

    /// <summary>ラグドールのオン/オフ</summary>
    public void SetRagdoll(bool on)
    {
        if (bodies == null) Awake();
        Vector3[] velocities = null;
        if (on && !IsRagdoll)
        {
            velocities = new Vector3[bodies.Length];
            float dt = Mathf.Max(Time.fixedDeltaTime, 0.001f);
            for (int i = 0; i < bodies.Length; i++) velocities[i] = (bodies[i].position - lastPositions[i]) / dt;
        }

        IsRagdoll = on;
        if (animator != null) animator.enabled = !on;
        if (on && characterController != null) characterController.enabled = false;

        for (int i = 0; i < bodies.Length; i++)
        {
            Rigidbody rb = bodies[i];
            rb.isKinematic = !on;
            rb.detectCollisions = true;
            if (on && velocities != null) rb.linearVelocity = velocities[i];
        }
    }

    /// <summary>弾が当たった点に、勢いを加える(倒れるときに、撃たれた向きへ倒れる)</summary>
    public void AddImpulseAt(Vector3 point, Vector3 impulse)
    {
        Rigidbody nearest = null;
        float best = float.MaxValue;
        foreach (Rigidbody rb in bodies)
        {
            float d = (rb.worldCenterOfMass - point).sqrMagnitude;
            if (d < best) { best = d; nearest = rb; }
        }
        if (nearest != null && !nearest.isKinematic) nearest.AddForceAtPosition(impulse, point, ForceMode.Impulse);
    }
}
