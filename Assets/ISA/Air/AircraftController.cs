// Unity host of the ported ISA Flight Core flight model (replaces ISA_FC_AircraftComponent's flight part).
using ISA.Core;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>
    /// 航空機。ISA Flight Core の飛行モデルを 120Hz の固定ステップで進め、Transform に反映する(Rigidbody は使わない)。
    /// 地面: 車輪と機体の点の真下を毎物理ステップ 1 回 Raycast する。浮動原点が動いたら、状態の位置も一緒に動かす。
    /// simulate = false のとき(他人の機体)は計算せず、ネットワークの Transform に任せる。
    /// </summary>
    [DefaultExecutionOrder(-20)]
    public class AircraftController : MonoBehaviour
    {
        public AircraftData data;
        [Tooltip("data が空のとき Resources/Data/<名前>.json を読む")] public string aircraftName = "F16C";
        [Tooltip("所有者だけが計算する(ネットワークが切り替える)")]
        public bool simulate = true;
        public bool playerInput = true;
        [Tooltip("スロットルを 30% 以上にしたら、パーキングブレーキを外す")]
        public bool autoReleaseParkingBrake;
        /// <summary>座っている歩兵(乗り降りで入ったとき)</summary>
        [System.NonSerialized] public GameObject occupant;

        [Header("出現")]
        public bool airStart = true;
        public float airStartSpeed = 230f;
        [Range(0, 1)] public float airStartThrottle = 0.72f;

        [Header("地面")]
        public LayerMask groundMask = Physics.DefaultRaycastLayers;
        public float probeUp = 6f;
        public float probeDown = 60f;

        public FcState State { get; private set; } = new FcState();
        public FcInputs Inputs { get; private set; } = new FcInputs();
        public FcFlightModel Model { get; private set; }
        public event System.Action ResetRequested;

        static readonly System.Collections.Generic.List<AircraftController> all = new System.Collections.Generic.List<AircraftController>();
        public static System.Collections.Generic.IReadOnlyList<AircraftController> All => all;
        public WorldEntity Entity => entity;
        public FcCombat Combat { get; private set; }
        public FcAudio Audio { get; set; }
        /// <summary>Where the cockpit's switches stand, kept with the aircraft while the pilot is away</summary>
        public readonly System.Collections.Generic.List<int> SwitchStates = new System.Collections.Generic.List<int>();
        public void ToggleEngine() => FcEngine.Toggle(State);

        /// <summary>Server: struck by a weapon</summary>
        public void Hit(float damage)
        {
            if (Combat != null) Combat.Hit(damage);
            else if (damage > 0f) { State.crashed = true; State.crashReason = "shot down"; }
        }

        readonly FcEnvironment env = new FcEnvironment();
        float accumulator;
        bool detent;
        public FcEnvironment Environment => env;
        public void RequestReset() => ResetRequested?.Invoke();
        /// <summary>兵装の積み替え画面を開く(FcRearmMenu が受ける)</summary>
        public static event System.Action<AircraftController> RearmMenuRequested;
        public void RequestRearmMenu() => RearmMenuRequested?.Invoke(this);

        /// <summary>スロットルの IDLE ストップ: 運転中はアイドルで切る、止まっていれば越える</summary>
        public void ThrottleDetent()
        {
            if (State.engine == EngineState.Running) { if (Inputs.throttle < 0.05f) ToggleEngine(); return; }
            State.throttleIdle = !State.throttleIdle;
        }
        WorldEntity entity;

        void Awake() => Init();

        /// <summary>準備(エディタからも呼べる)</summary>
        public void Init()
        {
            if (Model != null) return;
            if (data == null) data = AircraftData.Load(aircraftName) ?? AircraftData.F16C();
            Model = new FcFlightModel(data);
            for (int i = 0; i < data.gear.wheels.Count; i++) env.wheels.Add(new FcContact());
            for (int i = 0; i < data.structure.points.Count; i++) env.points.Add(new FcContact());
            entity = GetComponent<WorldEntity>();
            if (entity == null) { entity = gameObject.AddComponent<WorldEntity>(); entity.category = EntityCategory.Aircraft; }
            ResetState();
            if (Application.isPlaying)
            {
                Combat = GetComponent<FcCombat>();
                if (Combat == null) Combat = gameObject.AddComponent<FcCombat>();
                Combat.Init(this);
                if (data.cockpit != null && data.cockpit.switches != null)
                    foreach (SwitchData sw in data.cockpit.switches)
                        if (sw.id == "THR_IDLE") detent = State.detent = true;
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    gameObject.AddComponent<FcAircraftView>().Init(this);
                    gameObject.AddComponent<FcPilot>().Init(this);
                }
            }
        }

        void OnEnable() { WorldSpace.OriginShifted += OnOriginShifted; all.Add(this); }
        void OnDisable() { WorldSpace.OriginShifted -= OnOriginShifted; all.Remove(this); }
        void OnOriginShifted(Vector3 d) => State.position += d;

        public void ResetState()
        {
            if (Model == null) { Init(); return; }
            var s = State = new FcState { detent = detent };
            Inputs = new FcInputs();
            s.Orient(transform.forward, transform.up);
            s.position = transform.position + transform.rotation * data.mass.centreOfGravity;
            s.fuel = data.mass.fuelCapacity;
            if (airStart)
            {
                s.velocity = transform.forward * airStartSpeed;
                s.engine = EngineState.Running;
                s.throttleIdle = true;
                s.rpm = 0.9f;
                s.gear = 0f;
                Inputs.gearDown = false;
                Inputs.parkingBrake = false;
                Inputs.throttle = airStartThrottle;
            }
        }

        void FixedUpdate()
        {
            if (!simulate) return;
            if (autoReleaseParkingBrake && Inputs.parkingBrake && Inputs.throttle > 0.3f) Inputs.parkingBrake = false;
            Sense();
            Vector3 before = State.position;
            accumulator += Time.fixedDeltaTime;
            int guard = 0;
            while (accumulator >= FcFlightModel.STEP && guard++ < 16)
            {
                Model.Step(State, Inputs, env, FcFlightModel.STEP);
                accumulator -= FcFlightModel.STEP;
            }
            if (!State.crashed) Sweep(before);
            transform.SetPositionAndRotation(State.position - State.Rotation * data.mass.centreOfGravity, State.Rotation);
        }

        /// <summary>計算だけ進める(エディタ・テスト用。Transform も更新する)</summary>
        public void Simulate(float seconds)
        {
            int steps = Mathf.RoundToInt(seconds / FcFlightModel.STEP);
            for (int i = 0; i < steps; i++)
            {
                if (i % 2 == 0) Sense();
                Model.Step(State, Inputs, env, FcFlightModel.STEP);
            }
            transform.SetPositionAndRotation(State.position - State.Rotation * data.mass.centreOfGravity, State.Rotation);
        }

        /// <summary>速いとき、機体の点が 1 ステップで地形や建物を突き抜けていないか</summary>
        void Sweep(Vector3 before)
        {
            FcState s = State;
            float limit = data.structure.crashImpactSpeed;
            Vector3 moved = s.position - before;
            if (s.velocity.sqrMagnitude < limit * limit || moved.sqrMagnitude < 0.0001f) return;
            if (s.position.y - env.groundHeight > 150f) return;
            for (int i = 0; i < data.structure.points.Count; i++)
            {
                Vector3 offset = s.Turned(Model.PointOffset(i));
                if (!Physics.Linecast(before + offset, s.position + offset, out RaycastHit hit, groundMask, QueryTriggerInteraction.Ignore)
                    || hit.transform.IsChildOf(transform)) continue;
                if (-Vector3.Dot(s.velocity, hit.normal) < limit * 2f) continue;
                s.crashed = true;
                s.crashReason = "flew into " + hit.collider.name;
                s.position = before + moved * (hit.distance / moved.magnitude);
                s.velocity = Vector3.zero;
                return;
            }
        }

        void Sense()
        {
            FcState s = State;
            env.seaLevel = FcMath.SeaLevel = WorldSpace.ToLocal(new Unity.Mathematics.double3(0, 0, 0)).y;
            // 地形の高さは直接読む(物理クエリなし)。高いところでは車輪・機体の点の Raycast を省く(原作と同じ 150 m)
            float terrain = FcWorld.TerrainHeight(s.position);
            env.overSea = terrain < env.seaLevel - 0.5f;
            env.groundHeight = env.overSea ? env.seaLevel : terrain;
            bool near = s.position.y - env.groundHeight < 150f;
            for (int i = 0; i < env.wheels.Count; i++)
                if (near) Probe(s.position + s.Turned(Model.WheelOffset(i)), env.wheels[i]); else env.wheels[i].valid = false;
            for (int i = 0; i < env.points.Count; i++)
                if (near) Probe(s.position + s.Turned(Model.PointOffset(i)), env.points[i]); else env.points[i].valid = false;
        }

        void Probe(Vector3 place, FcContact c, float down = -1f)
        {
            if (down < 0f) down = probeDown;
            Vector3 from = place + Vector3.up * probeUp;
            if (Physics.Raycast(from, Vector3.down, out RaycastHit hit, probeUp + down, groundMask, QueryTriggerInteraction.Ignore)
                && !hit.transform.IsChildOf(transform))
            {
                c.valid = true; c.point = hit.point; c.normal = hit.normal;
            }
            else c.valid = false;
        }
    }
}
