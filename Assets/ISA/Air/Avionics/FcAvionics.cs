// Ported from ISA Flight Core (ISA_FC_Avionics.c). GPL-3.0-or-later.
using System.Collections.Generic;
using ISA.Core;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>A manual programme of the countermeasures dispenser</summary>
    public class FcProgram
    {
        public int chaffBurst, chaffSalvos, flareBurst, flareSalvos;
        public float chaffGap = 0.1f, chaffRest = 1f, flareGap = 0.1f, flareRest = 1f;

        public FcProgram(int chaff, int chaffSalvos, int flare, int flareSalvos)
        {
            chaffBurst = chaff; this.chaffSalvos = chaffSalvos; flareBurst = flare; this.flareSalvos = flareSalvos;
        }
    }

    /// <summary>
    /// What the F-16's electrics and avionics make of its switches: power, the HUD panel, cautions, fuel indication,
    /// autopilot, countermeasures and the points of navigation. After the DCS F-16C guide.
    /// 最適化: 警告は HashSet で比較(毎フレームの配列生成なし)、操作のスイッチ表は id → 処理の辞書。
    /// </summary>
    public class FcAvionics
    {
        public const float POUNDS = 2.2046f, FEET = 3.28084f;
        public const int POINTS = 31, FIRST_MARK = 26;
        public const int CMDS_OFF = 0, CMDS_STBY = 1, CMDS_MAN = 2, CMDS_SEMI = 3, CMDS_AUTO = 4, CMDS_BYP = 5;
        const float ECM_WARM = 180f, ALIGN_READY = 90f, ALIGN_FULL = 240f, ALIGN_BEST = 480f, LEVELLED = 10f;

        public readonly FcDed ded;
        // power
        public bool battery = true, main = true, hudPower = true, mfdPower = true, dedPower = true;
        public float dedBright = 1f;
        // the ECM pod
        public int ecm;
        public bool ecmEnable;
        public float ecmWarm;
        bool ecmConsent, autoConsent;
        public int hmcs = 3;
        // head up display
        public int scales = 2, fpm = 2, repeat, reticle, velocity = 2, altitude = 1;
        public float symbology = 1f, bright = 1f;
        public int depression = 60;
        public bool drift;
        public float mostG = 1f;
        public bool radarAlt = true;
        // points of navigation: local, kept through origin shifts
        public readonly Vector3[] points = new Vector3[POINTS];
        public readonly bool[] pointSet = new bool[POINTS];
        public int point = 1, nextMark = FIRST_MARK;
        // data entry numbers
        public int bingoPounds = 1500, caraLow = 300, floor, uhf = 6, vhf = 10, headingBug, course;
        // radio aids and the inertial set
        public int hsi = 1, tacan = 75, ils = 11030;
        public bool tacanY;
        public float align = 480f;
        public int insKnob = 3, insStatus = 10;
        public bool nav = true, attitude = true, insReady, insFull, attOnly;
        public Vector3 insError;
        float driftRate;
        Vector3 driftWay;
        // fuel as the quantity indicator has it [lb]
        public float total, aftLeft, forwardRight, flow;
        float fuelSeen = -1f, flowWait;
        public FcF16Systems f16;
        // cautions
        public readonly List<string> faults = new List<string>();
        public readonly List<string> listed = new List<string>();
        readonly List<string> now = new List<string>();
        public bool master, lampTest, refuelDoor, fireTest, flcsWarn, fuelWarn, fuelLow, hornOff;
        // countermeasures
        public int cmds = CMDS_MAN, program = 1, bingoChaff = 10, bingoFlare = 10;
        public bool parkingBrake, designated;
        public Vector3 designatedPoint;
        public int iff = -1, chaffCount, flareCount;
        public bool dispenseReady, showChaff = true, showFlare = true;
        public readonly FcProgram[] programs =
            { new FcProgram(1, 4, 1, 4), new FcProgram(2, 5, 0, 0), new FcProgram(0, 0, 2, 4), new FcProgram(1, 1, 1, 1) };
        static readonly FcProgram Bypass = new FcProgram(1, 1, 1, 1);
        int chaffLeft, flareLeft, chaffSalvo, flareSalvo;
        FcProgram running;
        float chaffWait, flareWait, dumpWait;
        bool threatened;
        // radar warning receiver
        public bool rwrPriority, rwrTest, rwrUnknown;
        public float rwrTestStart, handoffTill, separateTill;
        public int handoff;
        // autopilot
        public bool pilotEngaged;
        int pitchWas = 1, rollWas = 1;
        float holdAltitude, holdPitch, holdBank;
        // timers
        float lockRelease, bitLeft, bitClock, release, testLeft;
        bool says;
        public float hack;
        public bool hackRunning;

        public FcAvionics(Vector3 home, float bingo)
        {
            ded = new FcDed(this);
            points[1] = home;
            pointSet[1] = true;
            if (bingo > 100f) bingoPounds = Mathf.RoundToInt(bingo / 100f) * 100;
            WorldSpace.OriginShifted += Shift;
        }

        public void Delete() => WorldSpace.OriginShifted -= Shift;

        void Shift(Vector3 d)
        {
            for (int i = 0; i < POINTS; i++) if (pointSet[i]) points[i] += d;
            designatedPoint += d;
        }

        /// <summary>The inertial set: OFF, STOR HDG, NORM, NAV, CAL, INFLT ALIGN, ATT</summary>
        void Align(FcState state, int knob, float dt)
        {
            int was = insKnob;
            insKnob = knob;
            bool still = state.onGround && state.velocity.sqrMagnitude < 0.25f;
            bool aligning = knob == 1 || knob == 2;
            if (knob == 0 || !battery) { align = 0f; attOnly = false; }
            else if (aligning)
            {
                attOnly = false;
                insError = Vector3.zero;
                if (main && still) align = Mathf.Min(ALIGN_BEST, align + dt * (knob == 1 ? ALIGN_BEST / 90f : 1f));
                else if (!still && align < ALIGN_READY) align = 0f;
            }
            else if (knob == 5 && main && !state.onGround) align = Mathf.Min(ALIGN_BEST, align + dt * ALIGN_BEST / 90f);
            if ((was == 1 || was == 2) && (knob == 3 || knob == 4) && align < ALIGN_READY) attOnly = true;
            insStatus = Status(align);
            insReady = aligning && align >= ALIGN_READY;
            insFull = aligning && align >= ALIGN_FULL;
            attitude = knob != 0 && battery && (align >= LEVELLED || knob == 6 || attOnly);
            bool navNow = knob >= 3 && knob <= 5 && align >= ALIGN_READY && !attOnly;
            if (navNow && !nav)
            {
                driftRate = insStatus * 0.041f;
                float a = Random.Range(0f, Mathf.PI * 2f);
                driftWay = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            }
            nav = navNow;
            if (nav) insError += driftWay * (driftRate * dt);
        }

        public static int Status(float held)
        {
            if (held < ALIGN_READY) return Mathf.RoundToInt(99f - 29f * held / ALIGN_READY);
            if (held < ALIGN_FULL) return Mathf.RoundToInt(70f - 40f * (held - ALIGN_READY) / (ALIGN_FULL - ALIGN_READY));
            return Mathf.RoundToInt(30f - 20f * Mathf.Min(1f, (held - ALIGN_FULL) / (ALIGN_BEST - ALIGN_FULL)));
        }

        /// <summary>Where the inertial set thinks a place is</summary>
        public Vector3 Here(Vector3 truly) => truly + insError;
        public FcStation TunedTacan() => hsi < 2 ? null : FcNav.Tacan(tacan, tacanY);
        public bool Landing() => hsi == 0 || hsi == 3;
        public Vector3 Point() => points[point];

        public void StepPoint(int way)
        {
            for (int i = 1; i < POINTS; i++)
            {
                int n = (point + way * i + POINTS * 2) % POINTS;
                if (n > 0 && pointSet[n]) { point = n; return; }
            }
        }

        public void SetPoint(int n, Vector3 at) { points[n] = at; pointSet[n] = true; }

        public void Mark(Vector3 here)
        {
            SetPoint(nextMark, here);
            nextMark++;
            if (nextMark >= POINTS) nextMark = FIRST_MARK;
        }

        static int Read(FcSwitches sw, string id, int otherwise) => sw == null ? otherwise : sw.State(id, otherwise);

        public void Update(AircraftController plane, FcSwitches sw, FcFireControl weapons, float dt)
        {
            FcState state = plane.State;
            FcInputs inputs = plane.Inputs;
            parkingBrake = inputs.parkingBrake;
            designated = weapons != null && weapons.designated;
            if (designated) designatedPoint = weapons.target;
            iff = -1;
            FcTrack held = weapons?.radar?.Bugged();
            if (held != null)
                iff = (held.flags & FcTarget.FRIEND) != 0 ? 1 : (held.flags & FcTarget.HOSTILE) != 0 ? 2 : 0;
            if (f16 == null && sw != null && FcF16Systems.Fits(plane)) f16 = new FcF16Systems();
            if (f16 != null && sw != null) f16.Before(plane, sw, dt);
            int mainSwitch = Read(sw, "MAIN_PWR", 2);
            battery = mainSwitch > 0;
            main = sw == null || mainSwitch == 2 && state.rpm > 0.55f;
            hudPower = main && Read(sw, "MMC", 1) > 0;
            mfdPower = main && Read(sw, "MFD", 1) > 0;
            hmcs = main ? Read(sw, "SYMBOLOGY", 3) : 0;
            Ecm(sw, dt);
            dedPower = main && Read(sw, "UFC", 1) > 0;
            int ins = Read(sw, "INS", 3);
            if (ins >= 4) ins++;
            Align(state, ins, dt);
            scales = Read(sw, "VV_VAH", 2);
            fpm = Read(sw, "ATT_FPM", 2);
            repeat = Read(sw, "DED_DATA", 0);
            reticle = Read(sw, "DEPR_RET", 0);
            velocity = Read(sw, "SPEED", 2);
            altitude = Read(sw, "ALT", 1);
            bright = Read(sw, "BRT", 2) == 0 ? symbology * 0.5f : symbology;
            drift = Read(sw, "DRIFT", 1) == 2;
            mostG = Mathf.Max(mostG, state.load);
            int rf = Read(sw, "RF", 2);
            radarAlt = main && Read(sw, "RDR_ALT", 2) == 2 && rf > 0;
            inputs.cat3 = Read(sw, "STORES_CFG", 1) == 0;
            if (f16 != null && sw != null) f16.After(this, plane, sw);
            Fuel(plane, sw);
            Cautions(plane, sw);
            if (weapons != null) Weapons(sw, weapons, rf);
            Countermeasures(plane, sw, dt);
            if (hackRunning) hack += dt;
            lockRelease = Mathf.Max(0f, lockRelease - dt);
            release = Mathf.Max(0f, release - dt);
            if (sw != null && state.onGround && !inputs.gearDown && lockRelease <= 0f) inputs.gearDown = true;
            if (Read(sw, "MASTER", 1) == 0 && state.engine != EngineState.Off) plane.ToggleEngine();
            if (testLeft > 0f)
            {
                testLeft -= dt;
                if (testLeft <= 0f) { lampTest = false; fireTest = false; }
            }
            if (rwrTest && FcWorld.Now - rwrTestStart >= 14.04f) rwrTest = false;
        }

        /// <summary>Radar power and emission control, the pod's station, master arm</summary>
        void Weapons(FcSwitches sw, FcFireControl weapons, int rf)
        {
            bool off = !main || Read(sw, "FCR", 1) == 0;
            bool near = weapons.radar != null && weapons.radar.mode == RadarMode.ACM20;
            if (rf == 0 && !near) off = true;
            if (rf == 1 && !near && (weapons.radar == null || weapons.radar.bug == 0)) off = true;
            weapons.radarOff = off;
            weapons.inhibit = !main || Read(sw, "ST_STA", 1) == 0 || Read(sw, "MMC", 1) == 0;
            weapons.podPower = main && Read(sw, "R_HDPT", 1) > 0;
            weapons.hts.power = main && Read(sw, "L_HDPT", 1) > 0;
            weapons.backupRelease = release > 0f;
        }

        /// <summary>Where the fuel is. External tanks empty first, then the wings, and last the fuselage</summary>
        void Fuel(AircraftController plane, FcSwitches sw)
        {
            FcState state = plane.State;
            AircraftData data = plane.data;
            Loadout loadout = plane.Combat != null ? plane.Combat.Loadout : null;
            float inner = data.mass.fuelCapacity * POUNDS;
            float all = state.fuel * POUNDS;
            float centreCap = 0f, wingCap = 0f;
            if (loadout != null && data.combat != null && data.combat.Arsenal != null)
                for (int i = 0; i < loadout.stores.Count; i++)
                {
                    StoreData store = data.combat.Arsenal.Store(loadout.stores[i]);
                    if (store == null || store.fuel <= 0f) continue;
                    if (Mathf.Abs(data.combat.stations[i].position.x) < 0.5f) centreCap += store.fuel * POUNDS;
                    else wingCap += store.fuel * POUNDS;
                }
            float outside = Mathf.Clamp(all - inner, 0f, centreCap + wingCap);
            float centre, outer;
            if (Read(sw, "EXT_TRANS", 0) == 0) { outer = Mathf.Min(outside, wingCap); centre = outside - outer; }
            else { centre = Mathf.Min(outside, centreCap); outer = outside - centre; }
            float inside = Mathf.Min(all, inner);
            float wings = Mathf.Clamp(inside - inner * 0.84f, 0f, inner * 0.16f);
            float body = inside - wings;
            float forward = body * 0.535f, aft = body - forward;
            total = all;
            int selector = Read(sw, "FUEL_SEL", 1);
            switch (selector)
            {
                case 0: total = 6000f; aftLeft = 2000f; forwardRight = 2000f; break;
                case 2: aftLeft = Mathf.Min(aft, 480f); forwardRight = Mathf.Min(forward, 480f); break;
                case 3: aftLeft = forwardRight = wings * 0.5f; break;
                case 4: aftLeft = forwardRight = outer * 0.5f; break;
                case 5: aftLeft = 0f; forwardRight = centre; break;
                default: aftLeft = aft; forwardRight = forward; break;
            }
            flowWait += Time.deltaTime;
            if (flowWait >= 1f || fuelSeen < 0f)
            {
                if (fuelSeen >= 0f) flow = Mathf.Max(0f, (fuelSeen - state.fuel) / flowWait * 3600f * POUNDS);
                fuelSeen = state.fuel;
                flowWait = 0f;
            }
            bool low = all < bingoPounds || body < bingoPounds && selector == 1;
            if (low && !fuelLow && !state.onGround && main) fuelWarn = true;
            fuelLow = low;
            if (!low) fuelWarn = false;
        }

        void Cautions(AircraftController plane, FcSwitches sw)
        {
            FcState state = plane.State;
            now.Clear();
            bool runningEngine = state.engine == EngineState.Running;
            float knots = state.velocity.magnitude * 1.94384f;
            flcsWarn = sw != null && Read(sw, "LE_FLAPS", 0) == 1;
            if (flcsWarn) now.Add("FLCS|FAULT");
            if (runningEngine && Read(sw, "MAIN_PWR", 2) < 2) now.Add("ELEC SYS");
            if (state.hook > 0.01f || sw != null && Read(sw, "HOOK", 0) == 1) now.Add("HOOK");
            if (sw != null && Read(sw, "PARKING", 2) == 0 && knots > 5f && state.onGround) now.Add("ANTI|SKID");
            if (sw != null && NeedsCategory3(plane) != (Read(sw, "STORES_CFG", 1) == 0)) now.Add("STORES|CONFIG");
            bool test = sw != null && Read(sw, "FUEL_SEL", 1) == 0;
            float fuel = state.fuel * POUNDS;
            if (test || fuel * 0.535f < 400f) now.Add("FWD|FUEL LOW");
            if (test || fuel * 0.465f < 250f) now.Add("AFT|FUEL LOW");
            if (fireTest) now.Add("OVERHEAT");
            if (f16 != null && sw != null) f16.Cautions(plane, sw, now);
            foreach (string fault in now)
            {
                if (faults.Contains(fault)) continue;
                master = true;
                if (!listed.Contains(fault)) listed.Add(fault);
            }
            for (int i = listed.Count - 1; i >= 0; i--) if (!now.Contains(listed[i])) listed.RemoveAt(i);
            faults.Clear();
            faults.AddRange(now);
            if (!battery) master = false;
        }

        /// <summary>Air to ground weapons or three tanks want the stores configuration switch at CAT III</summary>
        static bool NeedsCategory3(AircraftController plane)
        {
            Loadout loadout = plane.Combat != null ? plane.Combat.Loadout : null;
            CombatData combat = plane.data.combat;
            if (loadout == null || combat == null || combat.Arsenal == null) return false;
            int tanks = 0;
            for (int i = 0; i < loadout.stores.Count; i++)
            {
                StoreData store = combat.Arsenal.Store(loadout.stores[i]);
                if (store == null) continue;
                if (store.fuel > 0f) tanks++;
                WeaponData weapon = combat.Arsenal.Weapon(loadout.WeaponOn(combat, i));
                if (weapon != null && !weapon.IsAirToAir()) return true;
            }
            return tanks >= 3;
        }

        /// <summary>A switch or key just worked. way +1 or -1 for what the wheel turned, 0 for a press</summary>
        public void Worked(AircraftController plane, FcSwitches sw, string id, int state, int way)
        {
            switch (id)
            {
                case "CAUTION": case "FLCS_RESET": master = false; return;
                case "F_ACK":
                    if (listed.Count == 0) listed.AddRange(faults); else listed.Clear();
                    return;
                case "DRIFT": if (state == 0) { fuelWarn = false; mostG = 1f; } return;
                case "MAL_IND": lampTest = state == 1; testLeft = 3f; return;
                case "FIRE": fireTest = state == 1; testLeft = 3f; return;
                case "HORN": hornOff = true; return;
                case "DN_LOCK": lockRelease = 10f; return;
                case "ALT_REL": release = 0.4f; return;
                case "BIT":
                    if (state == 1 && plane.State.onGround && plane.State.velocity.magnitude < 14f) { bitLeft = 45f; bitClock = 0f; }
                    return;
                case "EHSI_MODE": hsi = (hsi + 1) % 4; return;
                case "EHSI_HDG": headingBug = (headingBug + way * 5 + 360) % 360; return;
                case "EHSI_CRS": course = (course + way * 5 + 360) % 360; return;
                case "WHEEL_SYM": symbology = Mathf.Clamp01(symbology + way * 0.1f); return;
                case "WHEEL_RET": depression = Mathf.Clamp(depression + way * 5, 0, 260); return;
                case "RWR_PRI": rwrPriority = !rwrPriority; return;
                case "RWR_MODE":
                    if (FcWorld.Now >= handoffTill) handoff = 0; else handoff++;
                    handoffTill = FcWorld.Now + 8f;
                    return;
                case "RWR_LAUNCH": FcThreats.LaunchSeen = true; return;
                case "RWR_UNK": rwrUnknown = !rwrUnknown; return;
                case "RWR_T": separateTill = FcWorld.Now + 5f; return;
                case "RWR_TEST": rwrTest = true; rwrTestStart = FcWorld.Now; return;
            }
            if (!dedPower) return;
            if (id.StartsWith("ICP_")) ded.Key(id.Substring(4), plane.State);
            else if (id.StartsWith("DCS_")) ded.Dobber(id.Substring(4));
        }

        /// <summary>Spring loaded switches go back; the flight control test moves the surfaces</summary>
        public void Springs(FcSwitches sw, FcState state, FcInputs inputs, float dt)
        {
            if (sw == null) return;
            if (sw.State("DRIFT", 1) == 0) sw.Follow("DRIFT", 1);
            if (!lampTest) sw.Follow("MAL_IND", 0);
            if (!fireTest) sw.Follow("FIRE", 0);
            sw.Follow("FLCS_RESET", 0);
            if (sw.State("JETT", 0) == 1 && dumpWait < -0.5f) sw.Follow("JETT", 0);
            if (bitLeft > 0f)
            {
                bitLeft -= dt;
                bitClock += dt;
                if (!state.onGround || state.velocity.magnitude > 14f || sw.State("BIT", 0) == 0) bitLeft = 0f;
                else
                {
                    inputs.pitch = Mathf.Sin(bitClock * 2.1f);
                    inputs.roll = Mathf.Sin(bitClock * 3.3f);
                    inputs.yaw = Mathf.Sin(bitClock * 1.4f);
                }
            }
            if (bitLeft <= 0f) sw.Follow("BIT", 0);
        }

        /// <summary>Manual trim of the left console, on top of the stick</summary>
        public void Trim(FcSwitches sw, FcInputs inputs)
        {
            if (sw == null) return;
            inputs.roll = Mathf.Clamp(inputs.roll + (sw.State("ROLL", 5) - 5) * 0.02f, -1f, 1f);
            inputs.pitch = Mathf.Clamp(inputs.pitch + (sw.State("PITCH", 5) - 5) * 0.02f, -1f, 1f);
            inputs.yaw = Mathf.Clamp(inputs.yaw + (sw.State("YAW", 5) - 5) * 0.03f, -1f, 1f);
        }

        /// <summary>PITCH: altitude or attitude hold; ROLL: heading bug, attitude or steerpoint</summary>
        public void Autopilot(FcSwitches sw, FcState state, FcInputs inputs, AircraftData data)
        {
            pilotEngaged = false;
            if (sw == null || !data.control.flyByWire) return;
            int pitchMode = sw.State("PITCH_AP", 1), rollMode = sw.State("ROLL_AP", 1);
            if (pitchMode == 1) { pitchWas = 1; return; }
            refuelDoor = sw.State("AIR_REFUEL", 0) == 1;
            float bank = Mathf.Atan2(-state.right.y, state.up.y) * Mathf.Rad2Deg;
            float theta = Mathf.Asin(Mathf.Clamp(state.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            bool lets = !main || state.onGround || state.alpha * Mathf.Rad2Deg > 15f || Mathf.Abs(bank) > 60f
                || inputs.gearDown || sw.State("AP_DISC", 0) == 1 || refuelDoor
                || sw.State("OVRD", 0) == 1 || sw.State("ALT_FLAPS", 0) == 1 && state.indicated < 205f
                || state.indicated < 60f;
            if (lets) { sw.Follow("PITCH_AP", 1); pitchWas = 1; return; }
            bool hand = Mathf.Abs(inputs.pitch) > 0.1f || Mathf.Abs(inputs.roll) > 0.1f;
            if (hand || pitchWas != pitchMode || rollWas != rollMode)
            {
                holdAltitude = state.position.y;
                holdPitch = theta;
                holdBank = Mathf.Clamp(bank, -30f, 30f);
                pitchWas = pitchMode;
                rollWas = rollMode;
            }
            if (hand) return;
            pilotEngaged = true;
            float speed = Mathf.Max(state.velocity.magnitude, 60f);
            float gamma = Mathf.Asin(Mathf.Clamp(state.velocity.y / speed, -1f, 1f)) * Mathf.Rad2Deg;
            float turn;
            if (pitchMode == 2)
            {
                float sink = Mathf.Clamp((holdAltitude - state.position.y) * 0.15f, -25f, 25f);
                turn = (Mathf.Asin(Mathf.Clamp(sink / speed, -0.5f, 0.5f)) * Mathf.Rad2Deg - gamma) * 0.9f;
            }
            else turn = (holdPitch - theta) * 0.9f;
            float level = state.up.y;
            float load = 1f / Mathf.Max(0.5f, Mathf.Cos(bank * Mathf.Deg2Rad)) + speed * turn * Mathf.Deg2Rad / FcMath.GRAVITY;
            load = Mathf.Clamp(load, -1f, 3f);
            ControlData control = data.control;
            inputs.pitch = load >= level
                ? Mathf.Clamp01((load - level) / Mathf.Max(0.5f, control.maxG - level))
                : -Mathf.Clamp01((level - load) / Mathf.Max(0.5f, level - control.minG));
            float aim = holdBank;
            if (rollMode != 1)
            {
                float heading = FcMath.Heading(state.forward);
                float wanted = headingBug;
                Vector3 way = Point() - state.position;
                way.y = 0f;
                if (rollMode == 0 && way.sqrMagnitude > 100f && nav) wanted = FcMath.Heading(way);
                aim = Mathf.Clamp(Mathf.DeltaAngle(heading, wanted) * 1.5f, -30f, 30f);
            }
            float rate = Mathf.Clamp((aim - bank) * 1.2f, -20f, 20f);
            inputs.roll = Mathf.Clamp(rate / Mathf.Max(1f, control.maxRollRate), -1f, 1f);
        }

        void Ecm(FcSwitches sw, float dt)
        {
            ecmWarm = main ? ecmWarm + dt : 0f;
            if (!main || Read(sw, "RF", 2) != 2) ecmConsent = false;
            ecmEnable = ecmConsent && ecmWarm >= ECM_WARM;
            int xmit = Read(sw, "XMIT", 1) + 1;
            ecm = ecmEnable && (xmit == 3 || threatened) ? xmit : 0;
        }

        /// <summary>CMS aft: consent for the jammer, and for the CMDS to dispense in SEMI and AUTO</summary>
        public void CmsAft(FcSwitches sw)
        {
            if (!battery) return;
            if (main && Read(sw, "RF", 2) == 2) ecmConsent = true;
            if (cmds == CMDS_AUTO) autoConsent = true;
            if (cmds == CMDS_SEMI && dispenseReady) { Run(programs[0]); dispenseReady = false; }
        }

        public void CmsRight() { ecmConsent = false; autoConsent = false; }

        /// <summary>CMS forward: the manual programme, one pair in bypass</summary>
        public void Dispense(FcSwitches sw)
        {
            if (!battery || cmds == CMDS_OFF || cmds == CMDS_STBY) return;
            Run(cmds == CMDS_BYP ? Bypass : programs[Mathf.Clamp(program - 1, 0, 3)]);
        }

        void Run(FcProgram p)
        {
            if (running != null) return;
            running = p;
            chaffSalvo = p.chaffSalvos; flareSalvo = p.flareSalvos;
            chaffLeft = p.chaffBurst; flareLeft = p.flareBurst;
            chaffWait = flareWait = 0f;
        }

        public bool TakeCounterCall()
        {
            bool due = says;
            says = false;
            return due;
        }

        void Countermeasures(AircraftController plane, FcSwitches sw, float dt)
        {
            cmds = Read(sw, "MODE", CMDS_MAN);
            program = Read(sw, "PRGM", 1);
            showChaff = Read(sw, "CH", 1) > 0;
            showFlare = Read(sw, "FL", 1) > 0;
            FcCombat combat = plane.Combat;
            Loadout loadout = combat != null ? combat.Loadout : null;
            if (loadout == null) return;
            chaffCount = loadout.chaff;
            flareCount = loadout.flares;
            dumpWait -= dt;
            if (Read(sw, "JETT", 0) == 1 && loadout.flares + loadout.chaff > 0)
            {
                if (dumpWait <= 0f) { dumpWait = 0.1f; combat.RequestDecoys(true, true); }
                return;
            }
            bool threat = false;
            if (main && Read(sw, "RWR", 1) > 0)
                foreach (FcThreat t in FcThreats.Threats) if (t.level != FcThreat.SEARCH) { threat = true; break; }
            bool chaffLow = loadout.chaff <= bingoChaff;
            if (threat && !threatened && (cmds == CMDS_SEMI || cmds == CMDS_AUTO)) says = true;
            threatened = threat;
            dispenseReady = threat && cmds == CMDS_SEMI && !chaffLow;
            if (cmds != CMDS_AUTO) autoConsent = false;
            if (threat && cmds == CMDS_AUTO && autoConsent && !chaffLow) Run(programs[0]);
            if (running == null) return;
            bool flare = false, chaff = false;
            chaffWait -= dt;
            flareWait -= dt;
            if (showChaff && chaffSalvo > 0 && running.chaffBurst > 0 && chaffWait <= 0f)
            {
                chaff = true;
                chaffLeft--;
                chaffWait = running.chaffGap;
                if (chaffLeft <= 0) { chaffSalvo--; chaffLeft = running.chaffBurst; chaffWait = running.chaffRest; }
            }
            if (showFlare && flareSalvo > 0 && running.flareBurst > 0 && flareWait <= 0f)
            {
                flare = true;
                flareLeft--;
                flareWait = running.flareGap;
                if (flareLeft <= 0) { flareSalvo--; flareLeft = running.flareBurst; flareWait = running.flareRest; }
            }
            if (flare || chaff) combat.RequestDecoys(flare, chaff);
            bool chaffDone = !showChaff || chaffSalvo <= 0 || running.chaffBurst <= 0 || loadout.chaff <= 0;
            bool flareDone = !showFlare || flareSalvo <= 0 || running.flareBurst <= 0 || loadout.flares <= 0;
            if (chaffDone && flareDone) running = null;
        }
    }
}
