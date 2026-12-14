// Ported from ISA Flight Core (ISA_FC_Network.c and the RPCs of ISA_FC_AircraftComponent.c). GPL-3.0-or-later.
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using ISA.Air;
using ISA.Core;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.Net
{
    /// <summary>
    /// 航空機の同期。所有者が飛行を計算して 20Hz で状態を送り、サーバーが全員へ配る。兵装・被害はサーバーが決める。
    /// 原点は機械ごとに違うので、位置は必ずワールド座標で送る(NetworkTransform は使わない)。
    /// 最適化: 見ている人が遠い機体は NetSendThrottle の間隔で間引く。
    /// </summary>
    [RequireComponent(typeof(AircraftController))]
    public class FcNetAircraft : NetworkBehaviour
    {
        const float SEND = 0.05f, SNAP = 50f, SILENCE = 2f, SPOTS = 0.2f;
        const int ID_BASE = 100000;

        const int ENGINE = 3, GEAR = 4, AIRBRAKE = 8, PARKING = 16, CRASHED = 32, GROUND = 64, FLAPS = 128,
            LIGHTS = 512, HOOK = 32768, CANOPY = 65536, RADAR = 131072;

        public struct State
        {
            public double x, y, z;
            public Quaternion rotation;
            public Vector3 velocity, rates;
            public float throttle, rpm, fuel;
            public int flags, jamming, locked;
        }

        AircraftController plane;
        FcCombat combat;
        NetSendThrottle throttle;
        State target;
        bool has, hooked;
        float sendWait, silent = SILENCE + 1f, spotWait;
        int skipped;

        void Awake()
        {
            plane = GetComponent<AircraftController>();
            throttle = GetComponent<NetSendThrottle>();
            var sync = GetComponent<FishNet.Component.Transforming.NetworkTransform>();
            if (sync != null) sync.enabled = false;
        }

        public override void OnStartNetwork()
        {
            plane.Init();
            combat = plane.Combat;
            plane.Entity.SetId(ID_BASE + ObjectId);
        }

        public override void OnStartServer()
        {
            if (combat == null) return;
            combat.IsServer = true;
            combat.LaunchApproved += OnLaunch;
            combat.GunApproved += OnGun;
            combat.RearmApproved += ObsRearm;
            combat.JettisonApproved += ObsJettison;
            combat.DecoysApproved += ObsDecoys;
            combat.DamageStage += ObsDamage;
            combat.ShotDownApproved += ObsShotDown;
            FcOrdnance.Bursted += OnBurst;
        }

        public override void OnStopServer()
        {
            if (combat == null) return;
            combat.LaunchApproved -= OnLaunch;
            combat.GunApproved -= OnGun;
            combat.RearmApproved -= ObsRearm;
            combat.JettisonApproved -= ObsJettison;
            combat.DecoysApproved -= ObsDecoys;
            combat.DamageStage -= ObsDamage;
            combat.ShotDownApproved -= ObsShotDown;
            FcOrdnance.Bursted -= OnBurst;
        }

        public override void OnStartClient()
        {
            if (combat == null || IsServerInitialized) return;
            combat.IsServer = false;
            combat.SendToServer = () => true;
            if (!hooked) { combat.Requested += Ask; hooked = true; }
        }

        public override void OnStopClient()
        {
            if (combat == null || !hooked) return;
            combat.Requested -= Ask;
            combat.SendToServer = null;
            hooked = false;
        }

        /// <summary>途中参加者へ、いまの兵装と被害を送る</summary>
        public override void OnSpawnServer(NetworkConnection connection)
        {
            if (combat == null) return;
            TargetWhole(connection, combat.Loadout != null ? combat.Loadout.Encode() : "", combat.damage, combat.shotDown);
        }

        [TargetRpc]
        void TargetWhole(NetworkConnection connection, string load, int damage, bool shotDown)
        {
            if (IsServerInitialized || combat == null) return;
            if (load != "") combat.Rearmed(load);
            combat.damage = damage;
            if (shotDown) combat.ShotDown();
        }

        static Vector3 World(Vector3 local) => (float3)WorldSpace.ToWorld(local);
        static Vector3 Local(Vector3 world) => WorldSpace.ToLocal((float3)world);

        // ------------------------------------------------------------------ state

        void Update()
        {
            if (!IsSpawned) return;
            float dt = Time.deltaTime;
            silent += dt;
            sendWait -= dt;
            if (plane.simulate)
            {
                if (sendWait <= 0f)
                {
                    sendWait = SEND;
                    if (IsServerInitialized) Relay(Pack(), false);
                    else if (IsOwner) ServerState(Pack());
                }
            }
            else
            {
                // 所有者が黙ったら、サーバーが代わりに計算する
                if (IsServerInitialized && Owner.IsValid && !Owner.IsLocalClient && silent > SILENCE && has) plane.simulate = true;
                else if (has) Follow(dt);
            }
            if (IsServerInitialized) Spots(dt);
        }

        State Pack()
        {
            FcState s = plane.State;
            FcInputs i = plane.Inputs;
            double3 at = WorldSpace.ToWorld(s.position);
            int flags = (int)s.engine & ENGINE;
            if (i.gearDown) flags |= GEAR;
            if (i.airbrake) flags |= AIRBRAKE;
            if (i.parkingBrake) flags |= PARKING;
            if (s.crashed) flags |= CRASHED;
            if (s.onGround) flags |= GROUND;
            flags |= i.flaps * FLAPS;
            flags |= i.lights * LIGHTS;
            if (i.hook || s.hook > 0.5f) flags |= HOOK;
            if (s.canopy > 0.5f) flags |= CANOPY;
            return new State
            {
                x = at.x, y = at.y, z = at.z, rotation = s.Rotation, velocity = s.velocity,
                rates = new Vector3(s.pitchRate, s.yawRate, s.rollRate),
                throttle = i.throttle, rpm = s.rpm, fuel = s.fuel, flags = flags,
            };
        }

        [ServerRpc]
        void ServerState(State state, FishNet.Transporting.Channel channel = FishNet.Transporting.Channel.Unreliable)
        {
            silent = 0f;
            plane.simulate = false;
            Take(state);
            Relay(state, true);
        }

        /// <summary>サーバー → 全員。レーダーの様子はサーバーが持っているものを載せる</summary>
        void Relay(State state, bool fromOwner)
        {
            if (throttle != null && throttle.CurrentInterval > 1 && ++skipped < throttle.CurrentInterval) return;
            skipped = 0;
            if (combat != null)
            {
                if (combat.RadarOn()) state.flags |= RADAR;
                state.jamming = combat.Jamming();
                state.locked = combat.radarLock;
            }
            ObsState(state);
        }

        [ObserversRpc(ExcludeServer = true)]
        void ObsState(State state, FishNet.Transporting.Channel channel = FishNet.Transporting.Channel.Unreliable)
        {
            combat?.ServerRadar((state.flags & RADAR) != 0, state.locked, state.jamming);
            if (IsOwner) return;
            Take(state);
        }

        void Take(State state)
        {
            target = state;
            FcState s = plane.State;
            FcInputs i = plane.Inputs;
            int flags = state.flags;
            s.velocity = state.velocity;
            s.speed = state.velocity.magnitude;
            s.pitchRate = state.rates.x; s.yawRate = state.rates.y; s.rollRate = state.rates.z;
            i.throttle = state.throttle;
            s.rpm = state.rpm;
            s.fuel = state.fuel;
            s.engine = (EngineState)(flags & ENGINE);
            i.gearDown = (flags & GEAR) != 0;
            i.airbrake = (flags & AIRBRAKE) != 0;
            i.parkingBrake = (flags & PARKING) != 0;
            s.crashed = (flags & CRASHED) != 0;
            s.onGround = (flags & GROUND) != 0;
            i.flaps = (flags / FLAPS) & 3;
            i.lights = (flags / LIGHTS) & 63;
            i.hook = (flags & HOOK) != 0;
            i.canopy = (flags & CANOPY) != 0;
            s.gear = i.gearDown ? 1f : 0f;
            s.flaps = i.flaps * 0.5f;
            s.hook = i.hook ? 1f : 0f;
            s.canopy = i.canopy ? 1f : 0f;
            s.airbrakeOut = i.airbrake ? 1f : 0f;
            if (!has)
            {
                has = true;
                s.position = WorldSpace.ToLocal(new double3(state.x, state.y, state.z));
                s.Orient(state.rotation * Vector3.forward, state.rotation * Vector3.up);
            }
        }

        /// <summary>届いた状態へ、速度で先読みしながら寄せる。離れすぎたら飛ぶ</summary>
        void Follow(float dt)
        {
            FcState s = plane.State;
            double3 at = new double3(target.x, target.y, target.z);
            double3 moved = at + (float3)(target.velocity * dt);
            target.x = moved.x; target.y = moved.y; target.z = moved.z;
            Vector3 aim = WorldSpace.ToLocal(moved);
            Quaternion rotation = target.rotation;
            float share = Mathf.Min(1f, dt * 8f);
            if ((aim - s.position).sqrMagnitude > SNAP * SNAP) s.position = aim;
            else
            {
                s.position += s.velocity * dt;
                s.position = Vector3.Lerp(s.position, aim, share);
                rotation = Quaternion.Slerp(s.Rotation, rotation, share);
            }
            s.Orient(rotation * Vector3.forward, rotation * Vector3.up);
            transform.SetPositionAndRotation(s.position - s.Rotation * plane.data.mass.centreOfGravity, s.Rotation);
            Derive(s, dt);
        }

        /// <summary>音・効果・表示に要る値を、届いた値から作る</summary>
        void Derive(FcState s, float dt)
        {
            FcMath.Atmosphere(FcMath.AboveSea(s.position.y), out float density, out float sound);
            s.mach = s.speed / Mathf.Max(1f, sound);
            s.indicated = s.speed * Mathf.Sqrt(density / FcMath.SEA_DENSITY);
            var engine = plane.data.engine;
            float detent = engine.afterburnerDetent, burner = 0f;
            if (s.engine == EngineState.Running && engine.thrustAfterburner > 0f && plane.Inputs.throttle > detent + 0.005f && s.rpm > 0.95f)
                burner = engine.afterburnerLeast + (1f - engine.afterburnerLeast) * FcMath.Share(plane.Inputs.throttle, detent, 1f);
            s.afterburner = FcMath.Lag(s.afterburner, burner, engine.afterburnerTime, dt);
            if (s.onGround || s.speed < 30f) { s.alpha = 0f; s.load = 1f; return; }
            s.alpha = Mathf.Asin(Mathf.Clamp(-Vector3.Dot(s.up, s.velocity) / s.speed, -1f, 1f));
            s.load = s.pitchRate * s.speed / FcMath.GRAVITY + s.up.y;
        }

        // ------------------------------------------------------------------ requests of the pilot

        void Ask(FcCombat.Request r)
        {
            if (!IsOwner) return;
            r.position = World(r.position);
            r.aim = World(r.aim);
            ServerRequest(r);
        }

        [ServerRpc]
        void ServerRequest(FcCombat.Request r)
        {
            r.position = Local(r.position);
            r.aim = Local(r.aim);
            combat?.Serve(r);
        }

        // ------------------------------------------------------------------ what the server decided

        void OnLaunch(int serial, string weapon, int packed, Vector3 position, Vector3 velocity, Vector3 forward, int lockedOn, Vector3 aim) =>
            ObsLaunch(serial, weapon, packed, World(position), velocity, forward, lockedOn, World(aim));

        [ObserversRpc(ExcludeServer = true)]
        void ObsLaunch(int serial, string weapon, int packed, Vector3 position, Vector3 velocity, Vector3 forward, int lockedOn, Vector3 aim) =>
            combat?.Launched(serial, weapon, packed, Local(position), velocity, forward, lockedOn, Local(aim), false);

        void OnGun(Vector3 position, Vector3 velocity, Vector3 forward, int count, int left) => ObsGun(World(position), velocity, forward, count, left);

        [ObserversRpc(ExcludeServer = true)]
        void ObsGun(Vector3 position, Vector3 velocity, Vector3 forward, int count, int left) =>
            combat?.Fired(Local(position), velocity, forward, count, left, false);

        [ObserversRpc(ExcludeServer = true)]
        void ObsRearm(string load) => combat?.Rearmed(load);

        [ObserversRpc(ExcludeServer = true)]
        void ObsJettison(int stations) => combat?.Jettisoned(stations);

        [ObserversRpc(ExcludeServer = true)]
        void ObsDecoys(int flares, int bundles) => combat?.Dropped(flares, bundles);

        [ObserversRpc(ExcludeServer = true)]
        void ObsDamage(int stage) { if (combat != null) combat.damage = stage; }

        [ObserversRpc(ExcludeServer = true)]
        void ObsShotDown() => combat?.ShotDown();

        void OnBurst(FcShot shot, Vector3 point, bool blast)
        {
            if (shot.shooter == plane) ObsBurst(shot.serial, World(point), blast);
        }

        [ObserversRpc(ExcludeServer = true)]
        void ObsBurst(int serial, Vector3 point, bool blast)
        {
            FcOrdnance.Remove(serial);
            if (blast) FcFx.Flash(Local(point), 1.5f);
        }

        // ------------------------------------------------------------------ laser spots

        void Spots(float dt)
        {
            spotWait -= dt;
            if (spotWait > 0f) return;
            spotWait = SPOTS;
            int mine = plane.Entity.Id;
            foreach (FcSpot spot in FcLaser.Server.Spots)
                if (spot.owner == mine) ObsSpot(spot.owner, World(spot.position), spot.code);
        }

        [ObserversRpc(ExcludeServer = true)]
        void ObsSpot(int owner, Vector3 position, int code) => FcLaser.Heard.Put(owner, Local(position), code);
    }
}
