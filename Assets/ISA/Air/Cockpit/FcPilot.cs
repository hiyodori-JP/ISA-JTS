// Ported from ISA Flight Core (ISA_FC_PilotController.c). GPL-3.0-or-later.
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using C = ISA.Air.FcControls;

namespace ISA.Air
{
    /// <summary>
    /// 自分が操縦する機体の入力・操縦席・画面表示。AircraftController と同じ GameObject に付き、
    /// playerInput かつ simulate のときだけ働く。
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class FcPilot : MonoBehaviour
    {
        const float NEAR = 1.2f, CUTOFF_PRESS = -0.5f;

        AircraftController plane;
        FcAircraftView view;
        FcAvionics avionics;
        FcCockpit cockpit;
        FcMfd mfd;
        FcHud hud;
        FcSwitches switches;
        FcWarnings warnings;
        FcFireControl weapons;
        Camera cam;
        bool active, padMod;
        /// <summary>画面に重ねる MFD・RWR: 0 自動(操縦席では隠す。計器盤の画面で見える)、1 いつも、2 出さない。Insert で切り替え</summary>
        int panelMode;
        bool Panels => panelMode == 1 || panelMode == 0 && !Seated;
        float leverWas = -1f;
        bool leverHeld;
        float pitchKey, rollKey, yawKey, radarTell, upFrom = -1f, downFrom = -1f, wheelAt, jettisonAt = -1f, heldSince;
        string held = "";
        bool heldDone, trigger, decoyDown, targetStep, cmsAft, cmsRight;
        int hover = -1;

        /// <summary>The mouse moves the radar cursor, not the head</summary>
        public static bool Slewing { get; private set; }
        /// <summary>The pointer is on a switch: the wheel and the button are its</summary>
        public static bool Hovering { get; private set; }
        public bool Seated { get; private set; }
        public float Shake => warnings != null ? warnings.shake : 0f;
        public void Shaken(float left) { if (warnings != null) warnings.shake = left; }
        public FcFireControl Weapons => weapons;
        public FcAvionics Avionics => avionics;
        public FcCockpit Cockpit => cockpit;
        public bool RearmOpen { get; set; }

        public void Init(AircraftController owner) => plane = owner;

        /// <summary>エディタの撮影やテストからも呼べる</summary>
        public void Activate()
        {
            if (active) return;
            active = true;
            AircraftData data = plane.data;
            view = GetComponent<FcAircraftView>();
            Vector3 home = transform.position;
            avionics = new FcAvionics(home, data.fx.bingoFuel * FcAvionics.POUNDS);
            mfd = new FcMfd(home, data.combat);
            mfd.SetAvionics(avionics);
            if (data.cockpit != null)
            {
                cockpit = new FcCockpit(transform, data.cockpit, home, data.combat);
                if (!cockpit.IsValid) { cockpit.Delete(); cockpit = null; }
                else { cockpit.SetAvionics(avionics); mfd.pages = cockpit.mfd.pages; }
            }
            if (data.combat != null && plane.Combat != null && plane.Combat.Loadout != null) weapons = new FcFireControl(plane.Combat);
            if (data.hud != null && data.hud.show) hud = new FcHud(data.hud, data.combat);
            if (data.cockpit != null && data.cockpit.switches != null && data.cockpit.switches.Count > 0)
            {
                switches = new FcSwitches(plane, data.cockpit);
                if (plane.State.engine == EngineState.Running) PowerUp();
                if (weapons != null)
                {
                    weapons.arm = switches.State("MASTER_ARM", 1) == 2;
                    weapons.simulate = switches.State("MASTER_ARM", 1) == 0;
                    weapons.laserArm = switches.State("LASER", 0) == 1;
                }
            }
            warnings = new FcWarnings(plane);
        }

        static readonly (string id, int state)[] Running =
        {
            ("MAIN_PWR", 2), ("MMC", 1), ("MFD", 1), ("UFC", 1), ("FCR", 1), ("RDR_ALT", 2), ("INS", 3), ("SOURCE", 1), ("XMIT", 1),
            ("SYMBOLOGY", 3), ("RWR", 1), ("CH", 1), ("FL", 1), ("L_HDPT", 1), ("R_HDPT", 1), ("ST_STA", 1),
            ("MASTER3", 4), ("ANTI_COLL", 1), ("FORM", 1),
        };

        /// <summary>エンジンが回っている状態で始めるときは、電源類を入れた状態にする(止まっていれば原作どおり冷えたまま)</summary>
        void PowerUp()
        {
            foreach (var (id, state) in Running) switches.Follow(id, state);
        }

        void Deactivate()
        {
            if (!active) return;
            active = false;
            view?.Lamps?.Cockpit(0, 0, 0);
            if (view != null) view.seated = view.aboard = false;
            warnings?.Delete();
            switches?.Delete();
            cockpit?.Delete();
            mfd?.Delete();
            avionics?.Delete();
            warnings = null; switches = null; cockpit = null; mfd = null; hud = null; weapons = null;
            Slewing = Hovering = false;
            held = "";
            FcCockpitCursor.Shut();
        }

        void OnDestroy() => Deactivate();

        // ------------------------------------------------------------------ input helpers

        static bool On(Key k) { var kb = Keyboard.current; return kb != null && kb[k].isPressed; }
        static bool Down(Key k) { var kb = Keyboard.current; return kb != null && kb[k].wasPressedThisFrame; }
        static float Axis(Key plus, Key minus) => (On(plus) ? 1f : 0f) - (On(minus) ? 1f : 0f);
        static bool PadOn(System.Func<Gamepad, ButtonControl> b) => Gamepad.current != null && b(Gamepad.current).isPressed;
        static bool PadPressed(System.Func<Gamepad, ButtonControl> b) => Gamepad.current != null && b(Gamepad.current).wasPressedThisFrame;

        void Update()
        {
            if (plane == null) return;
            if (!plane.playerInput || !plane.simulate) { Deactivate(); return; }
            Activate();
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            FcState state = plane.State;
            FcInputs inputs = plane.Inputs;
            Helmet(dt);
            avionics.Update(plane, switches, weapons, dt);
            FcHud.Helmet = panelMode != 2 && avionics.hmcs > 0;
            FcHud.HelmetBright = avionics.hmcs / 3f;
            Lighting();
            if (RearmOpen)
            {
                pitchKey = rollKey = yawKey = 0f;
                inputs.pitch = inputs.roll = inputs.yaw = 0f;
                avionics.Autopilot(switches, state, inputs, plane.data);
                weapons?.Update(dt, false, false);
                return;
            }
            if (state.crashed)
            {
                // 撃墜・墜落: 操縦は効かない
                pitchKey = rollKey = yawKey = 0f;
                inputs.pitch = inputs.roll = inputs.yaw = inputs.throttle = 0f;
                weapons?.Update(dt, false, false);
                return;
            }
            ControlData control = plane.data.control;
            pitchKey = Stick(pitchKey, C.Axis("pitch_up", "pitch_down"), control, dt);
            rollKey = Stick(rollKey, C.Axis("roll_right", "roll_left"), control, dt);
            var pad = Gamepad.current;
            Vector2 stick = pad != null ? pad.leftStick.ReadValue() : Vector2.zero;
            float shoulders = pad != null ? pad.rightShoulder.ReadValue() - pad.leftShoulder.ReadValue() : 0f;
            yawKey = Stick(yawKey, Mathf.Clamp(C.Axis("yaw_right", "yaw_left") + shoulders, -1f, 1f), control, dt);
            float hp = C.Live("axis_pitch") ? Curve(C.Value("axis_pitch"), control) : 0f;
            float hr = C.Live("axis_roll") ? Curve(C.Value("axis_roll"), control) : 0f;
            float hy = C.Live("axis_yaw") ? C.Value("axis_yaw") : 0f;
            inputs.pitch = Mathf.Clamp(pitchKey - Curve(stick.y, control) + hp, -1f, 1f);
            inputs.roll = Mathf.Clamp(rollKey + Curve(stick.x, control) + hr, -1f, 1f);
            inputs.yaw = Mathf.Clamp(yawKey + hy, -1f, 1f);
            avionics.Springs(switches, state, inputs, dt);
            avionics.Autopilot(switches, state, inputs, plane.data);
            if (!avionics.pilotEngaged) avionics.Trim(switches, inputs);
            Throttle(inputs, control, dt);
            avionics.f16?.AfterInputs(plane);
            float pedals = Mathf.Max(C.Live("axis_brake_left") ? (C.Value("axis_brake_left") + 1f) * 0.5f : 0f,
                                     C.Live("axis_brake_right") ? (C.Value("axis_brake_right") + 1f) * 0.5f : 0f);
            inputs.brake = Mathf.Max(C.On("brake") ? 1f : 0f, pedals);
            Keys(inputs);
            Point();
            Clicks();
            bool padRight = PadButtons(inputs);
            if (weapons != null) Armament(dt, padRight);
        }

        void Armament(float dt, bool padRight)
        {
            var mouse = Mouse.current;
            float across = C.Axis("slew_right", "slew_left");
            float away = C.Axis("slew_up", "slew_down");
            float knob = C.Axis("antenna_up", "antenna_down");
            var pad = Gamepad.current;
            if (padMod && pad != null)
            {
                across = pad.dpad.x.ReadValue();
                away = pad.dpad.y.ReadValue();
                knob = pad.rightShoulder.ReadValue() - pad.leftShoulder.ReadValue();
            }
            Slewing = held == "THR_CURSOR";
            if (Slewing && mouse != null)
            {
                Vector2 d = mouse.delta.ReadValue();
                across = Mathf.Clamp(d.x / 8f, -1f, 1f);
                away = Mathf.Clamp(d.y / 8f, -1f, 1f);
            }
            weapons.Slew(across, away, dt);
            weapons.Knob(knob, dt);
            bool step = C.On("tms_right") || held == "STK_TMS_RT" || padRight;
            if (step && !targetStep) weapons.StepTarget();
            targetStep = step;
            weapons.TargetSwitch(step, dt);
            bool clicked = C.On("fire");
            bool fire = clicked || PadOn(g => g.rightStickButton);
            // スイッチを押したクリックは引き金にしない
            if (!trigger && clicked && (hover >= 0 || FcCockpitCursor.Out)) fire = false;
            trigger = fire;
            weapons.Update(dt, fire, C.On("release") || PadOn(g => g.buttonEast) && !padMod || held == "STK_WPN");
            bool decoys = C.On("decoys");
            if (decoys && !decoyDown) avionics.Dispense(switches);
            decoyDown = decoys;
            bool aft = C.On("cms_aft");
            if (aft && !cmsAft) avionics.CmsAft(switches);
            cmsAft = aft;
            bool right = C.On("cms_right");
            if (right && !cmsRight) avionics.CmsRight();
            cmsRight = right;
        }

        void Keys(FcInputs inputs)
        {
            FcState state = plane.State;
            if (C.Down("engine")
                && !(state.detent && state.engine == EngineState.Running)
                && !(switches != null && state.engine == EngineState.Off && switches.State("MAIN_PWR", 1) == 0))
                plane.ToggleEngine();
            if (C.Down("gear")) inputs.gearDown = !inputs.gearDown;
            if (C.Down("flaps")) inputs.flaps = (inputs.flaps + 1) % 3;
            if (C.Down("airbrake"))
            {
                if (plane.occupant != null && FcBoarding.CanLeave(plane)) { FcBoarding.Leave(plane); return; }
                inputs.airbrake = !inputs.airbrake;
            }
            if (C.Down("canopy")) inputs.canopy = !inputs.canopy;
            if (C.Down("parking")) inputs.parkingBrake = !inputs.parkingBrake;
            if (C.Down("panels"))
            {
                var kb = Keyboard.current;
                if (kb.shiftKey.isPressed) FcMfd.NextOpacity();   // Shift+Insert: 重ね表示の濃さ
                else panelMode = (panelMode + 1) % 3;
            }
            if (C.Down("rearm")) plane.RequestRearmMenu();
            if (C.Down("cursor")
                && (FcCockpitCursor.Out || switches != null && Seated)) FcCockpitCursor.Toggle();
            if (weapons == null) return;
            if (C.Down("aa")) weapons.PressAA();
            if (C.Down("ag")) weapons.PressAG();
            if (C.Down("dgft")) weapons.PressOverride(MasterMode.DGFT);
            if (C.Down("msl")) weapons.PressOverride(MasterMode.MSL);
            if (C.Down("master_arm")) weapons.ToggleArm();
            if (C.Down("step_weapon")) weapons.StepWeapon();
            if (C.Down("submode")) weapons.CycleSubMode();
            if (C.Down("tms_up")) weapons.Designate();
            if (C.Down("tms_down")) weapons.Reject();
            if (C.Down("sensor")) weapons.CycleSensorOrRadar();
            if (C.Down("narrow")) weapons.NarrowOrWiden();
            if (C.Down("bars")) weapons.BarsOrSpotTracker();
            if (C.Down("laser")) weapons.ToggleLaser();
            if (C.Down("dms")) weapons.CycleSoi();
            if (C.Down("snowplow")) weapons.ToggleSnowplow();
            if (C.Down("pod_standby")) weapons.TogglePodStandby();
        }

        bool PadButtons(FcInputs inputs)
        {
            var pad = Gamepad.current;
            padMod = pad != null && pad.buttonNorth.isPressed;
            if (pad == null) return false;
            if (inputs.throttle <= 0f && pad.leftTrigger.isPressed) inputs.brake = 1f;
            bool up = PadPressed(g => g.dpad.up), down = PadPressed(g => g.dpad.down);
            bool left = PadPressed(g => g.dpad.left), right = PadPressed(g => g.dpad.right);
            bool stick = PadPressed(g => g.leftStickButton);
            if (padMod)
            {
                inputs.yaw = 0f;
                yawKey = 0f;
                if (PadPressed(g => g.buttonSouth)) avionics.Dispense(switches);
                if (PadPressed(g => g.buttonEast)) weapons?.StepWeapon();
                if (stick) plane.RequestRearmMenu();
                return false;
            }
            if (stick) inputs.airbrake = !inputs.airbrake;
            bool turns = switches != null && hover >= 0 && switches.Turns(hover);
            if (turns)
            {
                if (left) Press(-1);
                if (right) Press(1);
            }
            if (weapons == null) return false;
            if (up) weapons.Designate();
            if (down) weapons.Reject();
            if (left && !turns) weapons.CycleSoi();
            return !turns && pad.dpad.right.isPressed;
        }

        void Helmet(float dt)
        {
            bool receiver = weapons != null && avionics.main && (switches == null || switches.State("RWR", 1) > 0);
            FcThreats.On = receiver;
            warnings.Update(weapons, avionics, receiver, Seated, dt);
            radarTell -= dt;
            if (weapons == null || radarTell > 0f) return;
            radarTell = 0.5f;
            FcState state = plane.State;
            bool on = !weapons.radarOff && state.engine == EngineState.Running && !state.onGround;
            int locked = on && weapons.radar.IsAirMode() && weapons.radar.mode != RadarMode.TWS ? weapons.radar.bug : 0;
            plane.Combat.RequestRadar(on, locked, avionics.ecm);
        }

        void Lighting()
        {
            if (switches == null) return;
            int lights = 0;
            if (avionics.main)
            {
                int master = switches.State("MASTER3", 4);
                bool all = master == 1 || master == 4;
                if (all) lights |= FcAircraftLights.NAV;
                if (switches.State("FLASH", 0) == 1) lights |= FcAircraftLights.FLASH;
                if ((all || master == 2) && switches.State("ANTI_COLL", 1) > 0) lights |= FcAircraftLights.BEACON;
                if ((all || master == 3) && switches.State("FORM", 1) > 0) lights |= FcAircraftLights.FORMATION;
                int land = switches.State("LIGHTS", 1);
                if (land == 2) lights |= FcAircraftLights.LANDING;
                else if (land == 0) lights |= FcAircraftLights.TAXI;
            }
            plane.Inputs.lights = lights;
            float power = avionics.battery ? 1f : 0f;
            avionics.dedBright = switches.State("DED", 3) / 3f;
            view?.Lamps?.Cockpit(power * switches.State("CONSOLES", 0) / 3f, power * switches.State("INST_PNL", 0) / 3f,
                power * switches.State("FLOOD", 0) / 3f);
        }

        // ------------------------------------------------------------------ stick and throttle

        static float Stick(float now, float key, ControlData control, float dt)
        {
            float rate = Mathf.Abs(key) < 0.1f || key * now < 0f ? control.stickReturnRate : control.stickRate;
            return FcMath.Approach(now, Mathf.Clamp(key, -1f, 1f), rate * dt);
        }

        static float Curve(float value, ControlData control)
        {
            float size = Mathf.Clamp01(Mathf.Abs(value));
            return size < 0.08f ? 0f : Mathf.Sign(value) * Mathf.Pow(size, Mathf.Max(0.1f, control.stickExpo));
        }

        void Throttle(FcInputs inputs, ControlData control, float dt)
        {
            FcState flight = plane.State;
            bool stop = flight.detent;
            bool cutoff = stop && !flight.throttleIdle && flight.engine != EngineState.Running;
            var pad = Gamepad.current;
            float up = Mathf.Max(C.On("throttle_up") ? 1f : 0f, pad != null ? pad.rightTrigger.ReadValue() : 0f);
            float down = Mathf.Max(C.On("throttle_down") ? 1f : 0f, pad != null ? pad.leftTrigger.ReadValue() : 0f);
            if (up <= 0.5f) upFrom = -1f;
            else if (upFrom == -1f) upFrom = inputs.throttle;
            if (down <= 0.5f) downFrom = -1f;
            else if (downFrom == -1f) downFrom = inputs.throttle;
            float was = inputs.throttle;
            float next = Mathf.Clamp01(was + (up - down) * control.throttleRate * dt);
            float detent = plane.data.engine.afterburnerDetent;
            // the lever stops at the afterburner detent until the key is pressed again
            if (was <= detent + 0.0001f && next > detent && upFrom < detent - 0.0001f) next = detent;
            if (was >= detent - 0.0001f && next < detent && downFrom > detent + 0.0001f) next = detent;
            if (upFrom == CUTOFF_PRESS) next = 0f;
            // HOTAS のスロットル: 動かしている間はレバーの位置そのまま(キーで動かしたら、レバーを動かすまでキーが勝つ)
            if (C.Live("axis_throttle"))
            {
                float lever = Mathf.Clamp01((C.Value("axis_throttle") + 1f) * 0.5f);
                if (Mathf.Abs(lever - leverWas) > 0.01f || up <= 0.5f && down <= 0.5f && leverHeld) { next = lever; leverHeld = true; }
                if (up > 0.5f || down > 0.5f) leverHeld = false;
                leverWas = lever;
            }
            inputs.throttle = next;
            if (!stop) return;
            if (C.Down("idle_stop"))
            {
                if (cutoff) { inputs.throttle = 0f; Worked("THR_IDLE", 1, 1); }
                else if (was <= 0.0001f) Worked("THR_IDLE", 0, -1);
            }
            if (!flight.throttleIdle && flight.engine != EngineState.Running) inputs.throttle = 0f;
            switches?.Follow("THR_IDLE", flight.throttleIdle || flight.engine == EngineState.Running ? 1 : 0);
        }

        // ------------------------------------------------------------------ switches

        void Point()
        {
            hover = -1;
            Hovering = false;
            cam = Camera.main;
            if (cam == null || switches == null) return;
            FollowKeys();
            Vector2 at = Pointer(FcCockpitCursor.Out);
            if (Seated) hover = switches.Pick(cam, at.x, at.y);
            else FcCockpitCursor.Shut();
            Hovering = hover >= 0;
        }

        static Vector2 Pointer(bool cursor)
        {
            if (!cursor || Mouse.current == null) return new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            Vector2 p = Mouse.current.position.ReadValue();
            return new Vector2(p.x, Screen.height - p.y);
        }

        void FollowKeys()
        {
            FcInputs inputs = plane.Inputs;
            switches.Follow("GEAR", inputs.gearDown ? 1 : 0);
            switches.Follow("HOOK", inputs.hook ? 1 : 0);
            if (inputs.parkingBrake) switches.Follow("PARKING", 2);
            else if (switches.State("PARKING", 1) == 2) switches.Follow("PARKING", 1);
            switches.Follow("ALT_FLAPS", inputs.flaps > 0 ? 1 : 0);
            if (plane.State.engine != EngineState.Starting) switches.Follow("JFS", 1);
            if (weapons == null) return;
            switches.Follow("LASER", weapons.laserArm ? 1 : 0);
            switches.Follow("MASTER_ARM", weapons.arm ? 2 : weapons.simulate ? 0 : 1);
        }

        void Clicks()
        {
            var mouse = Mouse.current;
            if (switches == null || mouse == null || hover < 0 && !FcCockpitCursor.Out && held == "") return;
            if (mouse.leftButton.wasPressedThisFrame && !padMod && hover >= 0 && !switches.Knob(hover)) Press(0);
            Hold(mouse.leftButton.isPressed && !padMod);
            if (!C.On("free_look"))
            {
                float turned = mouse.scroll.ReadValue().y;
                if (turned != 0f && Time.time - wheelAt >= 0.03f && hover >= 0 && switches.Turns(hover))
                {
                    wheelAt = Time.time;
                    Press(turned < 0f ? -1 : 1);
                }
            }
            if (hover < 0 || switches.Id(hover) != "JETTISON" || !mouse.leftButton.isPressed) jettisonAt = -1f;
            else if (jettisonAt == -1f) jettisonAt = Time.time + 1f;
            else if (jettisonAt > 0f && Time.time >= jettisonAt)
            {
                jettisonAt = -2f;
                plane.Combat?.RequestJettison(switches.State("GND_JETT", 0) == 1);
            }
        }

        void Hold(bool down)
        {
            if (!down)
            {
                if (held == "STK_MSL" && !heldDone && weapons != null && weapons.Bombs()) weapons.CycleSubMode();
                held = "";
                return;
            }
            if (held == "")
            {
                if (hover < 0) return;
                held = switches.Id(hover);
                heldSince = Time.time;
                heldDone = false;
                return;
            }
            if (held == "STK_MSL" && !heldDone && Time.time - heldSince >= 0.5f)
            {
                heldDone = true;
                if (weapons != null && weapons.Master() != MasterMode.AG) weapons.StepWeapon();
            }
        }

        void Press(int way)
        {
            if (switches == null || hover < 0) return;
            string worked = switches.Id(hover);
            int before = switches.State(worked, 0);
            int state = switches.Work(hover, way);
            if (state != before || worked.StartsWith("WHEEL_")) plane.Audio?.Play(switches.Knob(hover) ? "knob" : "click");
            Worked(worked, state, way);
        }

        void Worked(string id, int state, int way)
        {
            if (avionics.f16 != null && switches != null && !avionics.f16.Allow(plane, switches, id, state))
            {
                switches.Follow(id, id == "JFS" ? 1 : 0);
                return;
            }
            FcInputs inputs = plane.Inputs;
            if (id.StartsWith("MFDL") || id.StartsWith("MFDR"))
            {
                int side = id.StartsWith("MFDR") ? 1 : 0;
                string code = id.Substring(5);
                if (cockpit == null) return;
                if (code == "BRT") cockpit.Dim(side, way);
                else if (int.TryParse(code, out int number) && number > 0) cockpit.Button(side, number, weapons);
                return;
            }
            avionics.Worked(plane, switches, id, state, way);
            switch (id)
            {
                case "STK_CMS": avionics.Dispense(switches); break;
                case "STK_TMS_UP": weapons?.Designate(); break;
                case "STK_TMS_DN": weapons?.Reject(); break;
                case "STK_DMS": weapons?.CycleSoi(); break;
                case "STK_FOV": weapons?.NarrowOrWiden(); break;
                case "THR_UNCAGE": weapons?.ToggleUncage(); break;
                case "THR_ANT": weapons?.Knob(way, 0.15f); break;
                case "THR_DGFT":
                    if (weapons == null) break;
                    MasterMode now = weapons.OverrideMode();
                    if (way > 0 && now == MasterMode.MSL || way < 0 && now == MasterMode.DGFT) weapons.PressOverride(now);
                    else if (way > 0 && now != MasterMode.DGFT) weapons.PressOverride(MasterMode.DGFT);
                    else if (way < 0 && now != MasterMode.MSL) weapons.PressOverride(MasterMode.MSL);
                    break;
                case "ICP_A-A": if (avionics.dedPower) weapons?.PressAA(); break;
                case "ICP_A-G": if (avionics.dedPower) weapons?.PressAG(); break;
                case "GEAR": inputs.gearDown = state == 1; break;
                case "HOOK": inputs.hook = state == 1; break;
                case "PARKING": inputs.parkingBrake = state == 2; break;
                case "ALT_FLAPS": inputs.flaps = state * 2; break;
                case "SPD_BRK": inputs.airbrake = !inputs.airbrake; break;
                case "JFS":
                    EngineState engine = plane.State.engine;
                    if (state != 1 && engine == EngineState.Off && switches.State("MAIN_PWR", 1) > 0 || state == 1 && engine == EngineState.Starting)
                        plane.ToggleEngine();
                    break;
                case "THR_IDLE": plane.ThrottleDetent(); break;
            }
            if (weapons == null) return;
            if (id == "MASTER_ARM") { weapons.arm = state == 2; weapons.simulate = state == 0; }
            else if (id == "LASER") weapons.laserArm = state == 1;
        }

        // ------------------------------------------------------------------ pictures

        void LateUpdate()
        {
            if (!active) return;
            cam = Camera.main;
            if (cam != null) Draw(cam);
        }

        /// <summary>HUD・計器・画面の中身を作る</summary>
        public void Draw(Camera view3d)
        {
            cam = view3d;
            FcState state = plane.State;
            AircraftData data = plane.data;
            Seated = cockpit != null ? cockpit.IsInside(cam.transform.position)
                : data.cockpit != null && Vector3.Distance(cam.transform.position, transform.TransformPoint(data.cockpit.eye)) < NEAR;
            FcHelmet.Look = Seated;
            FcHelmet.LookAhead = transform.InverseTransformDirection(cam.transform.forward);
            if (view != null) { view.aboard = true; view.seated = Seated; }
            float sea = FcWorld.SeaLevel;
            Loadout loadout = plane.Combat != null ? plane.Combat.Loadout : null;
            cockpit?.Show(Seated);
            if (hud != null)
            {
                hud.SetCombiner(Seated ? data.cockpit : null, Seated ? transform.InverseTransformPoint(cam.transform.position) : Vector3.zero);
                hud.Build(cam, state, cam.transform.position, FcWorld.Surface(state.position), sea, weapons, loadout, avionics);
            }
            if (Seated) cockpit?.Draw(state, plane.Inputs, data, sea, weapons, loadout);
            if (Panels) mfd.Draw(state, plane.Inputs, data, sea, weapons, loadout);
        }

        /// <summary>画面に重ねて描くもの(撮影用)</summary>
        public System.Collections.Generic.IEnumerable<FcCanvas> Overlays()
        {
            if (hud != null) yield return hud.canvas;
            if (Panels && mfd != null) yield return mfd.canvas;
        }

        void OnGUI()
        {
            if (!active || cam == null) return;
            warnings.DrawVision(Seated);
            if (Event.current.type == EventType.Repaint)
            {
                hud?.canvas.DrawScreen();
                if (Panels) mfd.canvas.DrawScreen();
            }
            if (switches != null)
            {
                Vector2 at = Pointer(FcCockpitCursor.Out);
                switches.Draw(cam, hover, !FcCockpitCursor.Out, at.x, at.y);
            }
        }
    }
}
