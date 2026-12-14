using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using ISA.Air;
using ISA.Core;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.Net
{
    /// <summary>
    /// 歩兵の同期。所有者だけが操作し(FpsPlayer など)、位置はワールド座標で 15Hz 送る。他の人には体のモデルだけが動く。
    /// 機体に乗っている間は、体を隠して操作を止める(ネットワークの物は止めない)。
    /// </summary>
    public class FcNetInfantry : NetworkBehaviour
    {
        const float SEND = 1f / 15f, SNAP = 30f;

        [Tooltip("所有者だけが動かす部品(プレハブでは切っておく)")]
        public Behaviour[] ownerOnly;
        [Tooltip("歩く速さの目安(アニメーションの MoveX/MoveZ を出すため)")]
        public float runSpeed = 6f;

        public readonly SyncVar<byte> Team = new SyncVar<byte>();
        public readonly SyncVar<bool> AboardSync = new SyncVar<bool>();
        public byte team { set => Team.Value = value; }
        public bool Aboard => AboardSync.Value;

        struct State { public double x, y, z; public float yaw; public bool aboard; }

        State target;
        bool has, aboardHere;
        float sendWait;
        Vector3 shown, lastPos;
        Animator animator;
        CharacterController body;
        readonly List<Renderer> renderers = new List<Renderer>();

        static bool hooked;

        void Awake()
        {
            animator = GetComponentInChildren<Animator>(true);
            body = GetComponent<CharacterController>();
            GetComponentsInChildren(true, renderers);
            if (!hooked)
            {
                hooked = true;
                FcBoarding.Present = (who, on) =>
                {
                    var n = who != null ? who.GetComponent<FcNetInfantry>() : null;
                    if (n != null) n.SetAboard(!on); else if (who != null) who.SetActive(on);
                };
            }
        }

        public override void OnStartClient()
        {
            bool mine = IsOwner;
            foreach (Behaviour b in ownerOnly) if (b != null) b.enabled = mine;
            var t = GetComponent<Team>();
            if (t != null) t.id = (TeamId)Team.Value;
            if (!mine && body != null) body.enabled = true;
            AboardSync.OnChange += (prev, next, server) => { if (!IsOwner) ShowBody(!next); };
            if (!IsOwner) ShowBody(!AboardSync.Value);
        }

        public override void OnStartServer()
        {
            var t = GetComponent<Team>();
            if (t != null) t.id = (TeamId)Team.Value;
        }

        /// <summary>自分の機体の左わき(操縦席の横)に立つ</summary>
        public void PlaceBeside(AircraftController plane)
        {
            float z = plane.data.cockpit != null ? plane.data.cockpit.eye.z : 0f;
            Vector3 at = plane.transform.TransformPoint(new Vector3(-4f, 2f, z));
            at.y = Physics.Raycast(at + Vector3.up * 5f, Vector3.down, out RaycastHit hit, 30f) ? hit.point.y : FcWorld.TerrainHeight(at);
            if (body != null) body.enabled = false;
            transform.SetPositionAndRotation(at + Vector3.up * 0.1f, Quaternion.Euler(0f, plane.transform.eulerAngles.y + 90f, 0f));
            if (body != null) body.enabled = true;
            Physics.SyncTransforms();
        }

        /// <summary>乗った(true)・降りた(false)。所有者</summary>
        public void SetAboard(bool aboard)
        {
            aboardHere = aboard;
            foreach (Behaviour b in ownerOnly) if (b != null) b.enabled = !aboard;
            if (body != null) body.enabled = !aboard;
            ShowBody(!aboard);
            if (aboard)
            {
                // 乗っている間は機体が注目点
                var plane = FindBoarded();
                if (plane != null && FloatingOrigin.Instance != null) FloatingOrigin.Instance.focus = plane.transform;
                var ts = Object.FindFirstObjectByType<ISA.World.TerrainStreamer>();
                if (plane != null && ts != null) ts.focus = plane.transform;
            }
            else
            {
                if (FloatingOrigin.Instance != null) FloatingOrigin.Instance.focus = transform;
                var ts = Object.FindFirstObjectByType<ISA.World.TerrainStreamer>();
                if (ts != null) ts.focus = transform;
            }
            if (IsSpawned) ServerAboard(aboard);
        }

        AircraftController FindBoarded()
        {
            foreach (AircraftController a in AircraftController.All) if (a.occupant == gameObject) return a;
            return null;
        }

        [ServerRpc]
        void ServerAboard(bool aboard) => AboardSync.Value = aboard;

        void ShowBody(bool on)
        {
            foreach (Renderer r in renderers) if (r != null) r.enabled = on;
            if (!IsOwner && body != null) body.enabled = on;
        }

        void Update()
        {
            if (!IsSpawned) return;
            if (IsOwner)
            {
                sendWait -= Time.deltaTime;
                if (sendWait > 0f) return;
                sendWait = SEND;
                double3 w = WorldSpace.ToWorld(transform.position);
                var s = new State { x = w.x, y = w.y, z = w.z, yaw = transform.eulerAngles.y, aboard = aboardHere };
                if (IsServerInitialized) ObsState(s); else ServerState(s);
                return;
            }
            if (!has) return;
            Vector3 goal = WorldSpace.ToLocal(new double3(target.x, target.y, target.z));
            Vector3 now = transform.position;
            Vector3 next = (goal - now).sqrMagnitude > SNAP * SNAP ? goal : Vector3.Lerp(now, goal, 1f - Mathf.Exp(-12f * Time.deltaTime));
            if (body != null && body.enabled) { body.enabled = false; transform.position = next; body.enabled = true; }
            else transform.position = next;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, target.yaw, 0f), 1f - Mathf.Exp(-12f * Time.deltaTime));
            Animate();
        }

        void Animate()
        {
            if (animator == null || Time.deltaTime <= 0f) return;
            Vector3 v = (transform.position - lastPos) / Time.deltaTime;
            lastPos = transform.position;
            if (v.sqrMagnitude > 400f) v = Vector3.zero;   // 原点の移動・瞬間移動
            Vector3 local = transform.InverseTransformDirection(v) / runSpeed;
            shown = Vector3.Lerp(shown, local, 1f - Mathf.Exp(-8f * Time.deltaTime));
            foreach (AnimatorControllerParameter p in animator.parameters)
            {
                if (p.type != AnimatorControllerParameterType.Float) continue;
                if (p.name == "MoveX") animator.SetFloat("MoveX", Mathf.Clamp(shown.x, -1f, 1f));
                else if (p.name == "MoveZ") animator.SetFloat("MoveZ", Mathf.Clamp(shown.z, -1f, 1f));
            }
        }

        [ServerRpc]
        void ServerState(State s, FishNet.Transporting.Channel channel = FishNet.Transporting.Channel.Unreliable)
        {
            target = s;
            has = true;
            ObsState(s);
        }

        [ObserversRpc(ExcludeOwner = true)]
        void ObsState(State s, FishNet.Transporting.Channel channel = FishNet.Transporting.Channel.Unreliable)
        {
            target = s;
            has = true;
        }

        void OnDestroy()
        {
            // 自分の体が消えた(死亡・チーム変更): 乗っていた機体から下ろす
            foreach (AircraftController a in AircraftController.All)
                if (a.occupant == gameObject) { a.occupant = null; a.playerInput = false; }
        }
    }
}
