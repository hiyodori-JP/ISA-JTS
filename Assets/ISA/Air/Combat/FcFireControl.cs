// Ported from ISA Flight Core (ISA_FC_FireControl.c). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    public enum MasterMode { NAV, AA, AG, DGFT, MSL }
    public enum Delivery { CCIP, CCRP, STRF }

    /// <summary>A radar missile on its way, as the computer counts it</summary>
    public class FcFlyout
    {
        public int serial, target;
        public float toActive, toImpact, pole, ended;
    }

    /// <summary>Where the pilot's head looks (set by the cockpit camera) and the helmet sight switch</summary>
    public static class FcHelmet
    {
        public static bool On = true;
        public static bool Look;
        public static Vector3 LookAhead = Vector3.forward;   // in the aircraft's axes
    }

    /// <summary>
    /// 火器管制コンピューター(パイロット側): マスターモード、選択兵装、照準計算、発射命令。F-16C 準拠。
    /// 最適化: 飛翔中ミサイルの照合は serial 辞書、ガンファネルは固定長配列、重い計算(射程・予測)は 0.2–0.5 s 間隔。
    /// </summary>
    public class FcFireControl
    {
        const float MILE = 1852f, GUN_RANGE = 1220f, BURST = 0.1f, LASE_AFTER = 4f;
        public const float MAV_WARM = 180f;

        readonly FcCombat combat;
        readonly AircraftController plane;
        CombatData Data => combat.Data;
        Loadout Load => combat.Loadout;

        public readonly FcRadar radar;
        public readonly FcMaverickSight maverick = new FcMaverickSight();
        public readonly FcHarmSight harm = new FcHarmSight();
        public readonly FcHts hts = new FcHts();
        public readonly FcTargetPod pod = new FcTargetPod();
        public Soi soi = Soi.FCR;
        public bool podPage, laserArm, radarOff, lasing;
        float laseFrom, laseUntil, laseWait, fovPressed, tmsRight = -1f;
        MasterMode baseMode = MasterMode.NAV, overrideMode = MasterMode.NAV;
        public bool arm, simulate, inhibit, mavPower, harmPower;
        public float mavWarm;
        public bool podPower = true;
        bool podWasOn;
        public bool backupRelease;
        public bool pair;
        public int pulses = 1, spacing = 150, fuze;
        int pulsesLeft;
        float pulseWait;
        public bool jettisonPage;
        public int jettison;
        public bool aaGun;
        public Delivery delivery = Delivery.CCIP;
        string aaMissile = "AIM120C", mslMissile = "AIM120C", dgftMissile = "AIM9M";
        public string ground = "MK82";
        readonly RadarMode[] radarMode = { RadarMode.RWS, RadarMode.RWS, RadarMode.GM, RadarMode.ACM20, RadarMode.RWS };

        float spin, rounds, burst;
        public bool firing;
        bool triggerDown, pickleDown;

        public bool impact;
        public Vector3 impactPoint;
        public float impactTime;
        public bool designated, inZone;
        public Vector3 target;
        public float toRelease = -1f, steer;
        float along;
        bool released;
        public int seeker;
        public bool seekerLive, uncaged;
        int followed;
        public float rangeMax, rangeEscape, rangeMin;
        float zoneWait;
        public float preActive = -1f, preImpact = -1f, prePole;
        public readonly List<FcFlyout> flyouts = new List<FcFlyout>();
        readonly Dictionary<int, FcFlyout> flyoutBySerial = new Dictionary<int, FcFlyout>();
        readonly HashSet<int> stillFlying = new HashSet<int>();
        readonly List<FcShot> flying = new List<FcShot>();
        float flyoutWait;
        public bool pipper;
        public Vector3 pipperPoint;
        public readonly Vector3[] funnel = new Vector3[6];
        public int funnelCount;
        public float boresighted = -10f;

        public FcFireControl(FcCombat combat)
        {
            this.combat = combat;
            plane = combat.Plane;
            radar = new FcRadar(Data.radar);
            ISA.Core.WorldSpace.OriginShifted += d => { target += d; impactPoint += d; pipperPoint += d; };
        }

        public MasterMode Master() => overrideMode != MasterMode.NAV ? overrideMode : baseMode;
        public MasterMode OverrideMode() => overrideMode;

        public bool Missiles()
        {
            var m = Master();
            return m == MasterMode.MSL || m == MasterMode.DGFT || m == MasterMode.AA && !aaGun;
        }

        public bool Gun()
        {
            var m = Master();
            return m == MasterMode.DGFT || m == MasterMode.AA && aaGun || m == MasterMode.AG && delivery == Delivery.STRF;
        }

        public bool Bombs() => Selected(WeaponKind.Bomb);
        public bool Maverick() => Selected(WeaponKind.Maverick);
        public bool Harm() => Selected(WeaponKind.Harm);

        public void TogglePower()
        {
            if (inhibit) return;
            if (Maverick()) mavPower = !mavPower;
            else if (Harm()) harmPower = !harmPower;
        }

        bool Selected(WeaponKind kind)
        {
            if (Master() != MasterMode.AG || delivery == Delivery.STRF) return false;
            WeaponData w = GroundData();
            return w != null && w.Kind == kind;
        }

        public WeaponData GroundData() => Data.Arsenal.Weapon(ground);

        /// <summary>Where the pod's turret is</summary>
        public Vector3 PodEye()
        {
            FcState s = plane.State;
            int station = Load.PodStation(Data);
            if (station < 0) return s.position;
            Vector3 at = Data.stations[station].position - plane.data.mass.centreOfGravity;
            return s.position + s.Turned(at + new Vector3(0f, -0.35f, 1.2f));
        }

        bool AirMaster()
        {
            var m = Master();
            return m == MasterMode.AA || m == MasterMode.DGFT || m == MasterMode.MSL;
        }

        public bool PodSoi() => soi == Soi.TGP;
        public bool WeaponSoi() => soi == Soi.WPN && (Maverick() || Harm());
        public bool HadSoi() => soi == Soi.HAD && hts.Active();

        /// <summary>The next radar of the HARM targeting system becomes the target point</summary>
        public void HandOver()
        {
            FcTarget t = hts.Step();
            if (t == null) return;
            DropGroundTrack();
            pod.Slave();
            target = t.At(FcWorld.Now);
            designated = true;
            harm.selected = t.id;
            if (Harm()) harm.mode = HarmMode.POS;
        }

        public void CycleSoi()
        {
            if (soi == Soi.FCR && pod.aboard) soi = Soi.TGP;
            else if ((soi == Soi.FCR || soi == Soi.TGP) && hts.Active()) soi = Soi.HAD;
            else if (soi != Soi.WPN && (Maverick() || Harm())) soi = Soi.WPN;
            else soi = Soi.FCR;
            if (soi == Soi.TGP) podPage = true;
            else if (soi == Soi.WPN) podPage = false;
        }

        void WeaponSelected()
        {
            if (Maverick() || Harm()) { soi = Soi.WPN; podPage = false; }
            else if (soi == Soi.WPN) soi = Soi.FCR;
        }

        void DropGroundTrack()
        {
            if (!radar.IsAirMode()) radar.bug = 0;
        }

        public string Missile() => Master() == MasterMode.DGFT ? dgftMissile : Master() == MasterMode.MSL ? mslMissile : aaMissile;
        public WeaponData MissileData() => Data.Arsenal.Weapon(Missile());

        void SetMissile(string w)
        {
            if (Master() == MasterMode.DGFT) dgftMissile = w;
            else if (Master() == MasterMode.MSL) mslMissile = w;
            else aaMissile = w;
        }

        void Remember()
        {
            if (radar.mode != RadarMode.AGR) radarMode[(int)Master()] = radar.mode;
        }

        void Recall()
        {
            RadarMode m = radarMode[(int)Master()];
            if (Bombs() && delivery != Delivery.CCRP || Master() == MasterMode.AG && delivery == Delivery.STRF) m = RadarMode.AGR;
            radar.SetMode(m);
            zoneWait = 0f;
            WeaponSelected();
        }

        public void PressAA() { jettisonPage = false; Remember(); baseMode = baseMode == MasterMode.AA ? MasterMode.NAV : MasterMode.AA; Recall(); }
        public void PressAG() { jettisonPage = false; Remember(); baseMode = baseMode == MasterMode.AG ? MasterMode.NAV : MasterMode.AG; Recall(); }
        public void PressOverride(MasterMode m) { jettisonPage = false; Remember(); overrideMode = overrideMode == m ? MasterMode.NAV : m; Recall(); }
        public void ToggleArm() { arm = !arm; simulate = false; }

        public void CycleSubMode()
        {
            if (Master() == MasterMode.AA) { aaGun = !aaGun; return; }
            if (Master() != MasterMode.AG) return;
            Remember();
            if (Maverick() && maverick.mode != MaverickMode.BORE) maverick.CycleMode();
            else if (Harm() && harm.mode == HarmMode.HAS) harm.mode = HarmMode.POS;
            else if (Maverick() || Harm())
            {
                maverick.mode = MaverickMode.PRE;
                maverick.Reset();
                harm.mode = HarmMode.HAS;
                delivery = Delivery.STRF;
            }
            else delivery = (Delivery)(((int)delivery + 1) % 3);
            Recall();
        }

        public void StepWeapon()
        {
            if (Master() == MasterMode.AG)
            {
                Remember();
                ground = Load.NextWeapon(Data, ground, false);
                maverick.Reset();
                Recall();
            }
            else if (Master() != MasterMode.NAV) SetMissile(Load.NextWeapon(Data, Missile(), true));
        }

        public void CycleRadarMode()
        {
            RadarMode m = radar.mode;
            if (m == RadarMode.AGR) return;
            if (m == RadarMode.GM) m = RadarMode.SAR;
            else if (m == RadarMode.SAR) m = RadarMode.GMT;
            else if (m == RadarMode.GMT) m = RadarMode.SEA;
            else if (m == RadarMode.SEA) m = RadarMode.GM;
            else if (m == RadarMode.BORE) m = RadarMode.RWS;
            else m = m + 1;
            if (Master() == MasterMode.NAV && radar.mode == RadarMode.BORE) m = RadarMode.GM;
            else if (Master() == MasterMode.NAV && radar.mode == RadarMode.SEA) m = RadarMode.RWS;
            radar.SetMode(m);
        }

        bool PodHolds() => pod.Active() && !pod.air && pod.track != PodTrack.SLAVE;

        /// <summary>BSGT: what is left between the pod's and the missile's lines of sight is this station's error from now on</summary>
        public void Boresight()
        {
            int station = Load.NextStation(Data, ground);
            if (!Maverick() || station < 0 || !maverick.locked || !PodHolds()) return;
            Load.SetBore(station, maverick.OffFrom(plane.State, pod.point, PodEye()));
            boresighted = FcWorld.Now;
        }

        public void StepStation() { Load.StepStation(Data, ground); maverick.Reset(); }

        public int MaverickStation()
        {
            int station = Load.NextStation(Data, ground);
            return station < 0 ? 0 : Data.stations[station].number;
        }

        /// <summary>Target management forward</summary>
        public void Designate()
        {
            if (HadSoi()) { HandOver(); return; }
            if (PodSoi()) { if (pod.Active()) pod.TrackPoint(PodEye()); return; }
            if (WeaponSoi() && Maverick())
            {
                maverick.Lock(plane.State, GroundData());
                if (maverick.locked && !PodHolds()) { target = maverick.point; designated = true; }
                return;
            }
            if (WeaponSoi() && Harm() && harm.mode == HarmMode.HAS) { harm.Step(); return; }
            if (!radar.IsAirMode()) pod.Slave();
            if (radar.mode == RadarMode.SAR)
            {
                if (!radar.image || !radar.sar.Done()) return;
                target = radar.PatchPoint();
                designated = true;
                return;
            }
            bool took = radar.Designate();
            if (radar.IsAirMode() || took) return;
            FcState s = plane.State;
            float az = radar.cursorAzimuth * Mathf.Deg2Rad;
            Vector3 ahead = FcRadar.Level(s);
            Vector3 aside = new Vector3(ahead.z, 0f, -ahead.x);
            float range = radar.cursorRange * radar.ScaleMiles() * MILE;
            target = s.position + ahead * (Mathf.Cos(az) * range) + aside * (Mathf.Sin(az) * range);
            target.y = FcWorld.Surface(target);
            designated = true;
        }

        /// <summary>Target management aft</summary>
        public void Reject()
        {
            if (HadSoi()) { hts.selected = 0; designated = false; }
            else if (PodSoi())
            {
                if (pod.track == PodTrack.SLAVE && !pod.snowplow && !pod.lst) { DropGroundTrack(); designated = false; }
                pod.snowplow = false;
                pod.Slave();
            }
            else if (WeaponSoi() && Maverick()) maverick.Slaved();
            else if (WeaponSoi() && Harm() && harm.mode == HarmMode.HAS) harm.selected = 0;
            else if (Master() == MasterMode.AG && designated && radar.bug == 0) designated = false;
            else radar.Reject();
        }

        /// <summary>The cursor keys go to the sensor of interest</summary>
        public void Slew(float across, float away, float dt)
        {
            if (PodSoi())
            {
                if (pod.Slew(PodEye(), across, away, dt) && !pod.air && !pod.snowplow)
                {
                    DropGroundTrack();
                    target = pod.point;
                    designated = true;
                }
                return;
            }
            pod.Slew(Vector3.zero, 0f, 0f, dt);
            if (HadSoi()) return;
            if (WeaponSoi() && Maverick()) maverick.Slew(plane.State, across, away, dt);
            else radar.Slew(across, away, dt);
        }

        public void StepTarget()
        {
            if (PodSoi()) return;
            if (HadSoi()) { HandOver(); return; }
            if (WeaponSoi() && Harm() && harm.mode == HarmMode.HAS) { harm.Step(); return; }
            radar.Retake();
            radar.Step();
        }

        /// <summary>Pod: let go within half a second for area track, held longer for inertial track</summary>
        public void TargetSwitch(bool held, float dt)
        {
            if (!PodSoi() || !pod.Active()) { tmsRight = -1f; return; }
            if (held)
            {
                if (tmsRight < 0f) tmsRight = 0f;
                bool shortPress = tmsRight < 0.5f;
                tmsRight += dt;
                if (shortPress && tmsRight >= 0.5f) pod.TrackInertial();
                return;
            }
            if (tmsRight >= 0f && tmsRight < 0.5f) pod.TrackArea();
            tmsRight = -1f;
        }

        public void CycleSensorOrRadar() { if (PodSoi()) pod.CycleSensor(); else CycleRadarMode(); }

        public void NarrowOrWiden()
        {
            if (PodSoi())
            {
                float now = FcWorld.Now;
                if (now - fovPressed < 0.5f) { pod.CycleFov(-1); pod.ToggleXr(); fovPressed = 0f; }
                else { pod.CycleFov(1); fovPressed = now; }
            }
            else if (WeaponSoi() && Maverick()) maverick.narrow = !maverick.narrow;
            else radar.CycleAzimuth();
        }

        public void BarsOrSpotTracker() { if (PodSoi()) pod.ToggleSpotTracker(); else radar.CycleBars(); }
        public void Knob(float way, float dt) { if (PodSoi()) pod.Zoom(way, dt); else radar.Tilt(way, dt); }
        public void ToggleSnowplow() => pod.ToggleSnowplow();
        public void TogglePodStandby() => pod.overrideStandby = !pod.overrideStandby;
        public void ToggleLaser() => laserArm = !laserArm;

        /// <summary>Keeps the pod and the system point of interest together</summary>
        void Pod(FcState s, float dt)
        {
            int station = Load.PodStation(Data);
            pod.aboard = station >= 0;
            if (pod.aboard) pod.startTime = Data.Arsenal.Store(Load.stores[station]).startTime;
            else if (soi == Soi.TGP) soi = Soi.FCR;
            if (!pod.aboard) podPage = false;
            if (soi == Soi.WPN && !Maverick() && !Harm()) soi = Soi.FCR;
            pod.ownId = plane.Entity != null ? plane.Entity.Id : 0;
            Vector3 eye = PodEye();
            Vector3 aim;
            bool free = false, isTarget = false;
            FcTrack bug = radar.Bugged();
            if (AirMaster())
            {
                if (bug != null && radar.IsAirMode()) { aim = bug.At(FcWorld.Now); isTarget = true; }
                else
                {
                    free = true;
                    Vector3 ahead = FcRadar.Level(s);
                    Vector3 aside = new Vector3(ahead.z, 0f, -ahead.x);
                    float turn = radar.cursorAzimuth * Mathf.Deg2Rad, rise = radar.elevation * Mathf.Deg2Rad;
                    Vector3 way = (ahead * Mathf.Cos(turn) + aside * Mathf.Sin(turn)) * Mathf.Cos(rise) + Vector3.up * Mathf.Sin(rise);
                    aim = eye + way * 20000f;
                }
            }
            else if (bug != null && !radar.IsAirMode() && pod.track == PodTrack.SLAVE) { aim = bug.At(FcWorld.Now); isTarget = true; }
            else if (impact) aim = impactPoint;
            else if (designated) { aim = target; isTarget = true; }
            else { aim = eye + s.forward * 2000f; free = true; }
            pod.free = free;
            pod.isTarget = isTarget;
            pod.Update(s, eye, dt, AirMaster(), aim);
            bool on = podPower && pod.aboard;
            if (on && !podWasOn) podPage = true;
            podWasOn = on;
            if (pod.Active() && !pod.air && (pod.track != PodTrack.SLAVE || pod.spotFound))
            {
                DropGroundTrack();
                target = pod.point;
                designated = true;
            }
        }

        /// <summary>The pod's laser: armed, it fires while the trigger is held, and by itself for the end of a laser bomb's fall</summary>
        void Lase(FcState s, bool trigger, float dt)
        {
            laseWait -= dt;
            float now = FcWorld.Now;
            bool held = trigger && !AirMaster() && !Gun();
            bool timed = now >= laseFrom && now < laseUntil;
            lasing = (held || timed) && laserArm && podPower && !inhibit && !s.onGround && !s.crashed && pod.CanLase(PodEye());
            if (!lasing || laseWait > 0f) return;
            laseWait = 0.2f;
            combat.RequestLase(pod.point);
        }

        public void Update(float dt, bool trigger, bool pickle)
        {
            FcState s = plane.State;
            FcContacts.Prune();
            radar.Update(s, dt, !s.onGround && !s.crashed && !radarOff);
            if (Load.Count(Data, Missile()) == 0) SetMissile(Load.NextWeapon(Data, Missile(), true));
            if (Load.Count(Data, ground) == 0)
            {
                string next = Load.NextWeapon(Data, ground, false);
                if (next != ground)
                {
                    ground = next;
                    maverick.Reset();
                    if (Master() == MasterMode.AG) Recall();
                }
            }
            Seeker(s);
            Zone(s, dt);
            CountDown(s, dt);
            Bombsight(s);
            Gunsight(s);
            Pod(s, dt);
            hts.Update(s, Load.HasHts(Data), dt);
            if (soi == Soi.HAD && !hts.Active()) soi = Soi.FCR;
            if (inhibit) { mavPower = false; harmPower = false; }
            mavWarm = mavPower ? mavWarm + dt : 0f;
            maverick.on = mavWarm >= MAV_WARM;
            harm.on = harmPower;
            if (!maverick.on) maverick.Reset();
            if (Maverick() && maverick.on)
            {
                int station = Load.NextStation(Data, ground);
                Vector3 bore = Vector3.zero;
                if (station >= 0)
                {
                    bore = Load.Bore(station);
                    StationData st = Data.stations[station];
                    maverick.rail = st.position + st.Canted(Load.HangPoint(Data, station, Load.left[station] - 1)) - plane.data.mass.centreOfGravity;
                }
                maverick.Update(s, GroundData(), designated, target, bore, PodEye());
                if (PodHolds()) maverick.Handoff(s, GroundData(), pod.point, PodEye(), dt);
            }
            if (Harm()) harm.Update(s, GroundData(), designated, target);
            Lase(s, trigger, dt);

            bool free = !s.onGround && !s.crashed && arm && !inhibit;
            pickle = pickle || backupRelease;
            if (jettisonPage)
            {
                free = false;
                if (pickle && !pickleDown && jettison != 0 && !s.onGround && !s.crashed && s.gear < 0.5f)
                {
                    combat.RequestStationJettison(jettison);
                    jettison = 0;
                }
            }
            Ripple(s, free && pickle, dt);
            bool pulled = trigger && !triggerDown;
            bool picked = pickle && !pickleDown;
            triggerDown = trigger;
            pickleDown = pickle;
            if (!pickle) released = false;
            Shoot(dt, trigger && free && Gun() && Load.rounds > 0);
            if (!free) return;
            if (Missiles() && (picked || pulled && !Gun())) Launch();
            if (picked && (Maverick() || Harm()) && Load.Count(Data, ground) > 0) LaunchGround();
            if (!Bombs() || Load.Count(Data, ground) == 0) return;
            WeaponData bomb = Data.Arsenal.Weapon(ground);
            if (bomb != null && bomb.gps)
            {
                if (picked && delivery == Delivery.CCRP && designated) combat.RequestLaunch(ground, 0, target);
            }
            else if (delivery == Delivery.CCIP && picked) Release();
            else if (delivery == Delivery.CCRP && pickle && !released && designated && toRelease >= 0f && toRelease <= 0.05f && Mathf.Abs(steer) < 10f)
            {
                released = true;
                Release();
            }
        }

        void Release()
        {
            Pulse();
            pulsesLeft = pulses - 1;
            pulseWait = 0f;
        }

        /// <summary>A laser guided bomb has been let go: when the laser is to come on for it</summary>
        void TimeLaser()
        {
            WeaponData bomb = Data.Arsenal.Weapon(ground);
            if (bomb == null || bomb.Seeker != SeekerKind.Laser || delivery != Delivery.CCRP || !laserArm) return;
            FcState s = plane.State;
            FcOrdnance.Impact(bomb, null, s.position, s.velocity, 90f, out _, out float time);
            float now = FcWorld.Now;
            float from = now + Mathf.Max(0f, time - FcLaser.LaserTime);
            if (now >= laseUntil || from < laseFrom) laseFrom = from;
            laseUntil = Mathf.Max(laseUntil, now + time + LASE_AFTER);
        }

        void Pulse()
        {
            TimeLaser();
            combat.RequestBomb(ground);
            if (pair && Load.Count(Data, ground) > 1) combat.RequestBomb(ground);
        }

        void Ripple(FcState s, bool held, float dt)
        {
            if (pulsesLeft <= 0) return;
            if (!held || !Bombs() || Load.Count(Data, ground) == 0) { pulsesLeft = 0; return; }
            float over = new Vector2(s.velocity.x, s.velocity.z).magnitude;
            float apart = Mathf.Clamp(spacing * 0.3048f / Mathf.Max(50f, over), 0.03f, 3f);
            pulseWait += dt;
            if (pulseWait < apart) return;
            pulseWait -= apart;
            pulsesLeft--;
            Pulse();
        }

        /// <summary>May the stores of this station be thrown off: tanks and what is used against the ground</summary>
        public bool Jettisonable(int station)
        {
            StoreData store = Data.Arsenal.Store(Load.stores[station]);
            if (store == null) return false;
            if (store.fuel > 0f) return true;
            WeaponData w = Data.Arsenal.Weapon(store.weapon);
            return w != null && !w.IsAirToAir();
        }

        public void ToggleJettisonPage() { jettisonPage = !jettisonPage; jettison = 0; }

        public void ChooseJettison(int number)
        {
            for (int i = 0; i < Data.stations.Count; i++)
            {
                if (Data.stations[i].number != number || !Jettisonable(i)) continue;
                jettison ^= 1 << i;
            }
        }

        void Launch()
        {
            WeaponData m = MissileData();
            if (m == null || Load.Count(Data, m.id) == 0) return;
            int t = 0;
            if (m.Kind == WeaponKind.IrMissile) { t = seeker; uncaged = false; }
            else
            {
                FcTrack bug = radar.Bugged();
                if (bug != null && radar.IsAirMode()) t = bug.id;
            }
            combat.RequestLaunch(m.id, t, Vector3.zero);
        }

        void LaunchGround()
        {
            if (Maverick())
            {
                if (!maverick.Ready()) return;
                combat.RequestLaunch(ground, maverick.lockId, maverick.point);
                maverick.Break();
                return;
            }
            if (!harm.on) return;
            if (harm.mode == HarmMode.POS)
            {
                if (designated) combat.RequestLaunch(ground, 0, target);
                return;
            }
            FcTarget chosen = harm.Chosen();
            if (chosen != null) combat.RequestLaunch(ground, chosen.id, chosen.position);
        }

        void Shoot(float dt, bool fire)
        {
            firing = fire;
            if (!fire) { spin = rounds = burst = 0f; return; }
            spin += dt;
            float speed = Mathf.Min(1f, spin / Mathf.Max(0.01f, Data.gun.spinUp));
            rounds += Data.gun.rate * speed * dt;
            burst += dt;
            if (burst < BURST || rounds < 1f) return;
            int count = (int)rounds;
            rounds -= count;
            burst = 0f;
            combat.RequestGun(count);
        }

        /// <summary>The button on the throttle: lets the seeker follow what it has caught, and cages it again</summary>
        public void ToggleUncage()
        {
            if (uncaged) uncaged = false;
            else if (seekerLive && seeker != 0) { uncaged = true; followed = seeker; }
        }

        static float IrReach(WeaponData m, FcTarget t, Vector3 sight)
        {
            float behind = Vector3.Dot(t.forward, sight);
            if (!m.allAspect && behind < 0.4f) return -1f;
            float reach = m.seekerRange * (0.7f + 0.3f * behind);
            if ((t.flags & FcTarget.HOT) != 0) reach *= 1.4f;
            return reach;
        }

        bool Follows(WeaponData m, FcState s, FcTarget t, float now)
        {
            Vector3 way = t.At(now) - s.position;
            float d = way.magnitude;
            Vector3 sight = way / Mathf.Max(0.01f, d);
            float reach = IrReach(m, t, sight);
            return reach >= 0f && d <= reach && Vector3.Dot(sight, s.forward) > Mathf.Cos(m.seekerGimbal * Mathf.Deg2Rad);
        }

        /// <summary>The heat seeker: laid on the radar's target if it can be, else on what stands before the nose</summary>
        void Seeker(FcState s)
        {
            seeker = 0;
            seekerLive = false;
            WeaponData m = MissileData();
            if (!Missiles() || m == null || m.Kind != WeaponKind.IrMissile || Load.Count(Data, m.id) == 0) { uncaged = false; return; }
            seekerLive = true;
            float now = FcWorld.Now;
            if (uncaged)
            {
                FcTarget f = FcContacts.Find(followed);
                if (f != null && Follows(m, s, f, now)) { seeker = followed; return; }
                uncaged = false;
            }
            bool podded = PodSoi() && pod.air && pod.track == PodTrack.POINT;
            float best = Mathf.Cos(Mathf.Max(1f, m.seekerView) * Mathf.Deg2Rad);
            float gimbal = Mathf.Cos(m.seekerGimbal * Mathf.Deg2Rad);
            Vector3 bore = (s.forward - s.up * 0.05f).normalized;
            if (FcHelmet.On && FcHelmet.Look)
            {
                Vector3 head = s.Turned(FcHelmet.LookAhead).normalized;
                if (Vector3.Dot(head, s.forward) > gimbal) bore = head;
            }
            int wanted = podded ? pod.target : radar.bug;
            foreach (var t in FcContacts.Targets)
            {
                if (!t.IsAir()) continue;
                Vector3 way = t.At(now) - s.position;
                float range = way.magnitude;
                Vector3 sight = way / Mathf.Max(0.01f, range);
                float reach = IrReach(m, t, sight);
                if (reach < 0f || range > reach) continue;
                if (t.id == wanted && Vector3.Dot(sight, s.forward) > gimbal) { seeker = t.id; return; }
                float on = Vector3.Dot(sight, bore);
                if (on > best) { best = on; seeker = t.id; }
            }
        }

        /// <summary>The launch zone, from the same motor and drag the missile flies with</summary>
        void Zone(FcState s, float dt)
        {
            FcTrack bug = radar.Bugged();
            WeaponData m = MissileData();
            if (!Missiles() || bug == null || !radar.IsAirMode() || m == null)
            {
                rangeMax = 0f; preActive = -1f; preImpact = -1f;
                return;
            }
            zoneWait -= dt;
            if (zoneWait > 0f) return;
            zoneWait = 0.5f;
            Vector3 at = bug.At(FcWorld.Now);
            Vector3 sight = at - s.position;
            float distance = sight.magnitude;
            sight /= Mathf.Max(0.01f, distance);
            float own = Vector3.Dot(s.velocity, sight);
            float theirs = -Vector3.Dot(bug.velocity, sight);
            float height = (s.position.y + bug.position.y) * 0.5f;
            rangeMax = FcOrdnance.MaxRange(m, s.position.y, own, bug.position.y, theirs);
            rangeEscape = FcOrdnance.MaxRange(m, s.position.y, own, bug.position.y, -bug.velocity.magnitude);
            rangeMin = Mathf.Max(500f, Mathf.Max(0f, own + theirs) * m.armTime * 1.5f);
            preActive = -1f; preImpact = -1f;
            if (m.Kind != WeaponKind.RadarMissile) return;
            FcOrdnance.Predict(m, 0f, Mathf.Max(50f, own) + 15f, distance, theirs, height, out preActive, out preImpact);
            float until = preActive <= 0f ? preImpact : preActive;
            prePole = Apart(s, at, bug.velocity, Mathf.Max(0f, until));
        }

        static float Apart(FcState s, Vector3 at, Vector3 velocity, float after) =>
            Vector3.Distance(at + velocity * after, s.position + s.velocity * after);

        /// <summary>Follows the radar missiles in the air</summary>
        void CountDown(FcState s, float dt)
        {
            flyoutWait -= dt;
            if (flyoutWait > 0f) return;
            flyoutWait = 0.2f;
            float now = FcWorld.Now;
            FcOrdnance.Flying(plane, flying);
            stillFlying.Clear();
            foreach (FcShot shot in flying)
            {
                stillFlying.Add(shot.serial);
                if (!flyoutBySerial.TryGetValue(shot.serial, out FcFlyout f))
                {
                    f = new FcFlyout { serial = shot.serial };
                    flyouts.Add(f);
                    flyoutBySerial[shot.serial] = f;
                }
                f.target = shot.target;
                Vector3 sight = shot.aim - shot.position;
                float range = sight.magnitude;
                sight /= Mathf.Max(0.01f, range);
                FcOrdnance.Predict(shot.weapon, shot.time, shot.velocity.magnitude, range, -Vector3.Dot(shot.aimVelocity, sight),
                    (shot.position.y + shot.aim.y) * 0.5f, out f.toActive, out f.toImpact);
                float until = f.toActive <= 0f ? f.toImpact : f.toActive;
                f.pole = Apart(s, shot.aim, shot.aimVelocity, Mathf.Max(0f, until));
            }
            for (int i = flyouts.Count - 1; i >= 0; i--)
            {
                FcFlyout old = flyouts[i];
                if (stillFlying.Contains(old.serial)) continue;
                if (old.ended == 0f) old.ended = now;
                else if (now - old.ended > 5f) { flyoutBySerial.Remove(old.serial); flyouts.RemoveAt(i); }
            }
        }

        /// <summary>The one whose times are shown: of those flying, the one with longest to go to its next event</summary>
        public FcFlyout MissileOfInterest()
        {
            FcFlyout best = null;
            float longest = -2f;
            foreach (var f in flyouts)
            {
                if (f.ended != 0f) continue;
                float left = f.toActive <= 0f ? f.toImpact : f.toActive;
                if (left > longest) { best = f; longest = left; }
            }
            return best;
        }

        void Bombsight(FcState s)
        {
            impact = false;
            float before = along, previous = toRelease;
            toRelease = -1f;
            inZone = false;
            if (!Bombs() || s.onGround) return;
            WeaponData bomb = Data.Arsenal.Weapon(ground);
            if (bomb == null) return;
            bool falls = FcOrdnance.Impact(bomb, null, s.position, s.velocity, 60f, out Vector3 point, out float time);
            if (delivery == Delivery.CCIP)
            {
                impact = falls; impactPoint = point; impactTime = time;
                return;
            }
            FcTrack bug = radar.Bugged();
            if (bug != null && !radar.IsAirMode()) { target = bug.At(FcWorld.Now); designated = true; }
            if (!designated) return;
            Vector3 way = target - s.position; way.y = 0f;
            Vector3 track = new Vector3(s.velocity.x, 0f, s.velocity.z);
            float speed = track.magnitude;
            if (speed < 20f || !falls) return;
            track /= speed;
            Vector3 aside = new Vector3(track.z, 0f, -track.x);
            steer = Mathf.Atan2(Vector3.Dot(way, aside), Vector3.Dot(way, track)) * Mathf.Rad2Deg;
            Vector3 carry = point - s.position; carry.y = 0f;
            float carried = carry.magnitude, ahead = Vector3.Dot(way, track);
            if (bomb.gps) inZone = Mathf.Abs(steer) < 45f && ahead > carried * 0.4f && ahead < carried * 1.3f;
            along = ahead - carried;
            if (along > 0f) toRelease = along / speed;
            else if (before > 0f && previous >= 0f) toRelease = 0f;
        }

        void Gunsight(FcState s)
        {
            pipper = false;
            funnelCount = 0;
            if (!Gun() || s.onGround) return;
            AmmoData ammo = Data.Arsenal.Ammo(Load.ammo);
            Vector3 muzzle = combat.MuzzlePosition();
            Vector3 velocity = s.velocity + s.forward * ammo.muzzleSpeed;
            if (Master() == MasterMode.AG)
            {
                impact = FcOrdnance.Impact(null, ammo, muzzle, velocity, 5f, out impactPoint, out impactTime);
                return;
            }
            FcTrack bug = radar.Bugged();
            float want = -1f;
            if (bug != null && radar.IsAirMode())
            {
                float range = Vector3.Distance(bug.At(FcWorld.Now), muzzle);
                if (range < GUN_RANGE * 1.5f) want = range;
            }
            Vector3 place = muzzle, flight = velocity;
            float elapsed = 0f, mark = 150f;
            Vector3 curl = s.up * s.pitchRate + s.right * s.yawRate;
            while (elapsed < 2f && mark <= 900f && funnelCount < funnel.Length)
            {
                FcOrdnance.Fall(null, ammo, ref place, ref flight, 0.02f);
                elapsed += 0.02f;
                Vector3 seen = place - s.velocity * elapsed;
                float distance = Vector3.Distance(seen, muzzle);
                if (distance < mark) continue;
                funnel[funnelCount++] = seen - curl * (elapsed * distance);
                mark += 150f;
            }
            if (want < 0f) return;
            place = muzzle; flight = velocity; elapsed = 0f;
            while (elapsed < 3f && Vector3.Distance(place - bug.velocity * elapsed, muzzle) < want)
            {
                FcOrdnance.Fall(null, ammo, ref place, ref flight, 0.02f);
                elapsed += 0.02f;
            }
            pipperPoint = place - bug.velocity * elapsed;
            pipper = true;
        }
    }
}
