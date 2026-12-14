// Ported from ISA Flight Core (ISA_FC_Boarding.c). GPL-3.0-or-later.
using UnityEngine;
using UnityEngine.InputSystem;

namespace ISA.Air
{
    /// <summary>
    /// 乗り降り。扉や乗り込みの動作はなく、直接座る。乗るのは F、降りるのは X(エンジンが止まり、静止しているときだけ。
    /// それ以外の X はエアブレーキ)。乗っている間、歩兵のオブジェクトは止めておく。
    /// </summary>
    public static class FcBoarding
    {
        const float REACH = 6f, STILL_RPM = 0.3f, STILL_SPEED = 3f;

        static GameObject view;

        /// <summary>歩兵を消す・出す(対戦では、ネットワークの物を止めずに体と操作だけを止める)</summary>
        public static System.Action<GameObject, bool> Present = (who, on) => who.SetActive(on);
        /// <summary>乗った・降りた(機体, 歩兵, 乗った)</summary>
        public static event System.Action<AircraftController, GameObject, bool> Changed;

        public static bool CanEnter(AircraftController plane, Vector3 from)
        {
            if (plane == null || !plane.simulate || plane.playerInput || plane.occupant != null || plane.State.crashed || plane.data.cockpit == null) return false;
            Vector3 apart = from - plane.transform.TransformPoint(plane.data.cockpit.eye);
            return apart.x * apart.x + apart.z * apart.z <= REACH * REACH;
        }

        public static bool CanLeave(AircraftController plane) =>
            plane.State.crashed || plane.State.rpm <= STILL_RPM && plane.State.velocity.magnitude <= STILL_SPEED;

        public static void Enter(AircraftController plane, GameObject who)
        {
            plane.occupant = who;
            plane.playerInput = true;
            Present(who, false);   // 歩兵のカメラと耳もいっしょに止まる

            var chase = Object.FindFirstObjectByType<ChaseCamera>(FindObjectsInactive.Include);
            if (chase == null)
            {
                var made = new GameObject("Flight Camera", typeof(Camera), typeof(AudioListener)) { tag = "MainCamera" };
                made.GetComponent<Camera>().farClipPlane = 150000f;
                made.GetComponent<Camera>().nearClipPlane = 0.3f;
                chase = made.AddComponent<ChaseCamera>();
            }
            view = chase.gameObject;
            chase.target = plane.transform;
            chase.cockpit = true;
            chase.yaw = chase.pitch = 0f;
            view.SetActive(true);
            Changed?.Invoke(plane, who, true);
        }

        public static void Leave(AircraftController plane)
        {
            GameObject who = plane.occupant;
            if (who == null) return;
            plane.occupant = null;
            plane.playerInput = false;
            FcInputs inputs = plane.Inputs;
            inputs.pitch = inputs.roll = inputs.yaw = inputs.brake = 0f;
            inputs.parkingBrake = true;

            // 機体の左わき、地面の上へ
            Vector3 at = plane.transform.TransformPoint(new Vector3(-3f, 2f, plane.data.cockpit.eye.z));
            at.y = Physics.Raycast(at + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 20f) ? hit.point.y : FcWorld.TerrainHeight(at);
            who.transform.SetPositionAndRotation(at + Vector3.up * 0.1f, Quaternion.Euler(0f, plane.transform.eulerAngles.y, 0f));
            if (view != null) view.SetActive(false);
            Present(who, true);
            Changed?.Invoke(plane, who, false);
        }
    }
}
