// Ported from ISA Flight Core (ISA_FC_Mfd.c). GPL-3.0-or-later.
using System.Collections.Generic;
using ISA.Core;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>What a pair of displays has chosen: shared by the cockpit's screens and the player's screen (元は毎フレームコピー)</summary>
    public class FcMfdPages
    {
        public readonly int[] slots = new int[30];   // three formats for each display, in each master mode
        public readonly int[] slot = new int[10];    // which of the three shows
        public readonly bool[] menu = new bool[2], clean = new bool[2], cntl = new bool[2];
        public readonly float[] bright = { 1f, 1f };
        public readonly int[] typing = new int[2];   // 0 no, 9 the spacing, 10 the pulses
        public readonly string[] typed = { "", "" };
        public int tfrMode = 3, tfrClear = 1000;     // 1 NORM, 2 LPI, 3 STBY, 4 WX, 0 OFF; [ft], 100 is VLC
        public bool hsdRings = true, hsdRoute = true, hsdBull = true, hsdFcr = true, hsdCentred, hsdCoupled;
        public int hsdMiles = 20;
        public string dte = "";

        public FcMfdPages()
        {
            int[] first = { FcMfd.PAGE_FCR, FcMfd.PAGE_SYS, FcMfd.PAGE_BLANK, FcMfd.PAGE_AUTO, FcMfd.PAGE_HSD, FcMfd.PAGE_TGP };
            for (int mode = 0; mode < 5; mode++)
                for (int i = 0; i < 6; i++) slots[mode * 6 + i] = first[i];
        }
    }

    /// <summary>A camera into a picture on a display: the pod's, the Maverick's seeker</summary>
    public class FcFeed
    {
        const int SIZE = 1024;   // 照準ポッドの映像: 計器盤の画面(2048px)で1画素1画素になる大きさ
        Camera camera;
        RenderTexture target;
        bool used;

        public Texture Show(Vector3 eye, Vector3 forward, Vector3 fallbackUp, float view)
        {
            if (camera == null)
            {
                target = new RenderTexture(SIZE, SIZE, 24) { name = "FcFeed", filterMode = FilterMode.Bilinear };
                var made = new GameObject("FcFeed") { hideFlags = HideFlags.DontSave };
                camera = made.AddComponent<Camera>();
                var hd = made.AddComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData>();
                hd.antialiasing = UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                hd.SMAAQuality = UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData.SMAAQualityLevel.High;
                camera.targetTexture = target;
                camera.nearClipPlane = 5f;
                camera.farClipPlane = 30000f;
            }
            Vector3 up = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.98f ? fallbackUp : Vector3.up;
            camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(forward, up));
            camera.fieldOfView = Mathf.Clamp(view, 0.2f, 120f);
            camera.enabled = true;
            used = true;
            return target;
        }

        /// <summary>After a frame's drawing: a camera not wanted stops rendering</summary>
        public void EndFrame()
        {
            if (!used && camera != null && camera.enabled) camera.enabled = false;
            used = false;
        }

        public void Delete()
        {
            if (camera != null) Object.Destroy(camera.gameObject);
            if (target != null) target.Release();
            camera = null;
            target = null;
        }
    }

    /// <summary>
    /// The multi function displays, the DED and PFL, the HSI, the RWR scope and the lamps. In a cockpit with screens (FcCockpit) they are
    /// drawn into its render target; otherwise, or seen from outside, on the player's screen: one display lower left, one lower right.
    /// Everything is in units of a display's 512 (the layout), scaled by Cell.
    /// </summary>
    public partial class FcMfd
    {
        public const int PAGE_AUTO = 0, PAGE_FCR = 1, PAGE_SMS = 2, PAGE_TGP = 3, PAGE_WPN = 4, PAGE_HSD = 5, PAGE_ENG = 6, PAGE_SYS = 7,
            PAGE_BLANK = 8, PAGE_HAD = 9, PAGE_TFR = 10, PAGE_DTE = 11, PAGE_TCN = 12;
        const float PAGE_IN = 28f, PAGE_SIDE = 456f, BUTTON_AT = 77f, BUTTON_STEP = 89.5f;
        public const int COCKPIT_PIXELS = 2048;
        const float SIZE = 280f, MARGIN = 16f, RADAR_SIZE = 400f, RWR_SIZE = 220f, GAP = 10f;
        const float KNOTS = 1.94384f, FEET = 3.28084f, MILE = 1852f;
        const uint CYAN = 0xFF40E0FF, YELLOW = 0xFFFFE040, BACK = 0xFF000000, SEE_THROUGH = 0x70041A08, FRAME = 0xFF3A4640;
        const uint LAMP_OFF = 0xFF000000, LEGEND_OFF = 0xFF141412, AMBER = 0xFFFFB020, GREEN = 0xFF4AD468, DED_COLOUR = 0xFFB8F040;
        const uint CMDS_COLOUR = 0xFF8CD23C, DIM = 0xFF1E6B30, WHITE = 0xFFC8D2CA, RED = 0xFFFF4040, BLACK = 0xFF000000;

        // the caution panel: the fault each lamp stands for; centres in its cell's 256 x 128
        static readonly string[] CAUTIONS = {"", "", "", "ADC", "AFT|FUEL LOW", "ATF NOT|ENGAGED", "ANTI|SKID",
            "AVIONICS|FAULT", "BUC", "CADC", "CABIN|PRESS", "ECM", "EEC", "ELEC SYS", "ENGINE|FAULT", "EQUIP|HOT", "FLCS|FAULT",
            "FUEL/OIL|HOT", "FWD|FUEL LOW", "HOOK", "IFF", "INLET|ICING", "LE FLAPS", "NUCLEAR", "NWS|FAIL", "OVERHEAT", "OBOGS",
            "PROBE HEAT", "RADAR|ALT", "SEAT NOT|ARMED", "SEC", "STORES|CONFIG"};
        static readonly string[] CAUTION_WORDS = Spaced(CAUTIONS);
        static readonly float[] CAUTION_X = {97.4f, 153.6f, 209.7f, 43.2f, 99.6f, 155.8f, 212.3f, 156.2f, 98.5f, 42.5f,
            211.2f, 154.3f, 98.9f, 42.1f, 41.4f, 155.1f, 43.6f, 98.1f, 100.0f, 211.9f, 154.7f, 41.7f, 42.9f, 210.4f, 211.5f, 99.2f, 210.8f, 210.1f,
            155.4f, 97.8f, 41.0f, 153.9f};
        static readonly float[] CAUTION_Y = {22.0f, 21.3f, 20.6f, 94.0f, 93.3f, 92.6f, 103.6f, 104.4f, 57.4f, 70.0f, 67.9f,
            45.2f, 69.3f, 58.1f, 34.7f, 68.6f, 105.8f, 45.9f, 105.1f, 91.9f, 56.7f, 46.6f, 82.1f, 44.5f, 79.9f, 81.4f, 56.0f, 32.6f, 80.6f, 34.0f,
            22.7f, 33.3f};
        static readonly string[] HSI_NOTES = { "PLS/NAV", "NAV", "TACAN", "PLS/TACAN" };
        static readonly string[] COMPASS = { "N", "3", "6", "E", "12", "15", "S", "21", "24", "W", "30", "33" };

        static string[] Spaced(string[] names)
        {
            var spaced = new string[names.Length];
            for (int i = 0; i < names.Length; i++) spaced[i] = names[i].Replace('|', ' ');
            return spaced;
        }

        public readonly FcCanvas canvas = new FcCanvas();
        public FcMfdPages pages = new FcMfdPages();
        public readonly float[] gauges = new float[(int)Gauge.COUNT];   // what the instruments show, by Gauge
        readonly Vector3 home;
        readonly FcFeed video = new FcFeed(), inset = new FcFeed();
        CombatData combat;
        FcAvionics av;
        FcFireControl fc;
        /// <summary>画面に重ねる MFD・RWR の地の濃さ。文字と線は濃さを変えない</summary>
        public static float Opacity = 0.55f;
        static readonly float[] Opacities = { 0.55f, 0.3f, 0.8f, 1f };
        public static void NextOpacity() => Opacity = Opacities[(System.Array.IndexOf(Opacities, Opacity) + 1) % Opacities.Length];
        bool overlay, painted;   // painted: MFD はカラー(計器盤も重ねた表示も)。RWR は単色のまま
        /// <summary>画面に重ねる表示はカラー: 文字は水色、記号は緑、選択と数値は白、灰色は控えめに</summary>
        uint Paint(uint c, bool text = false)
        {
            if (!painted) return c;
            if (c == WHITE) return 0xFFFFFFFF;
            if (c == DIM) return 0xFF8A968E;
            if (c == GREEN) return text ? 0xFF58DCFF : 0xFF5CFF80;
            return c;
        }
        /// <summary>リニア色空間の合成は暗くなりにくい: 見た目の濃さになるよう不透明度を上げる</summary>
        static float Perceived(float a) => QualitySettings.activeColorSpace == ColorSpace.Linear ? 1f - Mathf.Pow(1f - Mathf.Clamp01(a), 2.2f) : a;
        float originX, originY, zoom = 1f, baseX, baseY, baseK = 1f, reference = 1f;
        bool outside, gunShown;
        int hsiSeen = -1;
        float hsiChanged;
        static Vector3[] cartridge;
        static bool[] cartridgeSet;

        public FcMfd(Vector3 home, CombatData combat)
        {
            this.home = home;
            this.combat = combat;
        }

        public void SetAvionics(FcAvionics avionics) => av = avionics;

        /// <summary>The BRT rocker of a display</summary>
        public void Dim(int side, int way) => pages.bright[side] = Mathf.Clamp(pages.bright[side] + way * 0.1f, 0.1f, 1f);

        bool Power => av == null || av.mfdPower;
        bool Battery => av == null || av.battery;
        public bool BatteryOn => Battery;
        public bool altimeterModel;   // 計器盤の高度計が FlightGear の模型のとき、画面には描かない
        public float altitudeFeet;

        /// <summary>On the player's screen: both displays low at the sides, the warning receiver between. Draw with canvas.DrawScreen()</summary>
        public void Draw(FcState state, FcInputs inputs, AircraftData data, float sea, FcFireControl weapons, Loadout loadout)
        {
            canvas.Clear();
            outside = true;
            overlay = true;
            reference = FcCanvas.ScreenHeight / 1080f;
            float wide = FcCanvas.ScreenWidth / reference, high = 1080f;
            Begin(weapons, data);
            int master = Master(weapons);
            float side = Mathf.Min(high * 0.36f, 400f), top = high - MARGIN - side;   // 下の隅: 文字が潰れない大きさ
            outside = false;
            painted = true;
            for (int i = 0; i < 2; i++)
            {
                baseX = i == 1 ? wide - MARGIN - side : MARGIN;
                baseY = top;
                baseK = side / 512f;
                DrawSide(i, 0f, state, inputs, data, sea, weapons, loadout, master);
                Cell(0f, 0f, 1f);
                bool soi = weapons != null && Power && (i == 1 && (weapons.PodSoi() || weapons.WeaponSoi() || weapons.HadSoi())
                    || i == 0 && !weapons.PodSoi() && !weapons.WeaponSoi() && !weapons.HadSoi() && (weapons.pod.aboard || weapons.Maverick() || weapons.Harm()));
                if (soi) Frame(3f, 3f, 506f, 506f, WHITE);
                Veil(i);
            }
            painted = false;
            baseX = 0f; baseY = 0f; baseK = 1f;
            Cell(0f, 0f, 1f);
            outside = true;
            if (FcThreats.On) Scope(state, MARGIN, top - GAP - RWR_SIZE, RWR_SIZE);   // 左の MFD の上
            overlay = false;
            End();
        }

        /// <summary>The same pages into the cells of the cockpit's render target, 1024 square, and the instruments between the displays</summary>
        public void DrawCockpit(FcState state, FcInputs inputs, AircraftData data, float sea, FcFireControl weapons, Loadout loadout)
        {
            canvas.Clear();
            outside = false;
            reference = COCKPIT_PIXELS / 1024f;
            baseX = 0f; baseY = 0f; baseK = 1f;   // 画面の絵は 1024 の座標で描き、reference で RenderTexture の大きさへ
            Begin(weapons, data);
            int master = Master(weapons);
            painted = true;
            for (int side = 0; side < 2; side++) DrawSide(side, side * 512f, state, inputs, data, sea, weapons, loadout, master);
            painted = false;
            if (weapons != null && Power)
            {
                if (weapons.PodSoi() || weapons.WeaponSoi() || weapons.HadSoi()) { Cell(512f, 0f, 1f); Frame(3f, 3f, 506f, 506f, WHITE); }
                else if (weapons.pod.aboard || weapons.Maverick() || weapons.Harm()) { Cell(0f, 0f, 1f); Frame(3f, 3f, 506f, 506f, WHITE); }
            }
            for (int dim = 0; dim < 2; dim++) { Cell(dim * 512f, 0f, 1f); Veil(dim); }
            float altitude = (state.position.y - sea) * FEET;
            float knots = state.indicated * KNOTS;
            altitudeFeet = altitude;
            Cell(192f, 512f, 1f);
            int thousands = (int)(altitude / 1000f);
            if (altimeterModel) Rect(0f, 0f, 192f, 192f, BLACK);
            else RoundGauge(192f, (altitude - thousands * 1000f) / 1000f, Mathf.RoundToInt(altitude).ToString(), "ALT FT", 10);
            Cell(576f, 512f, 1f);
            Situation(state);
            Cell(768f, 512f, 1f);
            DataEntry(state);
            if (av != null && av.dedBright < 1f) Rect(0f, 0f, 256f, 128f, Argb((1f - av.dedBright) * 235f, 0, 0, 0));
            Cell(768f, 640f, 1f);
            Faults();
            float nozzle = FcEngine.Nozzle(state, data.engine.idleRpm);
            float heat = state.rpm > 0.05f ? 200f + 650f * state.rpm + 120f * state.afterburner : 0f;
            Instruments(state, knots, nozzle, heat);
            Cell(640f, 704f, 1f);
            Scope(state, 0f, 0f, 192f);
            Lamps(state, loadout, altitude, knots);
            Cell(0f, 0f, 1f);
            End();
        }

        void Begin(FcFireControl weapons, AircraftData data)
        {
            if (data.combat != null) combat = data.combat;
            gunShown = weapons != null && weapons.Gun() && weapons.Master() != MasterMode.AG;
            fc = weapons;
        }

        void End()
        {
            video.EndFrame();
            inset.EndFrame();
        }

        void Veil(int side)
        {
            float veil = (1f - pages.bright[side]) * 235f;
            if (veil > 0f) Rect(0f, 0f, 512f, 512f, Argb(veil, 0, 0, 0));
        }

        static int Master(FcFireControl weapons) => weapons == null ? 0 : Mathf.Clamp((int)weapons.Master(), 0, 4);
        static int Slot(int side, int master, int number) => master * 6 + side * 3 + number;

        /// <summary>What a display shows: the format of its selected button, as far as the aircraft has it</summary>
        int Shown(int side, FcFireControl weapons)
        {
            int master = Master(weapons);
            int page = pages.slots[Slot(side, master, pages.slot[master * 2 + side])];
            if (weapons == null)
            {
                if (page == PAGE_HSD || page == PAGE_SYS || page == PAGE_BLANK) return page;
                return side == 0 ? PAGE_ENG : PAGE_SYS;
            }
            bool seeker = weapons.Maverick() || weapons.Harm();
            if (page == PAGE_AUTO)
            {
                if (weapons.HadSoi()) return PAGE_HAD;
                if (weapons.pod.aboard && (weapons.PodSoi() || weapons.podPage)) return PAGE_TGP;
                return seeker ? PAGE_WPN : PAGE_SMS;
            }
            if (page == PAGE_HAD && !weapons.hts.aboard) return PAGE_SMS;
            if (page == PAGE_TGP && !weapons.pod.aboard) return PAGE_SMS;
            if (page == PAGE_WPN && !seeker) return PAGE_SMS;
            return page;
        }

        static string FormatName(int page)
        {
            switch (page)
            {
                case PAGE_FCR: return "FCR";
                case PAGE_SMS: case PAGE_AUTO: return "SMS";
                case PAGE_TGP: return "TGP";
                case PAGE_WPN: return "WPN";
                case PAGE_HSD: return "HSD";
                case PAGE_HAD: return "HAD";
                case PAGE_SYS: return "TEST";
                case PAGE_TFR: return "TFR";
                case PAGE_DTE: return "DTE";
                case PAGE_TCN: return "TCN";
            }
            return "";
        }

        /// <summary>The master menu: the format for the selected button of the bottom row</summary>
        void Menu(int side, int master)
        {
            Label(BUTTON_AT, 13f, "BLANK", GREEN, 18);
            Label(BUTTON_AT + BUTTON_STEP, 13f, "HAD", GREEN, 18);
            Label(BUTTON_AT + BUTTON_STEP * 3f, 13f, "TCN", GREEN, 18);
            Label(12f, BUTTON_AT, "FCR", GREEN, 18, 0f);
            Label(12f, BUTTON_AT + BUTTON_STEP, "TGP", GREEN, 18, 0f);
            Label(12f, BUTTON_AT + BUTTON_STEP * 2f, "WPN", GREEN, 18, 0f);
            Label(12f, BUTTON_AT + BUTTON_STEP * 3f, "TFR", GREEN, 18, 0f);
            Label(500f, BUTTON_AT, "SMS", GREEN, 18, 1f);
            Label(500f, BUTTON_AT + BUTTON_STEP, "HSD", GREEN, 18, 1f);
            Label(500f, BUTTON_AT + BUTTON_STEP * 2f, "DTE", GREEN, 18, 1f);
            Label(500f, BUTTON_AT + BUTTON_STEP * 3f, "TEST", GREEN, 18, 1f);
            BottomRow(side, master);
        }

        void Off(string words)
        {
            Rect(0f, 0f, RADAR_SIZE, RADAR_SIZE, BACK);
            Label(RADAR_SIZE * 0.5f, RADAR_SIZE * 0.5f, words, DIM, 20);
        }

        /// <summary>The words beside the buttons round a display</summary>
        void Legends(int side, int master, int page)
        {
            BottomRow(side, master);
            if (pages.clean[side]) return;
            if (CntlUp(side, page)) { CntlLegends(page); return; }
            switch (page)
            {
                case PAGE_FCR: if (fc != null) FcrLegends(fc.radar); return;
                case PAGE_HSD: HsdLegends(); return;
                case PAGE_TFR: TfrLegends(); return;
                case PAGE_TCN: TcnLegends(); return;
                case PAGE_HAD: if (fc != null) HadLegends(fc); return;
                case PAGE_TGP: if (fc != null) TgpLegends(fc); return;
                case PAGE_DTE:
                    Label(BUTTON_AT + BUTTON_STEP, 13f, "LOAD", WHITE, 16);
                    Label(BUTTON_AT + 3f * BUTTON_STEP, 13f, "SAVE", WHITE, 16);
                    return;
                case PAGE_SMS:
                case PAGE_WPN:
                    Label(BUTTON_AT + BUTTON_STEP, 13f, "SUB", WHITE, 16);
                    Label(500f, BUTTON_AT, "STEP", WHITE, 16, 1f);
                    if (gunShown) Label(BUTTON_AT + 2f * BUTTON_STEP, 13f, FcHud.GunSight == 1 ? "SNAP" : "EEGS", WHITE, 16);
                    return;
            }
        }

        /// <summary>SWAP, the three format buttons with the selected one lit, and DCLT</summary>
        void BottomRow(int side, int master)
        {
            Label(BUTTON_AT, 495f, "SWAP", GREEN, 18);
            for (int i = 0; i < 3; i++)
            {
                float x = BUTTON_AT + (i + 1) * BUTTON_STEP;
                uint colour = GREEN;
                if (pages.slot[master * 2 + side] == i)
                {
                    Rect(x - 30f, 484f, 60f, 22f, GREEN);
                    colour = BLACK;
                }
                Label(x, 495f, FormatName(pages.slots[Slot(side, master, i)]), colour, 18);
            }
            string last = FormatName(pages.slots[Slot(side, master, pages.slot[master * 2 + side])]) == "SMS" ? "S-J" : "DCLT";
            Label(BUTTON_AT + 4f * BUTTON_STEP, 495f, last, GREEN, 18);
        }

        /// <summary>One of the twenty buttons of a display, numbered clockwise from the top left. side 0 left, 1 right</summary>
        public void Button(int side, int number, FcFireControl weapons)
        {
            if (!Power) return;
            int master = Master(weapons);
            if (number == 15)
            {
                for (int i = 0; i < 3; i++)
                {
                    int other = pages.slots[Slot(0, master, i)];
                    pages.slots[Slot(0, master, i)] = pages.slots[Slot(1, master, i)];
                    pages.slots[Slot(1, master, i)] = other;
                }
                int selected = pages.slot[master * 2];
                pages.slot[master * 2] = pages.slot[master * 2 + 1];
                pages.slot[master * 2 + 1] = selected;
                return;
            }
            if (number >= 12 && number <= 14)
            {
                int slot = 14 - number;
                if (pages.slot[master * 2 + side] == slot) pages.menu[side] = !pages.menu[side];
                else { pages.slot[master * 2 + side] = slot; pages.menu[side] = false; }
                return;
            }
            if (number == 11)
            {
                if (weapons != null && !pages.menu[side] && Shown(side, weapons) == PAGE_SMS)
                {
                    weapons.ToggleJettisonPage();
                    pages.typing[side] = 0;
                }
                else pages.clean[side] = !pages.clean[side];
                return;
            }
            if (pages.menu[side])
            {
                int chosen = -1;
                switch (number)
                {
                    case 1: chosen = PAGE_BLANK; break;
                    case 20: chosen = PAGE_FCR; break;
                    case 19: chosen = PAGE_TGP; break;
                    case 18: chosen = PAGE_WPN; break;
                    case 2: chosen = PAGE_HAD; break;
                    case 6: chosen = PAGE_SMS; break;
                    case 7: chosen = PAGE_HSD; break;
                    case 9: chosen = PAGE_SYS; break;
                    case 17: chosen = PAGE_TFR; break;
                    case 8: chosen = PAGE_DTE; break;
                    case 4: chosen = PAGE_TCN; break;
                }
                if (chosen < 0) return;
                for (int k = 0; k < 3; k++)
                    if (chosen != PAGE_BLANK && pages.slots[Slot(side, master, k)] == chosen) pages.slots[Slot(side, master, k)] = PAGE_BLANK;
                pages.slots[Slot(side, master, pages.slot[master * 2 + side])] = chosen;
                pages.menu[side] = false;
                return;
            }
            int page = Shown(side, weapons);
            if (MoreButton(side, page, number) || weapons == null) return;
            if (page == PAGE_SMS && pages.typing[side] != 0) { Keypad(side, number, weapons); return; }
            if (page == PAGE_SMS && StoresButton(side, number, weapons)) return;
            if (page == PAGE_WPN && weapons.Maverick())
            {
                if (number == 20) { weapons.Boresight(); return; }
                if (number == 7) { weapons.StepStation(); return; }
                if (number == 19) { weapons.maverick.auto = !weapons.maverick.auto; return; }
            }
            switch (page)
            {
                case PAGE_FCR:
                    switch (number)
                    {
                        case 1: weapons.CycleRadarMode(); break;
                        case 20: weapons.radar.StepScale(1); break;
                        case 19: weapons.radar.StepScale(-1); break;
                        case 18: weapons.radar.CycleAzimuth(); break;
                        case 17: weapons.radar.CycleBars(); break;
                    }
                    break;
                case PAGE_SMS:
                case PAGE_WPN:
                    if (number == 3 && weapons.Gun() && weapons.Master() != MasterMode.AG) FcHud.GunSight = (FcHud.GunSight + 1) % 2;
                    else if (number == 2) weapons.CycleSubMode();
                    else if (number == 6) weapons.StepWeapon();
                    break;
                case PAGE_HAD:
                    switch (number)
                    {
                        case 1: weapons.CycleSoi(); break;
                        case 3: case 20: weapons.hts.StepScale(1); break;
                        case 7: weapons.HandOver(); break;
                        case 19: weapons.hts.StepScale(-1); break;
                    }
                    break;
                case PAGE_TGP:
                    switch (number)
                    {
                        case 1: weapons.TogglePodStandby(); break;
                        case 2: weapons.CycleSoi(); break;
                        case 3: weapons.pod.CycleFov(1); break;
                        case 4: weapons.pod.CycleSensor(); break;
                        case 20: weapons.ToggleLaser(); break;
                        case 18: weapons.ToggleSnowplow(); break;
                        case 17: weapons.pod.ToggleSpotTracker(); break;
                    }
                    break;
            }
        }

        /// <summary>The digits down both sides, then enter, recall and return along the top</summary>
        void Keypad(int side, int number, FcFireControl weapons)
        {
            int digit = -1;
            if (number >= 16 && number <= 20) digit = 21 - number;
            else if (number >= 6 && number <= 9) digit = number;
            else if (number == 10) digit = 0;
            int type = pages.typing[side];
            if (digit >= 0 && pages.typed[side].Length < 3) pages.typed[side] += digit.ToString();
            else if (number == 2)
            {
                int.TryParse(pages.typed[side], out int value);
                if (type == 9 && value >= 10) weapons.spacing = value;
                else if (type == 10 && value >= 1) weapons.pulses = Mathf.Min(value, 24);
                pages.typing[side] = 0;
            }
            else if (number == 3) pages.typed[side] = "";
            else if (number == 4) pages.typing[side] = 0;
        }

        static readonly string[] Digits = { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9" };

        void EntryPage(int side, string title)
        {
            Rect(0f, 0f, 512f, 470f, BACK);
            Label(256f, 180f, title, WHITE, 22);
            Label(256f, 230f, pages.typed[side] + "_", GREEN, 36);
            Label(BUTTON_AT + BUTTON_STEP, 13f, "ENTR", WHITE, 16);
            Label(BUTTON_AT + 2f * BUTTON_STEP, 13f, "RCL", WHITE, 16);
            Label(BUTTON_AT + 3f * BUTTON_STEP, 13f, "RTN", WHITE, 16);
            for (int i = 0; i < 5; i++)
            {
                Label(14f, BUTTON_AT + i * BUTTON_STEP, Digits[i + 1], WHITE, 20, 0f);
                Label(498f, BUTTON_AT + i * BUTTON_STEP, Digits[(6 + i) % 10], WHITE, 20, 1f);
            }
        }

        void MaverickSettings(int side, FcFireControl weapons)
        {
            Label(500f, BUTTON_AT + BUTTON_STEP, "STA " + weapons.MaverickStation(), WHITE, 16, 1f);
            if (pages.clean[side]) return;
            WeaponData w = weapons.GroundData();
            if (w != null && w.Seeker == SeekerKind.HeatImage) Label(12f, BUTTON_AT + BUTTON_STEP, weapons.maverick.auto ? "AUTO" : "MAN", WHITE, 16, 0f);
            uint colour = WHITE;
            if (FcWorld.Now - weapons.boresighted < 2f)
            {
                Rect(8f, BUTTON_AT - 12f, 62f, 24f, 0xFFE0E8E0);
                colour = BLACK;
            }
            Label(12f, BUTTON_AT, "BSGT", colour, 16, 0f);
        }

        /// <summary>The buttons of the stores page. Whether it was one of its own</summary>
        bool StoresButton(int side, int number, FcFireControl weapons)
        {
            if (weapons.jettisonPage)
            {
                switch (number)
                {
                    case 3: weapons.ChooseJettison(5); break;
                    case 19: weapons.ChooseJettison(4); break;
                    case 18: weapons.ChooseJettison(3); break;
                    case 7: weapons.ChooseJettison(6); break;
                    case 8: weapons.ChooseJettison(7); break;
                }
                return true;
            }
            if (number == 7 && (weapons.Maverick() || weapons.Harm())) { weapons.TogglePower(); return true; }
            if (!weapons.Bombs()) return false;
            if (number == 8) weapons.pair = !weapons.pair;
            else if (number == 9 || number == 10) { pages.typing[side] = number; pages.typed[side] = ""; }
            else if (number == 18) weapons.fuze = (weapons.fuze + 1) % 3;
            else return false;
            return true;
        }

        static readonly string[] Fuzes = { "NSTL", "NOSE", "TAIL" };

        /// <summary>The release settings beside their buttons, the entry page, or the stations that can be thrown off</summary>
        void StoresSettings(int side, FcFireControl weapons, Loadout loadout)
        {
            if (weapons.jettisonPage)
            {
                Rect(0f, 0f, 512f, 470f, BACK);
                Label(256f, 150f, "S-J", AMBER, 30);
                Choice(BUTTON_AT + 2f * BUTTON_STEP, 40f, 5, weapons, loadout);
                Choice(70f, BUTTON_AT + BUTTON_STEP, 4, weapons, loadout);
                Choice(70f, BUTTON_AT + 2f * BUTTON_STEP, 3, weapons, loadout);
                Choice(442f, BUTTON_AT + BUTTON_STEP, 6, weapons, loadout);
                Choice(442f, BUTTON_AT + 2f * BUTTON_STEP, 7, weapons, loadout);
                return;
            }
            if (pages.typing[side] != 0) { EntryPage(side, pages.typing[side] == 9 ? "IMPACT SPACING FT" : "REL PULSES"); return; }
            if (weapons.Maverick() || weapons.Harm())
            {
                bool on = weapons.Harm() ? weapons.harmPower : weapons.mavPower;
                Label(500f, BUTTON_AT + BUTTON_STEP, on ? "PWR ON" : "PWR OFF", WHITE, 16, 1f);
            }
            if (!weapons.Bombs()) return;
            Label(500f, BUTTON_AT + 2f * BUTTON_STEP, weapons.pair ? "PAIR" : "SGL", WHITE, 16, 1f);
            Label(500f, BUTTON_AT + 3f * BUTTON_STEP, weapons.spacing + "FT", WHITE, 16, 1f);
            Label(500f, BUTTON_AT + 4f * BUTTON_STEP, "RP " + weapons.pulses, WHITE, 16, 1f);
            Label(12f, BUTTON_AT + 2f * BUTTON_STEP, Fuzes[Mathf.Clamp(weapons.fuze, 0, 2)], WHITE, 16, 0f);
        }

        /// <summary>One station of the jettison page, boxed when chosen</summary>
        void Choice(float x, float y, int number, FcFireControl weapons, Loadout loadout)
        {
            if (combat == null || loadout == null) return;
            for (int i = 0; i < combat.stations.Count; i++)
            {
                if (combat.stations[i].number != number || !weapons.Jettisonable(i)) continue;
                StoreData store = combat.Arsenal.Store(loadout.stores[i]);
                uint colour = GREEN;
                if ((weapons.jettison & (1 << i)) != 0)
                {
                    Rect(x - 50f, y - 24f, 100f, 48f, 0xFFE0E8E0);
                    colour = BLACK;
                }
                Label(x, y - 11f, "STA " + number, colour, 16);
                if (store != null) Label(x, y + 11f, store.code, colour, 16);
            }
        }

        /// <summary>One display's page, its legends and settings, in the cell at left of the render target's measure</summary>
        void DrawSide(int side, float left, FcState state, FcInputs inputs, AircraftData data, float sea, FcFireControl weapons, Loadout loadout, int master)
        {
            Cell(left, 0f, 1f);
            if (!Power) { Rect(0f, 0f, 512f, 512f, BLACK); return; }
            int page = Shown(side, weapons);
            if (pages.menu[side])
            {
                Rect(0f, 0f, 512f, 512f, BACK);
                Menu(side, master);
                return;
            }
            bool large = page == PAGE_FCR || page == PAGE_TGP || page == PAGE_WPN || page == PAGE_HAD;
            Cell(left + PAGE_IN, PAGE_IN, PAGE_SIDE / (large ? RADAR_SIZE : SIZE));
            Vector3 origin = state.position;
            switch (page)
            {
                case PAGE_FCR: if (pages.cntl[side]) FcrControl(); else Radar(0f, 0f, state, weapons, sea); break;
                case PAGE_TFR: TfrPage(state, origin, sea); break;
                case PAGE_DTE: DtePage(); break;
                case PAGE_TCN: TcnPage(state); break;
                case PAGE_TGP: if (weapons.podPower) PodPage(0f, 0f, state, weapons, sea); else Off("TGP OFF"); break;
                case PAGE_WPN:
                    if (weapons.Maverick() && !weapons.mavPower) Off("MAV OFF");
                    else if (weapons.Maverick() && !weapons.maverick.on) Off("NOT TIMED OUT");
                    else if (weapons.Maverick()) MaverickPage(0f, 0f, state, weapons, loadout);
                    else if (!weapons.harmPower) Off("HARM OFF");
                    else HarmPage(0f, 0f, state, weapons, loadout);
                    break;
                case PAGE_SMS: Stores(0f, 0f, weapons, loadout); break;
                case PAGE_HSD: if (pages.cntl[side]) HsdControl(); else Navigation(0f, 0f, state, origin); break;
                case PAGE_ENG: Engine(0f, 0f, state, inputs, data); break;
                case PAGE_SYS: Systems(0f, 0f, state, inputs); break;
                case PAGE_BLANK: Rect(0f, 0f, SIZE, SIZE, BACK); break;
                case PAGE_HAD: HadPage(0f, 0f, state, weapons); break;
            }
            Cell(left, 0f, 1f);
            Rect(0f, 0f, 512f, PAGE_IN, BACK);
            Rect(0f, PAGE_IN + PAGE_SIDE, 512f, 512f - PAGE_IN - PAGE_SIDE, BACK);
            Rect(0f, PAGE_IN, PAGE_IN, PAGE_SIDE, BACK);
            Rect(PAGE_IN + PAGE_SIDE, PAGE_IN, 512f - PAGE_IN - PAGE_SIDE, PAGE_SIDE, BACK);
            Legends(side, master, page);
            if (page == PAGE_SMS) StoresSettings(side, weapons, loadout);
            else if (page == PAGE_WPN && weapons.Maverick()) MaverickSettings(side, weapons);
        }

        void Cell(float x, float y, float scale)
        {
            originX = baseX + x * baseK;
            originY = baseY + y * baseK;
            zoom = scale * baseK;
        }

        /// <summary>A round instrument filling a cell: three quarters of a turn, its value in figures below the middle</summary>
        void RoundGauge(float side, float share, string figures, string name, int marks)
        {
            float c = side * 0.5f, radius = side * 0.46f;
            int small = Mathf.RoundToInt(side * 0.1f), large = Mathf.RoundToInt(side * 0.15f);
            Rect(0f, 0f, side, side, 0xFF050607);
            for (int i = 0; i <= marks; i++)
            {
                float a = (135f + i * 270f / marks) * Mathf.Deg2Rad;
                Line(c + Mathf.Cos(a) * radius * 0.8f, c + Mathf.Sin(a) * radius * 0.8f, c + Mathf.Cos(a) * radius, c + Mathf.Sin(a) * radius, WHITE, side * 0.018f);
            }
            float needle = (135f + Mathf.Clamp01(share) * 270f) * Mathf.Deg2Rad;
            Line(c, c, c + Mathf.Cos(needle) * radius * 0.75f, c + Mathf.Sin(needle) * radius * 0.75f, WHITE, side * 0.03f);
            if (Battery) Label(c, c + side * 0.2f, figures, GREEN, large);
            Label(c, c + side * 0.36f, name, WHITE, small);
        }

        /// <summary>The warning lights under the glareshield, the wheel lights, the caution panel and the dispenser's window</summary>
        void Lamps(FcState state, Loadout loadout, float altitude, float knots)
        {
            bool battery = Battery;
            bool test = battery && av != null && av.lampTest;
            bool fire = battery && av != null && av.fireTest;
            bool engine = battery && state.rpm < 0.6f;
            bool hydraulic = battery && state.rpm < 0.2f;
            bool controls = battery && av != null && av.flcsWarn;
            bool sinking = state.onGround || state.velocity.y * 196.85f < -250f;
            bool config = battery && altitude < 10000f && knots < 190f && sinking && state.gear < 0.99f;
            bool master = battery && av != null && av.master;
            Cell(256f, 896f, 1f); Lamp("MASTER", "CAUTION", master || test, master || test, 0xFFFFC820);
            Cell(352f, 896f, 1f); Lamp("ENG FIRE", "ENGINE", fire || test, engine || test, 0xFFFF5020);
            Cell(448f, 896f, 1f); Lamp("HYD/OIL", "PRESS", hydraulic || test, hydraulic || test, 0xFFFF5020);
            Cell(544f, 896f, 1f); Lamp("FLCS", "DBU ON", controls || test, test, 0xFFFF5020);
            Cell(640f, 896f, 1f); Lamp("TO/LDG", "CONFIG", config || test, config || test, 0xFFFF5020);
            Cell(736f, 896f, 1f);
            bool oxygen = battery && av != null && av.f16 != null && av.f16.oxygenLow;
            Lamp("CANOPY", "OXY LOW", test || battery && state.canopy > 0.01f, test || oxygen, 0xFFFF5020);
            RwrKeys(battery, test);
            Cell(832f, 896f, 1f);
            LampHalf(0f, 0f, 64f, 64f, "", battery && (state.gear > 0.99f || test), 0xFF40E060, 13);
            Cell(896f, 896f, 1f);
            float alpha = state.alpha * Mathf.Rad2Deg;
            bool indexer = battery && state.gear > 0.99f && !state.onGround;
            Indexer(0, alpha > 14f && indexer || test, 0xFF40E060);
            Indexer(1, alpha > 11f && alpha < 15f && indexer || test, 0xFFFFB020);
            Indexer(2, alpha < 12f && indexer || test, 0xFFFF4040);
            Cell(960f, 896f, 1f);
            bool door = av != null && av.refuelDoor;
            bool steer = state.onGround && state.gear > 0.99f && knots < 70f && !door;
            LampHalf(4f, 2f, 56f, 40f, "RDY", battery && (door || test), 0xFF40A0FF, 13);
            LampHalf(4f, 44f, 56f, 40f, "AR/NWS", battery && (steer || test), 0xFF40E060, 11);
            LampHalf(4f, 86f, 56f, 40f, "DISC", battery && test, AMBER, 13);
            Cell(0f, 896f, 1f);
            Rect(0f, 0f, 256f, 128f, BLACK);
            for (int i = 0; i < CAUTIONS.Length; i++)
            {
                bool lit = test || battery && av != null && CAUTIONS[i] != "" && av.faults.Contains(CAUTIONS[i]);
                LampHalf(256f - CAUTION_X[i] - 27f, CAUTION_Y[i] - 6.5f, 54f, 13f, CAUTION_WORDS[i], lit, AMBER, 6);
            }
            Cell(832f, 704f, 1f);
            Rect(0f, 0f, 192f, 64f, BLACK);
            if (loadout == null || !battery || av == null || av.cmds == FcAvionics.CMDS_OFF) return;
            if (loadout.chaff + loadout.flares == 0) Label(22f, 10f, "NO GO", CMDS_COLOUR, 13);
            else Label(58f, 10f, "GO", CMDS_COLOUR, 13);
            if (av.dispenseReady) Label(127f, 10f, "DISPENSE  RDY", CMDS_COLOUR, 13);
            if (av.showChaff) Label(120f, 33f, CmdsCount(loadout.chaff, av.bingoChaff), CMDS_COLOUR, 14);
            if (av.showFlare) Label(168f, 33f, CmdsCount(loadout.flares, av.bingoFlare), CMDS_COLOUR, 14);
        }

        static string CmdsCount(int count, int bingo) => count <= bingo ? "Lo" + count : count.ToString();

        /// <summary>One symbol of the AoA indexer, in a third of its 64 x 128 cell: 0 the chevron down, 1 the ring, 2 the chevron up</summary>
        void Indexer(int which, bool lit, uint colour)
        {
            float top = which * 42.6f;
            Rect(0f, top, 64f, 42.6f, BLACK);
            uint ink = lit ? colour : 0xFF080808;
            float cx = 32f, cy = top + 21.3f;
            if (which == 1)
            {
                Arc(cx, cy, 12f, 0f, 360f, ink);
                Arc(cx, cy, 9f, 0f, 360f, ink);
                return;
            }
            float tip = which == 2 ? -14f : 14f;
            Line(cx - 18f, cy - tip * 0.6f, cx, cy + tip * 0.6f, ink, 5f);
            Line(cx + 18f, cy - tip * 0.6f, cx, cy + tip * 0.6f, ink, 5f);
        }

        void Lamp(string upper, string lower, bool upperLit, bool lowerLit, uint colour)
        {
            LampHalf(0f, 0f, 96f, 32f, upper, upperLit, colour, 15);
            LampHalf(0f, 32f, 96f, 32f, lower, lowerLit, colour, 15);
        }

        /// <summary>A lens and its legend: lit in its colour, or dark with the legend just showing</summary>
        void LampHalf(float x, float y, float w, float h, string legend, bool lit, uint colour, int size)
        {
            uint back = LAMP_OFF, ink = LEGEND_OFF;
            if (lit)
            {
                back = 0xFF000000 | ((colour >> 16 & 0xFF) / 6) << 16 | ((colour >> 8 & 0xFF) / 6) << 8 | (colour & 0xFF) / 6;
                ink = colour;
            }
            Rect(x, y, w, h, back);
            Frame(x, y, w, h, BLACK);
            if (legend != "") Label(x + w * 0.5f, y + h * 0.5f, legend, ink, size);
        }

        /// <summary>The data entry display: the page the upfront controls have chosen</summary>
        void DataEntry(FcState state)
        {
            Rect(0f, 0f, 256f, 120f, BLACK);
            if (av == null || !av.dedPower) return;
            List<string> lines = av.ded.Lines(state);
            for (int i = 0; i < lines.Count && i < 5; i++) Mono(6f, 14f + i * 23f, lines[i], DED_COLOUR, 10.2f, 17);
        }

        /// <summary>One line of the fixed pitch displays: each character in its own cell, those between asterisks reversed</summary>
        void Mono(float x, float y, string text, uint colour, float cell, int size)
        {
            bool reversed = false;
            for (int i = 0, column = 0; i < text.Length; i++, column++)
            {
                char ch = text[i];
                float cx = x + (column + 0.5f) * cell;
                if (ch == '*')
                {
                    reversed = !reversed;
                    Glyph(cx, y, ch, colour, size);
                    continue;
                }
                if (ch == '^')
                {
                    float h = size * 0.42f;
                    Line(cx, y - h, cx, y + h, colour, 1.5f);
                    Line(cx - 3f, y - h + 3f, cx, y - h, colour, 1.5f);
                    Line(cx + 3f, y - h + 3f, cx, y - h, colour, 1.5f);
                    Line(cx - 3f, y + h - 3f, cx, y + h, colour, 1.5f);
                    Line(cx + 3f, y + h - 3f, cx, y + h, colour, 1.5f);
                    continue;
                }
                if (reversed)
                {
                    Rect(cx - cell * 0.5f, y - size * 0.62f, cell, size * 1.24f, colour);
                    if (ch != ' ') Glyph(cx, y, ch, BLACK, size);
                }
                else if (ch != ' ') Glyph(cx, y, ch, colour, size);
            }
        }

        static readonly Dictionary<char, string> Chars = new Dictionary<char, string>();
        void Glyph(float x, float y, char ch, uint colour, int size)
        {
            if (!Chars.TryGetValue(ch, out string one)) Chars[ch] = one = ch.ToString();
            Label(x, y, one, colour, size);
        }

        /// <summary>A fault as the PFL writes it: the system, then what is wrong</summary>
        static readonly Dictionary<string, string> PflLines = new Dictionary<string, string>();
        static string PflLine(string fault)
        {
            if (PflLines.TryGetValue(fault, out string line)) return line;
            string words = fault.Replace('|', ' ');
            int space = words.IndexOf(' ');
            if (space < 0) line = words + " FAIL";
            else line = words.Substring(0, space).PadRight(6) + words.Substring(space + 1);
            PflLines[fault] = line;
            return line;
        }

        /// <summary>The horizontal situation indicator: compass, heading bug, course and its deviation, the way to the steerpoint</summary>
        void Situation(FcState state)
        {
            const float side = 192f, c = side * 0.5f, radius = 74f;
            Rect(0f, 0f, side, side, 0xFF050607);
            if (av == null || !av.main) return;
            float heading = FcMath.Heading(state.forward);
            for (int i = 0; i < 36; i++)
            {
                float a = (i * 10 - heading) * Mathf.Deg2Rad;
                float inner = i % 3 == 0 ? radius - 8f : radius - 5f;
                Line(c + Mathf.Sin(a) * inner, c - Mathf.Cos(a) * inner, c + Mathf.Sin(a) * radius, c - Mathf.Cos(a) * radius, WHITE, 2f);
                if (i % 3 == 0) Label(c + Mathf.Sin(a) * (radius - 17f), c - Mathf.Cos(a) * (radius - 17f), COMPASS[i / 3], WHITE, 11);
            }
            Line(c, c - 10f, c, c + 9f, WHITE, 3f);
            Line(c - 9f, c, c + 9f, c, WHITE, 3f);
            float bug = (av.headingBug - heading) * Mathf.Deg2Rad;
            Line(c + Mathf.Sin(bug - 0.07f) * (radius + 8f), c - Mathf.Cos(bug - 0.07f) * (radius + 8f),
                c + Mathf.Sin(bug + 0.07f) * (radius + 8f), c - Mathf.Cos(bug + 0.07f) * (radius + 8f), AMBER, 6f);
            bool received = av.nav;
            Vector3 at = av.Point();
            if (av.hsi >= 2)
            {
                FcStation station = av.TunedTacan();
                received = station != null;
                if (station != null) at = station.Beacon();
            }
            Vector3 way = av.hsi < 2 ? at - av.Here(state.position) : at - state.position;
            way.y = 0f;
            float miles = way.magnitude / MILE;
            float bearing = way.sqrMagnitude > 1f ? FcMath.Heading(way) : 0f;
            if (!received) bearing = heading + 90f;
            float toward = (bearing - heading) * Mathf.Deg2Rad;
            if (received)
            {
                Line(c + Mathf.Sin(toward) * (radius + 2f), c - Mathf.Cos(toward) * (radius + 2f), c + Mathf.Sin(toward) * (radius + 14f), c - Mathf.Cos(toward) * (radius + 14f), GREEN, 5f);
                Line(c - Mathf.Sin(toward) * (radius + 2f), c + Mathf.Cos(toward) * (radius + 2f), c - Mathf.Sin(toward) * (radius + 10f), c + Mathf.Cos(toward) * (radius + 10f), GREEN, 2f);
            }
            float course = (av.course - heading) * Mathf.Deg2Rad;
            float dx = Mathf.Sin(course), dy = -Mathf.Cos(course);
            Line(c + dx * 28f, c + dy * 28f, c + dx * 52f, c + dy * 52f, WHITE, 3f);
            Line(c - dx * 28f, c - dy * 28f, c - dx * 52f, c - dy * 52f, WHITE, 3f);
            float off = Mathf.DeltaAngle(av.course, bearing);
            if (off > 90f) off = 180f - off;
            if (off < -90f) off = -180f - off;
            for (int dot = -2; dot <= 2; dot++)
                if (dot != 0) Rect(c - dy * dot * 12f - 1.5f, c + dx * dot * 12f - 1.5f, 3f, 3f, WHITE);
            float fromCourse = Mathf.DeltaAngle(av.course, bearing + 180f);
            bool landing = av.Landing();
            if (received && !landing && av.hsi >= 2)
            {
                float flag = Mathf.Abs(fromCourse) <= 90f ? -18f : 18f;
                float tx = c + dx * flag + dy * 14f, ty = c + dy * flag - dx * 14f, tip = flag < 0f ? -6f : 6f;
                Line(tx - dy * 5f, ty + dx * 5f, tx + dx * tip, ty + dy * tip, WHITE, 2f);
                Line(tx + dx * tip, ty + dy * tip, tx + dy * 5f, ty - dx * 5f, WHITE, 2f);
                Line(tx + dy * 5f, ty - dx * 5f, tx - dy * 5f, ty + dx * 5f, WHITE, 2f);
            }
            if (!received) off = 0f;
            float shift = Mathf.Clamp(off / 5f, -2.2f, 2.2f) * 12f;
            if (landing)
            {
                FcNav.Beams(FcNav.Ils(av.ils), state.position, out float localizer, out float glide, out bool glideValid);
                shift = -Mathf.Clamp(localizer / FcNav.LOCALIZER_FULL, -1f, 1f) * 24f;
                if (glideValid)
                {
                    float height = c + Mathf.Clamp(glide / FcNav.GLIDE_FULL, -1f, 1f) * 24f;
                    Line(c - 26f, height, c + 26f, height, AMBER, 2f);
                }
            }
            if (received) Line(c - dy * shift + dx * 26f, c + dx * shift + dy * 26f, c - dy * shift - dx * 26f, c + dx * shift - dy * 26f, AMBER, 3f);
            else
            {
                for (int piece = -2; piece < 2; piece++)
                {
                    float p0 = piece * 13f + 2f, p1 = piece * 13f + 10f;
                    Line(c + dx * p0, c + dy * p0, c + dx * p1, c + dy * p1, AMBER, 3f);
                }
                Rect(c + 30f, c - 34f, 22f, 10f, RED);
                Label(c + 41f, c - 29f, "CDI", BLACK, 9);
            }
            int whole = (int)miles, tenth = (int)((miles - whole) * 10f);
            if (received && whole < 1000)
            {
                Label(4f, 10f, whole.ToString("000"), WHITE, 14, 0f);
                Label(31f, 12f, Digits[Mathf.Clamp(tenth, 0, 9)], WHITE, 10, 0f);
            }
            else Rect(3f, 3f, 34f, 15f, 0xFFB01818);
            Label(side - 4f, 10f, "CRS " + av.course.ToString("000"), WHITE, 13, 1f);
            if (av.hsi == 0 || av.hsi == 3) Label(4f, side - 9f, "PLS", GREEN, 13, 0f);
            Label(side - 4f, side - 9f, av.hsi >= 2 ? "TCN" : "NAV", GREEN, 13, 1f);
            float now = FcWorld.Now;
            if (hsiSeen != av.hsi) { hsiSeen = av.hsi; hsiChanged = now; }
            if (now - hsiChanged < 1f)
            {
                Rect(c - 40f, c + 18f, 80f, 18f, 0xFF050607);
                Label(c, c + 27f, HSI_NOTES[Mathf.Clamp(av.hsi, 0, 3)], WHITE, 14);
            }
        }

        /// <summary>What the needles, dials and drums show, by Gauge</summary>
        void Instruments(FcState state, float knots, float nozzle, float heat)
        {
            gauges[(int)Gauge.KIAS] = knots;
            gauges[(int)Gauge.MACH] = state.mach;
            gauges[(int)Gauge.RPM] = state.rpm * 100f;
            gauges[(int)Gauge.FTIT] = heat;
            gauges[(int)Gauge.NOZZLE] = nozzle;
            float total = 0f, forward = 0f, aft = 0f, pph = 0f;
            if (av != null && av.battery) { total = av.total; forward = av.forwardRight; aft = av.aftLeft; }
            if (av != null) pph = Mathf.Max(0f, av.flow);
            gauges[(int)Gauge.FUEL_FR] = forward;
            gauges[(int)Gauge.FUEL_AL] = aft;
            float scale = 10f;
            for (int i = (int)Gauge.FUEL_10; i <= (int)Gauge.FUEL_100000; i++, scale *= 10f) gauges[i] = total - Mathf.Floor(total / scale) * scale;
            scale = 100f;
            for (int j = (int)Gauge.FLOW_100; j <= (int)Gauge.FLOW_10000; j++, scale *= 10f) gauges[j] = pph / scale - Mathf.Floor(pph / scale / 10f) * 10f;
            gauges[(int)Gauge.ROLL] = Mathf.Atan2(-state.right.y, state.up.y) * Mathf.Rad2Deg;
            gauges[(int)Gauge.PITCH] = Mathf.Asin(Mathf.Clamp(state.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            gauges[(int)Gauge.HEADING] = FcMath.Heading(state.forward);
        }

        /// <summary>The pilot's fault list: what has come up and is not yet acknowledged</summary>
        void Faults()
        {
            Rect(0f, 0f, 256f, 80f, BLACK);
            if (!Battery || av == null) return;
            for (int i = 0; i < av.listed.Count && i < 5; i++) Mono(5f, 9f + i * 15.5f, PflLine(av.listed[i]), DED_COLOUR, 10.25f, 13);
        }

        void Edge(float x, float y, float side)
        {
            if (outside) Frame(x, y, side, side, FRAME);
        }

        void Panel(float x, float y, string title, float side = SIZE)
        {
            Rect(x, y, side, side, BACK);
            Edge(x, y, side);
            Label(x + side * 0.5f, y + 14f * side / SIZE, title, WHITE, Mathf.RoundToInt(16f * Mathf.Max(0.8f, side / SIZE)));
        }

        // ---- drawing, in the units of the cell ----
        float PX(float x) => (originX + x * zoom) * reference;
        float PY(float y) => (originY + y * zoom) * reference;
        float S(float v) => v * zoom * reference;

        static Color32 Colour(uint c) => new Color32((byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)(c >> 24));
        static uint Argb(float a, int r, int g, int b) => (uint)Mathf.Clamp(Mathf.RoundToInt(a), 0, 255) << 24 | (uint)r << 16 | (uint)g << 8 | (uint)b;

        void Rect(float x, float y, float w, float h, uint colour)
        {
            if (w <= 0f || h <= 0f) return;
            if (overlay && (colour == BACK || colour == BLACK || colour == SEE_THROUGH)) colour = Argb(Perceived(Opacity) * 255f, 0, 0, 0);
            else if (outside && colour == BACK) colour = SEE_THROUGH;
            if (overlay && colour >> 24 > 0 && (colour & 0x00FFFFFF) == 0) colour = Argb(Perceived((colour >> 24) / 255f * Opacity) * 255f, 0, 0, 0);
            canvas.colour = Colour(Paint(colour));
            canvas.Fill(PX(x), PY(y), S(w), S(h));
        }

        void Line(float x0, float y0, float x1, float y1, uint colour, float width)
        {
            canvas.colour = Colour(Paint(colour));
            canvas.Line(PX(x0), PY(y0), PX(x1), PY(y1), Mathf.Max(0.8f, S(width)));
        }

        void Frame(float x, float y, float w, float h, uint colour)
        {
            Line(x, y, x + w, y, colour, 2f);
            Line(x + w, y, x + w, y + h, colour, 2f);
            Line(x + w, y + h, x, y + h, colour, 2f);
            Line(x, y + h, x, y, colour, 2f);
        }

        /// <summary>Angles in degrees, clockwise from three o'clock</summary>
        void Arc(float x, float y, float radius, float from, float to, uint colour, float width = 2f)
        {
            int pieces = Mathf.Max(1, Mathf.CeilToInt((to - from) / 6f));
            float step = (to - from) / pieces * Mathf.Deg2Rad, a = from * Mathf.Deg2Rad;
            float px = x + Mathf.Cos(a) * radius, py = y + Mathf.Sin(a) * radius;
            for (int i = 1; i <= pieces; i++)
            {
                float b = a + step * i, qx = x + Mathf.Cos(b) * radius, qy = y + Mathf.Sin(b) * radius;
                Line(px, py, qx, qy, colour, width);
                px = qx; py = qy;
            }
        }

        /// <summary>A run of straight pieces: x and y of each point in turn</summary>
        void Stroke(float[] at, int count, bool closed, uint colour, float width)
        {
            for (int i = 0; i + 1 < count; i++) Line(at[i * 2], at[i * 2 + 1], at[i * 2 + 2], at[i * 2 + 3], colour, width);
            if (closed && count > 2) Line(at[count * 2 - 2], at[count * 2 - 1], at[0], at[1], colour, width);
        }

        readonly float[] points = new float[16];
        void Diamond(float px, float py, float d, uint colour, float width)
        {
            points[0] = px; points[1] = py - d; points[2] = px + d; points[3] = py; points[4] = px; points[5] = py + d; points[6] = px - d; points[7] = py;
            Stroke(points, 4, true, colour, width);
        }

        readonly List<Vector2> corners = new List<Vector2>(8);
        void Shape(uint colour, float ax, float ay, float bx, float by, float cx, float cy, float dx, float dy)
        {
            corners.Clear();
            corners.Add(new Vector2(PX(ax), PY(ay))); corners.Add(new Vector2(PX(bx), PY(by)));
            corners.Add(new Vector2(PX(cx), PY(cy))); corners.Add(new Vector2(PX(dx), PY(dy)));
            canvas.colour = Colour(Paint(colour));
            canvas.Polygon(corners);
        }

        /// <summary>side 0 the text begins at the point, 0.5 it is centred on it, 1 it ends there</summary>
        void Label(float x, float y, string text, uint colour, int size, float side = 0.5f)
        {
            if (string.IsNullOrEmpty(text)) return;
            canvas.colour = Colour(Paint(colour, true));
            float s = S(size);
            canvas.Text(PX(x), PY(y), text, side, s, Mathf.Max(0.8f, s * 0.085f));
        }

        void Picture(FcFeed feed, float left, float top, float side, FcState state, Vector3 eye, Vector3 forward, float view)
        {
            Texture seen = feed.Show(eye, forward, state.forward, view);
            canvas.Image(seen, PX(left), PY(top), S(side), S(side), overlay ? Perceived(Opacity) : 1f);   // 重ねた MFD では地と同じ濃さで透ける
        }

        public void Delete()
        {
            video.Delete();
            inset.Delete();
        }

        // the data cartridge keeps world positions: the floating origin moves under it
        static void Save(FcAvionics avionics)
        {
            cartridge = new Vector3[FcAvionics.POINTS];
            cartridgeSet = new bool[FcAvionics.POINTS];
            for (int i = 0; i < FcAvionics.POINTS; i++)
            {
                cartridgeSet[i] = avionics.pointSet[i];
                double3 w = WorldSpace.ToWorld(avionics.points[i]);
                cartridge[i] = new Vector3((float)w.x, (float)w.y, (float)w.z);
                cartridgeWorld[i] = w;
            }
        }

        static readonly double3[] cartridgeWorld = new double3[FcAvionics.POINTS];

        static void Load(FcAvionics avionics)
        {
            for (int i = 0; i < FcAvionics.POINTS; i++)
            {
                avionics.pointSet[i] = cartridgeSet[i];
                avionics.points[i] = WorldSpace.ToLocal(cartridgeWorld[i]);
            }
        }
    }
}
