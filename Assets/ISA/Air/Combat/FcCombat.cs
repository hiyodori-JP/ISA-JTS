// Ported from ISA Flight Core (ISA_FC_AircraftComponent.c: arms, damage, stores, decoys). GPL-3.0-or-later.
using System.Collections.Generic;
using ISA.Core;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>
    /// 機体の兵装と被害。AircraftController と同じ GameObject に付く(AircraftController が作る)。
    /// Request* は操縦者の要求、Server* は権限側の判定、それ以外(Launched/Fired/...)は全機械で同じ結果を作る。
    /// ネットワークが無いときは Request* がそのまま Server* を呼ぶ。ネットワークは Requested/Approved のイベントでつなぐ。
    /// </summary>
    public class FcCombat : MonoBehaviour
    {
        const float SMOKING = 0.6f, BURNING = 0.3f, BURN_SHARE = 0.012f;

        public AircraftController Plane { get; private set; }
        public Loadout Loadout { get; private set; }
        public FcSensor Sensor { get; private set; }
        public CombatData Data => Plane.data.combat;
        public bool IsServer = true;

        /// <summary>サーバーが決めたこと(全員に配る)。ネットワーク層が購読する</summary>
        public event System.Action<int, string, int, Vector3, Vector3, Vector3, int, Vector3> LaunchApproved;
        public event System.Action<Vector3, Vector3, Vector3, int, int> GunApproved;
        public event System.Action<string> RearmApproved;
        public event System.Action<int> JettisonApproved;
        public event System.Action<int, int> DecoysApproved;
        public event System.Action<int> DamageStage;
        public event System.Action ShotDownApproved;
        /// <summary>操縦者の要求(クライアントならサーバーへ送る)。null ならその場で Server* を呼ぶ</summary>
        public System.Func<bool> SendToServer;

        public float health;
        public int damage;            // 0 sound, 1 smoking, 2 on fire
        public bool shotDown;
        public int jamming;           // 0 off, 1 aft, 2-3 all round
        public bool radarOn;
        public int radarLock;
        float radarHeard = -10f;
        bool blown, wreckShown;
        /// <summary>地面に落ちて爆発し、機体が消えた</summary>
        public bool Impacted { get; private set; }
        /// <summary>機体が地面に落ちて爆発した(どの機械でも。乗っていた人は死ぬ)</summary>
        public static event System.Action<AircraftController> Destroyed;

        readonly List<GameObject> hung = new List<GameObject>();
        readonly List<string> hungModel = new List<string>();
        bool storesDirty = true;
        ParticleSystem hurtSmoke, hurtFire;
        readonly List<FcTarget> found = new List<FcTarget>();

        public void Init(AircraftController plane)
        {
            Plane = plane;
            health = plane.data.structure.hitPoints;
            if (Data == null) return;
            Loadout = new Loadout();
            Loadout.Init(Data, plane.data.mass.fuelCapacity);
            plane.State.fuel = Loadout.fuel;
            Sensor = new FcSensor();
            Weigh();
        }

        public void ResetArms()
        {
            health = Plane.data.structure.hitPoints;
            damage = 0; shotDown = false; blown = false; wreckShown = false; Impacted = false; ShowModel(true);
            if (Loadout != null)
            {
                Loadout.Init(Data, Plane.data.mass.fuelCapacity);
                Plane.State.fuel = Loadout.fuel;
                Weigh();
            }
        }

        public FcState State => Plane.State;

        // ------------------------------------------------------------------ radar, jammer

        /// <summary>Server: does the radar radiate</summary>
        public bool RadarOn() => radarOn && FcWorld.Now - radarHeard < 3f && !State.crashed;
        public int Jamming() => FcWorld.Now - radarHeard >= 3f || State.crashed ? 0 : jamming;

        public void ServerRadar(bool on, int held, int jam)
        {
            radarOn = on; jamming = jam; radarLock = held; radarHeard = FcWorld.Now;
        }

        // ------------------------------------------------------------------ weight

        /// <summary>The weight and drag of what hangs, for the flight model</summary>
        public void Weigh()
        {
            if (Loadout == null) return;
            State.storesMass = Loadout.Mass(Data);
            State.storesDrag = Loadout.Drag(Data);
            storesDirty = true;
        }

        public Vector3 MuzzlePosition() => State.position + State.Turned(Data.gun.muzzle - Plane.data.mass.centreOfGravity);

        // ------------------------------------------------------------------ requests of the pilot

        bool Local => SendToServer == null || !SendToServer();

        /// <summary>aim: target point of a satellite guided bomb</summary>
        public void RequestLaunch(string weapon, int target, Vector3 aim)
        {
            int code = FcLaser.BombCode + (Loadout.wanted + 1) * 10000;
            if (Local) ServerLaunch(weapon, target, State.position, State.velocity, State.forward, aim, code);
            else Requested?.Invoke(new Request { kind = RequestKind.Launch, weapon = weapon, target = target, aim = aim, code = code, position = State.position, velocity = State.velocity, forward = State.forward });
        }

        public void RequestBomb(string weapon) => RequestLaunch(weapon, 0, Vector3.zero);

        public void RequestGun(int count)
        {
            if (Local) ServerGun(State.position, State.velocity, State.forward, count);
            else Requested?.Invoke(new Request { kind = RequestKind.Gun, count = count, position = State.position, velocity = State.velocity, forward = State.forward });
        }

        public void RequestRearm(string load)
        {
            if (Local) ServerRearm(load);
            else Requested?.Invoke(new Request { kind = RequestKind.Rearm, weapon = load });
        }

        /// <summary>Everything but the air to air missiles and the pod off the stations</summary>
        public void RequestJettison(bool onGround)
        {
            if (Local) ServerJettison(onGround, -1);
            else Requested?.Invoke(new Request { kind = RequestKind.Jettison, count = -1, flag = onGround });
        }

        /// <summary>The stations chosen on the jettison page, one bit each</summary>
        public void RequestStationJettison(int stations)
        {
            if (Local) ServerJettison(false, stations);
            else Requested?.Invoke(new Request { kind = RequestKind.Jettison, count = stations });
        }

        public void RequestDecoys(bool flare, bool chaff)
        {
            if (Local) ServerDecoys(flare, chaff);
            else Requested?.Invoke(new Request { kind = RequestKind.Decoys, flag = flare, flag2 = chaff });
        }

        public void RequestRadar(bool on, int held, int jam)
        {
            if (Local) ServerRadar(on, held, jam);
            else Requested?.Invoke(new Request { kind = RequestKind.Radar, flag = on, target = held, count = jam });
        }

        /// <summary>The aircraft's own laser, laid on a point by its pilot</summary>
        public void RequestLase(Vector3 spot)
        {
            if (FcLaser.TrainAg) return;
            int owner = Plane.Entity != null ? Plane.Entity.Id : 0;
            if (Local) FcLaser.Server.Put(owner, spot, FcLaser.TgpCode);
            else Requested?.Invoke(new Request { kind = RequestKind.Lase, aim = spot, code = FcLaser.TgpCode });
        }

        public enum RequestKind : byte { Launch, Gun, Rearm, Jettison, Decoys, Radar, Lase }

        public struct Request
        {
            public RequestKind kind;
            public string weapon;
            public int target, code, count;
            public bool flag, flag2;
            public Vector3 position, velocity, forward, aim;
        }

        public event System.Action<Request> Requested;

        /// <summary>Server: a request that came over the network</summary>
        public void Serve(Request r)
        {
            switch (r.kind)
            {
                case RequestKind.Launch: ServerLaunch(r.weapon, r.target, r.position, r.velocity, r.forward, r.aim, r.code); break;
                case RequestKind.Gun: ServerGun(r.position, r.velocity, r.forward, r.count); break;
                case RequestKind.Rearm: ServerRearm(r.weapon); break;
                case RequestKind.Jettison: ServerJettison(r.flag, r.count); break;
                case RequestKind.Decoys: ServerDecoys(r.flag, r.flag2); break;
                case RequestKind.Radar: ServerRadar(r.flag, r.target, r.count); break;
                case RequestKind.Lase: FcLaser.Server.Put(Plane.Entity != null ? Plane.Entity.Id : 0, r.aim, r.code); break;
            }
        }

        // ------------------------------------------------------------------ server

        /// <summary>The pilot's words are only believed near where the aircraft is known to be</summary>
        bool Believable(Vector3 position) => !State.crashed && Loadout != null && (position - State.position).sqrMagnitude < 300f * 300f;

        public void ServerLaunch(string weapon, int target, Vector3 position, Vector3 velocity, Vector3 forward, Vector3 aim, int code)
        {
            if (!Believable(position) || State.onGround) return;
            Loadout.wanted = code / 10000 - 1;
            code %= 10000;
            int station = Loadout.NextStation(Data, weapon);
            if (station < 0) return;
            int serial = FcOrdnance.NextSerial();
            int packed = station + code * 32;
            Launched(serial, weapon, packed, position, velocity, forward, target, aim, IsServer);
            LaunchApproved?.Invoke(serial, weapon, packed, position, velocity, forward, target, aim);
        }

        /// <summary>Every machine: one weapon has left a station</summary>
        public void Launched(int serial, string weapon, int packed, Vector3 position, Vector3 velocity, Vector3 forward, int target, Vector3 aim, bool authority)
        {
            int station = packed % 32;
            if (Loadout == null || station < 0 || station >= Loadout.left.Count) return;
            WeaponData data = Data.Arsenal.Weapon(weapon);
            if (data == null) return;
            Loadout.left[station] = Mathf.Max(0, Loadout.left[station] - 1);
            Weigh();

            FcShot shot = FcOrdnance.NewShot();
            shot.serial = serial;
            shot.weapon = data;
            shot.code = packed / 32;
            shot.authority = authority;
            shot.shooter = Plane;
            // from the place on the station that has just come free
            StationData spot = Data.stations[station];
            Vector3 from = spot.position - Plane.data.mass.centreOfGravity + spot.Canted(Loadout.HangPoint(Data, station, Loadout.left[station]));
            shot.position = position + State.Turned(from);
            // a missile leaves its rail ahead, a bomb is pushed off downward
            shot.velocity = data.Kind == WeaponKind.Bomb ? velocity - State.up * 1.5f : velocity + forward * 15f;
            shot.target = target;
            if (data.gps || data.Kind == WeaponKind.Maverick || data.Kind == WeaponKind.Harm) { shot.aim = aim; shot.hasAim = true; }
            FcOrdnance.Add(shot);
            if (data.Kind != WeaponKind.Bomb) Plane.Audio?.Play("missile");
        }

        public void ServerGun(Vector3 position, Vector3 velocity, Vector3 forward, int count)
        {
            if (!Believable(position) || State.onGround) return;
            count = Mathf.Clamp(count, 0, Mathf.Min(40, Loadout.rounds));
            if (count == 0) return;
            int left = Loadout.rounds - count;
            Fired(position, velocity, forward, count, left, IsServer);
            GunApproved?.Invoke(position, velocity, forward, count, left);
        }

        public void Fired(Vector3 position, Vector3 velocity, Vector3 forward, int count, int left, bool authority)
        {
            if (Loadout == null) return;
            Loadout.rounds = left;
            Weigh();
            AmmoData ammo = Data.Arsenal.Ammo(Loadout.ammo);
            GunData gun = Data.gun;
            Vector3 muzzle = position + State.Turned(gun.muzzle - Plane.data.mass.centreOfGravity);
            float spread = gun.dispersion * 0.001f;
            float rate = Mathf.Max(1f, gun.rate);
            Plane.Audio?.Gun(count / rate + 0.08f);
            for (int i = 0; i < count; i++)
            {
                FcShot shot = FcOrdnance.NewShot();
                shot.serial = FcOrdnance.NextSerial();
                shot.ammo = ammo;
                shot.authority = authority;
                shot.shooter = Plane;
                Vector3 way = (forward + State.right * Random.Range(-spread, spread) * 1.7f + State.up * Random.Range(-spread, spread) * 1.7f).normalized;
                shot.velocity = velocity + way * ammo.muzzleSpeed;
                // the rounds of one order leave one after the other, from where the muzzle will be by then
                shot.delay = i / rate;
                shot.position = muzzle + velocity * shot.delay;
                FcOrdnance.Add(shot);
            }
        }

        /// <summary>New load, on the ground and standing only</summary>
        public void ServerRearm(string load)
        {
            if (!State.onGround || State.crashed || State.velocity.sqrMagnitude > 4f) return;
            Rearmed(load);
            RearmApproved?.Invoke(load);
        }

        public void Rearmed(string load)
        {
            if (Loadout == null)
            {
                float.TryParse(load, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f);
                State.fuel = Mathf.Clamp(f, 0f, Plane.data.mass.fuelCapacity);
                return;
            }
            Loadout.Decode(Data, load, Plane.data.mass.fuelCapacity);
            Loadout.ForgetBore();
            State.fuel = Loadout.fuel;
            Weigh();
        }

        public void ServerJettison(bool onGround, int stations)
        {
            if (Loadout == null || State.crashed || (State.onGround && (stations >= 0 || !onGround))) return;
            Jettisoned(stations);
            JettisonApproved?.Invoke(stations);
        }

        public void Jettisoned(int stations)
        {
            if (Loadout == null) return;
            int pod = Loadout.PodStation(Data);
            for (int i = 0; i < Loadout.stores.Count; i++)
            {
                string id = Loadout.stores[i];
                if (string.IsNullOrEmpty(id) || i == pod || (stations & (1 << i)) == 0) continue;
                StoreData store = Data.Arsenal.Store(id);
                if (store == null) continue;
                WeaponData weapon = Data.Arsenal.Weapon(store.weapon);
                if (weapon != null && weapon.IsAirToAir()) continue;
                Loadout.Hang(Data, i, "");
            }
            // what was in the tanks that left is gone
            State.fuel = Mathf.Min(State.fuel, Loadout.FuelCapacity(Data, Plane.data.mass.fuelCapacity));
            Weigh();
        }

        /// <summary>One flare and one bundle of chaff</summary>
        public void ServerDecoys(bool wantFlare, bool wantChaff)
        {
            if (Loadout == null || State.crashed) return;
            bool flare = wantFlare && Loadout.flares > 0;
            bool chaff = wantChaff && Loadout.chaff > 0;
            if (!flare && !chaff) return;
            int flares = Loadout.flares - (flare ? 1 : 0);
            int bundles = Loadout.chaff - (chaff ? 1 : 0);
            Dropped(flares, bundles);
            DecoysApproved?.Invoke(flares, bundles);
            Vector3 away = State.velocity * 0.5f - State.up * 30f;
            FcOrdnance.Decoy(Plane, State.position - State.up * 3f, away, flare, chaff);
        }

        public void Dropped(int flares, int bundles)
        {
            if (Loadout == null) return;
            if (flares < Loadout.flares || bundles < Loadout.chaff) Plane.Audio?.Play("flare");
            FcFlares.Drop(Plane, State.velocity, Mathf.Max(0, Loadout.flares - flares), Mathf.Max(0, Loadout.chaff - bundles));
            Loadout.flares = flares;
            Loadout.chaff = bundles;
        }

        // ------------------------------------------------------------------ damage

        /// <summary>Server: struck by a weapon</summary>
        public void Hit(float amount)
        {
            if (!IsServer || shotDown || amount <= 0f) return;
            health -= amount;
            if (health > 0f)
            {
                float most = Plane.data.structure.hitPoints;
                int stage = health < most * BURNING ? 2 : health < most * SMOKING ? 1 : 0;
                if (stage != damage) { damage = stage; DamageStage?.Invoke(stage); }
                return;
            }
            ShotDown();
            ShotDownApproved?.Invoke();
            Debug.Log("[ISA_FC] crashed: shot down, no hit points left");
        }

        public void ShotDown()
        {
            shotDown = true;
            State.crashed = true;
            State.crashReason = "shot down";
            // 撃墜されたら、エンジンも操縦も効かない。あとは落ちるだけ
            State.engine = EngineState.Off;
            State.throttleIdle = false;
            Plane.Inputs.throttle = 0f;
            Plane.Inputs.pitch = Plane.Inputs.roll = Plane.Inputs.yaw = 0f;
        }

        void Update()
        {
            if (Plane == null) return;
            float dt = Time.deltaTime;
            if (IsServer && damage >= 2 && !shotDown) Hit(Plane.data.structure.hitPoints * BURN_SHARE * dt);
            if (Plane.simulate && Sensor != null && Plane.playerInput && Sensor.Look(Plane, dt, found))
            {
                foreach (var t in found) FcContacts.Put(t.id, t.position, t.velocity, t.forward, t.flags);
                FcLaser.Server.Prune();
                foreach (var lit in FcLaser.Server.Spots) FcLaser.Heard.Put(lit.owner, lit.position, lit.code);
            }
            ShowDamage();
            ShowWreck();
            Impact();
            if (storesDirty && Loadout != null) ShowStores();
        }

        /// <summary>Smoke, fire and the fireball, on every machine that draws</summary>
        void ShowDamage()
        {
            if (hurtSmoke == null)
            {
                Vector3 engine = Plane.data.mass.centreOfGravity - new Vector3(0, 0, 3);
                hurtSmoke = FcFx.Attach(transform, FxKind.HurtSmoke, engine);
                hurtFire = FcFx.Attach(transform, FxKind.Fire, engine);
            }
            float smoke = damage >= 1 || State.crashed ? 1f : 0f;
            float fire = State.crashed || damage >= 2 ? 1f : 0f;
            FcFx.Show(hurtSmoke, smoke, 40f);
            FcFx.Show(hurtFire, fire, 50f);
            if (!State.crashed || blown) return;
            blown = true;
            // what hits the ground stops there; shot down high up, what is left of her still falls
            if (State.onGround || State.position.y - FcWorld.Surface(State.position) < 8f) State.velocity = Vector3.zero;
            FcFx.Flash(State.position, 2f);
        }

        /// <summary>落ちた機体が地面に着いたら、大きく爆発して消える</summary>
        void Impact()
        {
            if (!State.crashed || Impacted) return;
            if (State.engine != EngineState.Off) { State.engine = EngineState.Off; Plane.Inputs.throttle = 0f; }
            float above = State.position.y - FcWorld.Surface(State.position);
            if (!(State.onGround || above < 4f || State.velocity.sqrMagnitude < 0.25f && above < 30f)) return;
            Impacted = true;
            State.velocity = Vector3.zero;
            FcFx.Flash(State.position, 6f);
            FcFx.Flash(State.position + Vector3.up * 6f, 4f);
            ShowModel(false);
            Debug.Log($"[ISA_FC] {Plane.data.displayName} hit the ground and blew up ({State.crashReason})");
            Destroyed?.Invoke(Plane);
        }

        void ShowModel(bool on)
        {
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
                if (!(r is ParticleSystemRenderer)) r.enabled = on;
            foreach (Collider c in GetComponentsInChildren<Collider>(true)) c.enabled = on;
        }

        void ShowWreck()
        {
            if (!State.crashed || wreckShown || !IsServer) return;
            wreckShown = true;
            Debug.Log($"[ISA_FC] {Plane.data.displayName} destroyed at {State.position}");
            if (Plane.Entity != null) Plane.Entity.destroyed = true;
            // the explosion itself, deadly to whoever is close by
            int n = Physics.OverlapSphereNonAlloc(State.position, 15f, near, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (!near[i].transform.IsChildOf(transform)) WorldDamage.Apply(near[i], 300f, State.position, DamageKind.Explosive, Plane.Entity != null ? Plane.Entity.Id : 0);
        }

        static readonly Collider[] near = new Collider[32];

        // ------------------------------------------------------------------ stores seen on the stations

        /// <summary>The weapons seen on their stations, with their racks. 変わった局だけ作り直す</summary>
        void ShowStores()
        {
            storesDirty = false;
            CombatData combat = Data;
            for (int i = 0; i < Loadout.stores.Count; i++)
            {
                if (i >= hung.Count) { hung.Add(null); hungModel.Add(""); }
                string rack = "", model = "";
                string mount = Loadout.MountModel(combat, i);
                int count = 0;
                StoreData store = combat.Arsenal.Store(Loadout.stores[i]);
                if (store != null)
                {
                    rack = store.rack ?? "";
                    WeaponData weapon = combat.Arsenal.Weapon(store.weapon);
                    if (weapon == null) { model = store.model ?? ""; count = 1; }
                    else
                    {
                        model = weapon.model ?? "";
                        count = Loadout.left[i];
                        if (rack.Length == 0) count = Mathf.Min(count, 1);
                    }
                    if (model.Length == 0) count = 0;
                }
                string shown = rack.Length > 0 || count > 0 || !string.IsNullOrEmpty(mount) ? $"{mount} {rack} {model} {count}" : "";
                if (shown == hungModel[i]) continue;
                if (hung[i] != null) Destroy(hung[i]);
                hung[i] = null;
                hungModel[i] = shown;
                if (shown.Length == 0) continue;

                // the rail or pylon at the station's point, square to the skin there, the rest hung on it
                StationData spot = combat.stations[i];
                spot.Frame(out Vector3 fx, out Vector3 fy, out Vector3 fz, out Vector3 origin);
                Quaternion frameRot = Quaternion.LookRotation(fz, fy);
                var holder = new GameObject("Station" + spot.Name());
                holder.transform.SetParent(transform, false);
                holder.transform.SetLocalPositionAndRotation(origin, frameRot);
                hung[i] = holder;
                Transform root = holder.transform;
                if (!string.IsNullOrEmpty(mount))
                {
                    var m = FcModels.Spawn(mount, holder.transform, Vector3.zero, Quaternion.identity);
                    if (m != null) root = m.transform;
                }
                if (rack.Length == 0)
                {
                    if (count > 0) FcModels.Spawn(model, root, Loadout.HangPoint(combat, i, 0), Quaternion.identity);
                    continue;
                }
                Vector3 foot = Loadout.Foot(combat, i);
                var carrier = FcModels.Spawn(rack, root, foot, Quaternion.identity);
                if (carrier == null) continue;
                for (int k = 0; k < count; k++)
                    FcModels.Spawn(model, carrier.transform, Loadout.HangPoint(combat, i, k) - foot, Quaternion.identity);
            }
        }

        void OnDestroy()
        {
            foreach (var h in hung) if (h != null) Destroy(h);
        }
    }

    /// <summary>The flares and chaff seen leaving an aircraft: each flare a burning ball, falling and slowing in the air</summary>
    public static class FcFlares
    {
        const float BURN = 4.5f, DRAG = 0.9f;

        struct Flare { public Vector3 place, speed; public float age; }
        static readonly List<Flare> flares = new List<Flare>();
        static FcFlareRunner runner;

        static FcFlares() => WorldSpace.OriginShifted += d =>
        {
            for (int i = 0; i < flares.Count; i++) { var f = flares[i]; f.place += d; flares[i] = f; }
        };

        public static void Drop(AircraftController aircraft, Vector3 velocity, int count, int bundles)
        {
            if (aircraft == null) return;
            Transform t = aircraft.transform;
            // the dispensers sit under the rear fuselage, firing down and out to either side
            Vector3 rear = t.position - t.forward * 5f - t.up * 0.8f;
            for (int i = 0; i < count; i++)
            {
                float side = Random.value < 0.5f ? -1f : 1f;
                Vector3 away = t.right * side * Random.Range(12f, 22f) - t.up * Random.Range(18f, 28f);
                flares.Add(new Flare { place = rear + t.right * side * 0.6f, speed = velocity + away });
            }
            for (int j = 0; j < bundles; j++) FcFx.Burst(FxKind.Chaff, rear - t.up * 2f, 12);
            if (runner == null && flares.Count > 0) runner = new GameObject("FcFlares").AddComponent<FcFlareRunner>();
        }

        internal static void Tick(float dt)
        {
            float decay = Mathf.Exp(-DRAG * dt);
            for (int i = flares.Count - 1; i >= 0; i--)
            {
                Flare f = flares[i];
                f.age += dt;
                if (f.age > BURN) { flares[i] = flares[flares.Count - 1]; flares.RemoveAt(flares.Count - 1); continue; }
                f.speed = f.speed * decay - Vector3.up * 9.81f * dt;
                f.place += f.speed * dt;
                flares[i] = f;
                // 光る玉と煙: 共有のシステムに数粒ずつ出す(フレアごとの GameObject なし)
                FcFx.Burst(FxKind.Flare, f.place, 1);
                if (Time.frameCount % 2 == 0) FcFx.Burst(FxKind.Smoke, f.place, 1, 0.6f);
            }
        }
    }

    class FcFlareRunner : MonoBehaviour
    {
        void Update() => FcFlares.Tick(Mathf.Min(Time.deltaTime, 0.1f));
    }
}
