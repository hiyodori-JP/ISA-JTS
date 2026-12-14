using ISA.Core;
using ISA.World;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>
    /// プレイ開始で、航空機を飛行場の滑走路の端に置く(エンジンはアイドルで回っている)。
    /// 原点を飛行場へ動かし、まわりの地形をその場で読む。
    /// </summary>
    [DefaultExecutionOrder(-250)]
    public class FlightSpawn : MonoBehaviour
    {
        public Airfield airfield;
        public AircraftController aircraft;
        public TerrainStreamer streamer;
        public FloatingOrigin floatingOrigin;
        [Tooltip("滑走路 35(北向き)から出る")] public bool runway35 = true;
        [Tooltip("空中から始める(高度 m・速度は AircraftController)")] public bool airStart;
        public float airStartAltitude = 1500f;

        void Awake()
        {
            Spawn();
            if (aircraft != null) aircraft.ResetRequested += Spawn;
        }

        public void Spawn()
        {
            if (airfield == null || aircraft == null || !airfield.Ready) return;
            airfield.Threshold(runway35, out double3 world, out Quaternion rot);
            if (airStart) world.y += airStartAltitude;
            if (floatingOrigin != null) floatingOrigin.Shift(new double3(world.x, 0, world.z));
            if (streamer != null) streamer.LoadAroundSync(world);

            FcSpawn.Park(aircraft, world, rot, airStart, true);
        }
    }

    /// <summary>機体を置き直す(滑走路・エプロン・空中)。状態と兵装を初めに戻す</summary>
    public static class FcSpawn
    {
        public static void Park(AircraftController aircraft, double3 world, Quaternion rot, bool airStart, bool running)
        {
            aircraft.airStart = airStart;
            aircraft.transform.SetPositionAndRotation(WorldSpace.ToLocal(world) + Vector3.up * 0.05f, rot);
            aircraft.Init();
            aircraft.ResetState();
            if (aircraft.Combat != null) aircraft.Combat.ResetArms();
            if (airStart) return;
            FcState s = aircraft.State;
            s.engine = running ? EngineState.Running : EngineState.Off;
            s.throttleIdle = running;
            s.rpm = running ? aircraft.data.engine.idleRpm : 0f;
            s.gear = 1f;
            aircraft.Inputs.gearDown = true;
            aircraft.Inputs.parkingBrake = true;
            aircraft.Inputs.throttle = 0f;
            aircraft.autoReleaseParkingBrake = true;
        }
    }
}
