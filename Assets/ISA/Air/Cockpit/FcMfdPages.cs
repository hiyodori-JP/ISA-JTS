// Ported from ISA Flight Core (ISA_FC_Mfd.c): the formats. GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    public partial class FcMfd
    {
        static readonly string[] Numbers = MakeNumbers();
        static string[] MakeNumbers()
        {
            var made = new string[2000];
            for (int i = 0; i < made.Length; i++) made[i] = (i - 1000).ToString();
            return made;
        }
        /// <summary>最適化: 毎フレームの数字文字列を作らない</summary>
        static string N(int v) => v >= -1000 && v < 1000 ? Numbers[v + 1000] : v.ToString();

        static readonly string[] Roots = { "CRM", "CRM", "CRM", "ACM", "ACM", "ACM", "GM", "GM", "GMT", "SEA", "AGR" };
        static readonly string[] Subs = { "RWS", "TWS", "VSR", "20", "60", "BORE", "", "SAR", "", "", "" };
        static readonly string[] Modes = { "NAV", "A-A", "A-G", "DGFT", "MSL" };
        static readonly string[] Ways = { "CCIP", "CCRP", "STRF" };
        static readonly string[] Codes = { "S", "M", "A", "?" };
        static readonly string[] Tracks = { "", "AREA", "POINT", "INR" };
        static readonly string[] Sensors = { "WHOT", "BHOT", "TV" };
        static readonly string[] SeekerModes = { "PRE", "VIS", "BORE" };
        static readonly string[] TfrModes = { "OFF", "NORM", "LPI", "STBY", "WX" };
        static readonly float[] TfrMarks = { 1f, 2f, 4f, 6f, 10f };
        static readonly string[] TestNames = { "F16C", "OFP", "WO", "PA", "US" };
        static readonly string[] TestVersions = { "", "0020", "0040", "0050", "0060" };
        const string ALPHABET = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";

        // ---- the warning receiver ----

        /// <summary>Green words on the scope: whatever white line would run through them is blanked out first</summary>
        void ScopeText(float x, float y, string text, int size, float side = 0.5f, uint colour = GREEN)
        {
            if (!outside)
            {
                float wide = text.Length * size * 0.56f + 3f;
                Rect(x - wide * side, y - size * 0.47f, wide, size * 0.94f, BLACK);
            }
            Label(x, y, text, colour, size, side);
        }

        readonly List<float> across = new List<float>(16), down = new List<float>(16);

        /// <summary>Nose up, own aircraft in the middle, the more dangerous the closer in. x,y top left, side its width</summary>
        void Scope(FcState state, float x, float y, float side)
        {
            if (outside) Panel(x, y, "RWR", side); else Rect(x, y, side, side, BLACK);
            if (!FcThreats.On) return;
            float k = side / 192f, cx = x + side * 0.5f, cy = y + side * 0.5f, outer = 92f * k;
            uint grid = 0xFFAEB8AE;
            if (outside) { grid = GREEN; outer = 82f * k; cy += 7f * k; }
            Arc(cx, cy, outer * 0.56f, 0f, 360f, grid);
            Arc(cx, cy, outer * 0.18f, 0f, 360f, grid);
            for (int tick = 0; tick < 24; tick++)
            {
                float turn = Mathf.PI * 2f * tick / 24f;
                float inner = tick % 6 == 0 ? 0.18f : tick % 3 == 0 ? 0.76f : 0.84f;
                Line(cx + Mathf.Sin(turn) * outer * inner, cy - Mathf.Cos(turn) * outer * inner, cx + Mathf.Sin(turn) * outer, cy - Mathf.Cos(turn) * outer, grid, 1.5f * k);
            }
            for (int arm = 0; arm < 4; arm++)
            {
                float way = Mathf.PI * 0.5f * arm;
                Line(cx + Mathf.Sin(way) * outer * 0.08f, cy - Mathf.Cos(way) * outer * 0.08f, cx + Mathf.Sin(way) * outer * 0.18f, cy - Mathf.Cos(way) * outer * 0.18f, GREEN, 2.5f * k);
            }
            int large = Mathf.RoundToInt(21f * k);
            float now = FcWorld.Now;
            if (av != null && av.rwrTest) { SelfTestPicture(cx, cy, outer, k, now - av.rwrTestStart); return; }
            bool priority = av != null && av.rwrPriority;
            if (priority) ScopeText(x + 14f * k, y + side - 12f * k, "P", large);
            bool blink = now % 0.4f < 0.25f;
            int most = priority ? 5 : 16, shown = 0, diamond = -1;
            bool unnamed = av != null && av.rwrUnknown;
            int total = Mathf.Min(FcThreats.Shown(unnamed), most);
            if (total > 0 && av != null && now < av.handoffTill) diamond = av.handoff % total;
            else if (total > 0) diamond = 0;
            bool apart = av != null && now < av.separateTill;
            across.Clear(); down.Clear();
            for (int level = FcThreat.MISSILE; level >= FcThreat.SEARCH; level--)
            {
                foreach (FcThreat threat in FcThreats.Threats)
                {
                    if (threat.level != level || shown >= most || !unnamed && threat.symbol == "U") continue;
                    shown++;
                    Vector3 to = threat.position - state.position;
                    float bearing = Mathf.Atan2(Vector3.Dot(to, state.right), Vector3.Dot(to, state.forward));
                    float radius = level != FcThreat.SEARCH ? outer * 0.42f : outer * 0.74f;
                    float px = cx + Mathf.Sin(bearing) * radius, py = cy - Mathf.Cos(bearing) * radius;
                    for (int turned = 1; apart && turned <= 20 && Crowded(px, py, 26f * k); turned++)
                    {
                        px = cx + Mathf.Sin(bearing + turned * 0.32f) * radius;
                        py = cy - Mathf.Cos(bearing + turned * 0.32f) * radius;
                    }
                    across.Add(px); down.Add(py);
                    const uint hue = GREEN;
                    if (level == FcThreat.MISSILE && blink) Arc(px, py, 18f * k, 0f, 360f, hue);
                    bool airborne = threat.symbol.Length > 0 && threat.symbol[0] == '^';
                    string mark = airborne ? Marks(threat.symbol) : threat.symbol;
                    ScopeText(px, py, mark, large, 0.5f, hue);
                    if (airborne)
                    {
                        Line(px - 6f * k, py - 9f * k, px, py - 14f * k, hue, 2f * k);
                        Line(px, py - 14f * k, px + 6f * k, py - 9f * k, hue, 2f * k);
                    }
                    if (shown - 1 == diamond) Diamond(px, py, (mark.Length > 1 ? 23f : 17f) * k, hue, 2f * k);
                }
            }
        }

        static readonly Dictionary<string, string> Unhatted = new Dictionary<string, string>();
        static string Marks(string symbol)
        {
            if (!Unhatted.TryGetValue(symbol, out string mark)) Unhatted[symbol] = mark = symbol.Substring(1);
            return mark;
        }

        bool Crowded(float px, float py, float near)
        {
            for (int i = 0; i < across.Count; i++)
                if (Mathf.Abs(across[i] - px) < near && Mathf.Abs(down[i] - py) < near) return true;
            return false;
        }

        /// <summary>The receiver's self test: its word, its versions, the figures and the letters, then the symbols</summary>
        void SelfTestPicture(float cx, float cy, float outer, float k, float since)
        {
            int size = Mathf.RoundToInt(17f * k);
            if (since < 2f)
            {
                ScopeText(cx, cy - 10f * k, "RWR", size);
                ScopeText(cx, cy + 10f * k, "SYSTEM GO", size);
                return;
            }
            if (since < 4f)
            {
                int small = Mathf.RoundToInt(15f * k);
                for (int i = 0; i < 5; i++)
                {
                    float row = cy + (i * 17 - 43) * k;
                    ScopeText(cx - 36f * k, row, TestNames[i], small, 0f);
                    if (TestVersions[i] != "") ScopeText(cx + 40f * k, row, TestVersions[i], small, 1f);
                }
                ScopeText(cx - 36f * k, cy + 42f * k, "TEST", small, 0f);
                ScopeText(cx + 12f * k, cy + 42f * k, "OK", small, 0f);
                return;
            }
            if (since < 8.6f)
            {
                bool large = since >= 6.6f;
                int figure = Mathf.RoundToInt((large ? 19f : 14f) * k), letter = Mathf.RoundToInt((large ? 17f : 13f) * k);
                for (int n = 0; n < 10 && n <= (since - 4f) / 0.1f; n++)
                {
                    float a = n * 36f * Mathf.Deg2Rad;
                    ScopeText(cx + Mathf.Cos(a) * outer * 0.47f, cy - Mathf.Sin(a) * outer * 0.47f, Digits[n], figure);
                }
                for (int m = 0; since >= 5f && m < 26 && m <= (since - 5f) / 0.06f; m++)
                {
                    float b = (135f + m * 360f / 26f) * Mathf.Deg2Rad;
                    Glyph(cx + Mathf.Cos(b) * outer * 0.79f, cy - Mathf.Sin(b) * outer * 0.79f, ALPHABET[m], GREEN, letter);
                }
                return;
            }
            if (since < 8.8f) return;
            if (since >= 10.8f) k *= 1.4f;
            float wide = 2.5f * k;
            float px = cx + outer * 0.18f, py = cy - outer * 0.66f;
            Frame(px - 12f * k, py - 12f * k, 24f * k, 24f * k, GREEN);
            Diamond(cx - outer * 0.52f, cy + outer * 0.38f, 22f * k, GREEN, wide);
            Arc(cx + outer * 0.22f, cy + outer * 0.66f, 15f * k, 0f, 360f, GREEN);
            px = cx - outer * 0.56f; py = cy - outer * 0.38f;
            Arc(px, py - 5f * k, 9f * k, 0f, 180f, GREEN);
            Line(px, py - 5f * k, px + 7f * k, py - 13f * k, GREEN, wide);
            Line(px, py + 4f * k, px, py + 13f * k, GREEN, wide);
            Line(px - 8f * k, py + 13f * k, px + 8f * k, py + 13f * k, GREEN, wide);
            px = cx + outer * 0.88f;
            Line(px - 7f * k, cy + 3f * k, px, cy - 5f * k, GREEN, wide);
            Line(px, cy - 5f * k, px + 7f * k, cy + 3f * k, GREEN, wide);
        }

        /// <summary>The buttons beside the scope: each says in its own face what it is doing</summary>
        void RwrKeys(bool battery, bool test)
        {
            bool on = battery && FcThreats.On && av != null;
            float now = FcWorld.Now;
            bool launched = false;
            if (on) foreach (FcThreat threat in FcThreats.Threats) if (threat.level == FcThreat.MISSILE) { launched = true; break; }
            bool waiting = on && !av.rwrUnknown && FcThreats.Shown(true) > FcThreats.Shown(false);
            bool unknown = waiting && now % 0.6f < 0.35f;
            bool flash = launched && (FcThreats.LaunchSeen || now % 0.4f < 0.25f);
            bool lamps = test || on && av.rwrTest;
            bool handoff = lamps || on && now < av.handoffTill;
            Cell(0f, 832f, 1f); KeyFace("HANDOFF", "H", handoff, handoff, GREEN);
            Cell(64f, 832f, 1f); KeyFace("MISSILE", "LAUNCH", lamps || flash, lamps || flash, 0xFFFF4020);
            Cell(128f, 832f, 1f); KeyFace("PRIORITY", "OPEN", lamps || on && av.rwrPriority, lamps || on && !av.rwrPriority, GREEN);
            bool u = lamps || unknown || on && av.rwrUnknown;
            Cell(192f, 832f, 1f); KeyFace("UNKNOWN", "U", u, u, GREEN);
            bool t = lamps || on && av.rwrTest;
            Cell(256f, 832f, 1f); KeyFace("SYS TEST", "ON", t, t, GREEN);
            bool sep = lamps || on && now < av.separateTill;
            Cell(320f, 832f, 1f); KeyFace("TGT SEP", "ON", sep, sep, GREEN);
            Cell(384f, 832f, 1f); LampHalf(0f, 0f, 64f, 64f, "TF FAIL", test, 0xFFFF5020, 13);
            Cell(448f, 832f, 1f); LampHalf(0f, 0f, 64f, 64f, "", test, AMBER, 13);
            Cell(832f, 768f, 1f); LampHalf(0f, 0f, 64f, 48f, "ECM", test || battery && av != null && av.ecmEnable, GREEN, 13);
        }

        void KeyFace(string upper, string lower, bool upperLit, bool lowerLit, uint colour)
        {
            LampHalf(0f, 0f, 64f, 24f, upper, upperLit, colour, 11);
            LampHalf(0f, 24f, 64f, 24f, lower, lowerLit, colour, 11);
        }

        // ---- ENG and TEST ----

        void Engine(float x, float y, FcState state, FcInputs inputs, AircraftData data)
        {
            Panel(x, y, "ENG");
            float cx = x + 90f, cy = y + 108f, radius = 60f;
            Arc(cx, cy, radius, 135f, 405f, GREEN);
            for (int tick = 0; tick <= 11; tick++)
            {
                float a = (135f + tick * 270f / 11f) * Mathf.Deg2Rad;
                Line(cx + Mathf.Cos(a) * (radius - 7f), cy + Mathf.Sin(a) * (radius - 7f), cx + Mathf.Cos(a) * radius, cy + Mathf.Sin(a) * radius, GREEN, 2f);
            }
            float needle = (135f + Mathf.Clamp01(state.rpm / 1.1f) * 270f) * Mathf.Deg2Rad;
            Line(cx, cy, cx + Mathf.Cos(needle) * (radius - 10f), cy + Mathf.Sin(needle) * (radius - 10f), WHITE, 3f);
            Label(cx, cy + 32f, N(Mathf.RoundToInt(state.rpm * 100f)), WHITE, 22);
            Label(cx, cy + 56f, "RPM %", DIM, 14);
            float barX = x + 200f, barTop = y + 48f, barHigh = 130f;
            Frame(barX, barTop, 26f, barHigh, GREEN);
            float throttle = Mathf.Clamp01(inputs != null ? inputs.throttle : 0f);
            Rect(barX + 3f, barTop + barHigh * (1f - throttle), 20f, barHigh * throttle, state.afterburner > 0.05f ? AMBER : GREEN);
            if (data.engine.thrustAfterburner > 0f)
            {
                float detent = barTop + barHigh * (1f - data.engine.afterburnerDetent);
                Line(barX - 6f, detent, barX + 32f, detent, WHITE, 2f);
            }
            Label(barX + 13f, barTop + barHigh + 12f, "THR", DIM, 14);
            Label(barX + 52f, barTop + barHigh * (1f - throttle), N(Mathf.RoundToInt(throttle * 100f)), WHITE, 15);
            string engine = state.engine == EngineState.Starting ? "START" : state.engine == EngineState.Running ? "RUN" : "OFF";
            if (state.afterburner > 0.05f) engine = "A/B " + N(Mathf.RoundToInt(state.afterburner * 100f));
            Label(x + 14f, y + 198f, engine, GREEN, 17, 0f);
            Label(x + SIZE - 14f, y + 198f, "THRUST " + N(Mathf.RoundToInt(state.thrust / 1000f)) + " kN", GREEN, 17, 1f);
            Label(x + 14f, y + 228f, "FUEL", DIM, 15, 0f);
            Label(x + SIZE - 14f, y + 228f, Mathf.RoundToInt(state.fuel) + " kg", WHITE, 19, 1f);
            float share = Mathf.Clamp01(state.fuel / Mathf.Max(1f, data.mass.fuelCapacity));
            Frame(x + 14f, y + 246f, SIZE - 28f, 16f, GREEN);
            Rect(x + 17f, y + 249f, (SIZE - 34f) * share, 10f, GREEN);
        }

        void Systems(float x, float y, FcState state, FcInputs inputs)
        {
            Panel(x, y, "SYS");
            uint gear = state.gear > 0.99f ? GREEN : state.gear > 0.01f ? RED : DIM;
            Lamp(x + 110f, y + 40f, 60f, 30f, "NOSE", gear);
            Lamp(x + 45f, y + 80f, 60f, 30f, "LEFT", gear);
            Lamp(x + 175f, y + 80f, 60f, 30f, "RIGHT", gear);
            Label(x + SIZE * 0.5f, y + 96f, "GEAR", WHITE, 15);
            int flapSet = inputs != null ? inputs.flaps : 0;
            Label(x + 14f, y + 136f, "FLAPS", DIM, 15, 0f);
            Frame(x + 80f, y + 128f, 120f, 16f, GREEN);
            Rect(x + 83f, y + 131f, 114f * Mathf.Clamp01(state.flaps), 10f, GREEN);
            Label(x + SIZE - 14f, y + 136f, flapSet == 1 ? "HALF" : flapSet == 2 ? "FULL" : "UP", WHITE, 15, 1f);
            Light(x + 14f, y + 166f, "SPD BRK", inputs != null && inputs.airbrake, AMBER);
            Light(x + 146f, y + 166f, "PARK BRK", inputs != null && inputs.parkingBrake, AMBER);
            Light(x + 14f, y + 202f, "BRAKE", inputs != null && inputs.brake > 0.1f, AMBER);
            Light(x + 146f, y + 202f, "WOW", state.onGround, GREEN);
            Light(x + 14f, y + 238f, "ENG", state.engine == EngineState.Running, GREEN);
            Light(x + 146f, y + 238f, "DESTROYED", state.crashed, RED);
        }

        void Light(float x, float y, string name, bool on, uint colour) => Lamp(x, y, 120f, 28f, name, on ? colour : DIM);

        void Lamp(float x, float y, float w, float h, string name, uint colour)
        {
            if (colour != DIM) Rect(x, y, w, h, colour);
            Frame(x, y, w, h, colour);
            Label(x + w * 0.5f, y + h * 0.5f, name, colour == DIM ? DIM : BACK, 14);
        }

        // ---- HSD ----

        /// <summary>Compass rose with the heading up, the route, the steerpoint and the radar's tracks</summary>
        void Navigation(float x, float y, FcState state, Vector3 origin)
        {
            Rect(x, y, SIZE, SIZE, BACK);
            float cx = x + SIZE * 0.5f, cy = y + SIZE * 0.68f, radius = SIZE * 0.6f;
            if (pages.hsdCentred) { cy = y + SIZE * 0.5f; radius = SIZE * 0.46f; }
            float heading = FcMath.Heading(state.forward);
            int range = HsdRange();
            ArcClipped(cx, cy, radius, x, y);
            for (int i = 0; i < 12; i++)
            {
                float a = (i * 30 - heading) * Mathf.Deg2Rad;
                float ox = cx + Mathf.Sin(a) * radius, oy = cy - Mathf.Cos(a) * radius;
                if (ox < x || ox > x + SIZE || oy < y || oy > y + SIZE) continue;
                Line(ox, oy, cx + Mathf.Sin(a) * (radius - 8f), cy - Mathf.Cos(a) * (radius - 8f), WHITE, 2f);
                if (i == 0) Label(cx + Mathf.Sin(a) * (radius - 18f), cy - Mathf.Cos(a) * (radius - 18f), "N", WHITE, 13);
            }
            if (fc != null && pages.hsdFcr && fc.radar.radiating && fc.radar.IsAirMode())
            {
                float half = fc.radar.Azimuth() * Mathf.Deg2Rad, reach = Mathf.Min(fc.radar.ScaleMiles() / range, 1.3f) * radius;
                float centre = fc.radar.ScanCentre() * Mathf.Deg2Rad;
                Line(cx, cy, cx + Mathf.Sin(centre - half) * reach, cy - Mathf.Cos(centre - half) * reach, DIM, 1f);
                Line(cx, cy, cx + Mathf.Sin(centre + half) * reach, cy - Mathf.Cos(centre + half) * reach, DIM, 1f);
            }
            if (av != null) HsdOverlays(cx, cy, radius, range, heading, origin);
            int number = 1;
            Vector3 point = home;
            if (av != null) { point = av.Point() - av.insError; number = av.point; }
            Vector3 way = point - origin;
            way.y = 0f;
            float miles = way.magnitude / MILE;
            float bearing = way.sqrMagnitude > 1f ? FcMath.Heading(way) : 0f;
            float turned = (bearing - heading) * Mathf.Deg2Rad, far = miles / range * radius;
            float hx = cx + Mathf.Sin(turned) * far, hy = cy - Mathf.Cos(turned) * far;
            if (hx > x && hx < x + SIZE && hy > y && hy < y + SIZE)
            {
                Rect(hx - 4f, hy - 4f, 8f, 8f, WHITE);
                Arc(hx, hy, 7f, 0f, 360f, WHITE);
            }
            if (fc != null && pages.hsdFcr)
            {
                float now = FcWorld.Now;
                foreach (FcTrack track in fc.radar.tracks)
                {
                    Vector3 at = track.At(now) - origin;
                    at.y = 0f;
                    float t = at.sqrMagnitude > 1f ? (FcMath.Heading(at) - heading) * Mathf.Deg2Rad : 0f;
                    float d = at.magnitude / MILE / range * radius;
                    float tx = cx + Mathf.Sin(t) * d, ty = cy - Mathf.Cos(t) * d;
                    if (tx < x + 4f || tx > x + SIZE - 4f || ty < y + 4f || ty > y + SIZE - 4f) continue;
                    Rect(tx - 3f, ty - 3f, 6f, 6f, track.id == fc.radar.bug ? YELLOW : WHITE);
                }
            }
            Line(cx, cy - 10f, cx, cy + 9f, CYAN, 3f);
            Line(cx - 10f, cy - 2f, cx + 10f, cy - 2f, CYAN, 3f);
            Line(cx - 5f, cy + 8f, cx + 5f, cy + 8f, CYAN, 3f);
            int toward = Mathf.RoundToInt(bearing) % 360;
            Label(x + SIZE - 6f, y + SIZE - 10f, N(number) + "  " + toward.ToString("000") + " / " + miles.ToString("F1"), WHITE, 13, 1f);
        }

        int HsdRange() => pages.hsdCoupled && fc != null ? Mathf.Max(5, Mathf.RoundToInt(fc.radar.ScaleMiles())) : pages.hsdMiles;

        /// <summary>A circle, but only the pieces inside the format</summary>
        void ArcClipped(float cx, float cy, float radius, float x, float y)
        {
            for (int i = 0; i < 72; i++)
            {
                float a = i * 5 * Mathf.Deg2Rad, b = (i + 1) * 5 * Mathf.Deg2Rad;
                float ax = cx + Mathf.Sin(a) * radius, ay = cy - Mathf.Cos(a) * radius, bx = cx + Mathf.Sin(b) * radius, by = cy - Mathf.Cos(b) * radius;
                if (ax < x || ax > x + SIZE || ay < y || ay > y + SIZE || bx < x || bx > x + SIZE || by < y || by > y + SIZE) continue;
                Line(ax, ay, bx, by, WHITE, 1f);
            }
        }

        readonly float[] routeX = new float[FcAvionics.POINTS], routeY = new float[FcAvionics.POINTS];

        /// <summary>What HSD CNTL turns on: range rings, the route through the steerpoints and the bullseye (steerpoint 1)</summary>
        void HsdOverlays(float cx, float cy, float side, int range, float heading, Vector3 origin)
        {
            if (pages.hsdRings)
            {
                Arc(cx, cy, side * 0.5f, 0f, 360f, DIM);
                Arc(cx, cy, side, 0f, 360f, DIM);
            }
            for (int i = 1; i < FcAvionics.POINTS; i++)
            {
                Vector3 way = av.points[i] - av.insError - origin;
                way.y = 0f;
                float turned = way.sqrMagnitude > 1f ? (FcMath.Heading(way) - heading) * Mathf.Deg2Rad : 0f;
                float far = way.magnitude / MILE / range * side;
                routeX[i] = cx + Mathf.Sin(turned) * far;
                routeY[i] = cy - Mathf.Cos(turned) * far;
            }
            if (pages.hsdRoute)
                for (int k = 2; k < FcAvionics.FIRST_MARK; k++)
                {
                    if (!av.pointSet[k] || !av.pointSet[k - 1]) continue;
                    if (Mathf.Abs(routeX[k] - cx) > side * 1.3f || Mathf.Abs(routeY[k] - cy) > side * 1.3f) continue;
                    Line(routeX[k - 1], routeY[k - 1], routeX[k], routeY[k], WHITE, 1f);
                }
            if (pages.hsdBull && av.pointSet[1] && Mathf.Abs(routeX[1] - cx) < side && Mathf.Abs(routeY[1] - cy) < side)
            {
                Arc(routeX[1], routeY[1], 6f, 0f, 360f, CYAN);
                Arc(routeX[1], routeY[1], 11f, 0f, 360f, CYAN);
            }
        }

        // ---- FCR ----

        /// <summary>The fire control radar. Air: range upward over azimuth across. Ground: the plan from above, own nose up</summary>
        void Radar(float x, float y, FcState state, FcFireControl weapons, float sea)
        {
            FcRadar radar = weapons.radar;
            Rect(x, y, RADAR_SIZE, RADAR_SIZE, BACK);
            Edge(x, y, RADAR_SIZE);
            float left = x + 34f, top = y + 40f, side = RADAR_SIZE - 68f, bottom = top + side, cx = left + side * 0.5f;
            if (radar.mode == RadarMode.AGR) { Label(cx, top + side * 0.5f, "AGR", GREEN, 18); return; }
            if (!radar.radiating)
            {
                for (int still = 1; still <= 3; still++)
                    Line(x + RADAR_SIZE - 30f, bottom - side * still / 4f, x + RADAR_SIZE - 18f, bottom - side * still / 4f, GREEN, 2f);
                Line(cx, bottom + 10f, cx, bottom + 22f, GREEN, 3f);
                Line(cx - 6f, bottom + 10f, cx + 6f, bottom + 10f, GREEN, 3f);
                Label(cx, top + 18f, "STBY", GREEN, 16);
                return;
            }
            if (radar.IsCombatMode() && radar.bug == 0) Label(cx, bottom - 20f, "SEARCH", DIM, 14);
            if (radar.single) Label(x + 140f, y + 14f, "STT", WHITE, 16);
            else if (radar.bug != 0 && radar.mode == RadarMode.RWS) Label(x + 140f, y + 14f, "SAM", WHITE, 16);
            if (radar.mode == RadarMode.SAR) { SarPicture(left, top, side, state, weapons); return; }
            float scale = radar.ScaleMiles();
            bool velocity = radar.IsVelocityPicture();
            if (av != null && av.pointSet[1] && !velocity)
            {
                float ca = radar.cursorAzimuth * Mathf.Deg2Rad, cr = radar.cursorRange * scale * MILE;
                Vector3 level = FcRadar.Level(state), aside = new Vector3(level.z, 0f, -level.x);
                Vector3 cursorAt = state.position + (level * Mathf.Cos(ca) + aside * Mathf.Sin(ca)) * cr;
                Vector3 fromBull = cursorAt - (av.points[1] - av.insError);
                fromBull.y = 0f;
                int bullBearing = Mathf.RoundToInt(FcMath.Heading(fromBull)) % 360;
                Label(x + 8f, y + RADAR_SIZE - 12f, bullBearing.ToString("000") + " " + Mathf.RoundToInt(fromBull.magnitude / MILE).ToString("000"), CYAN, 14, 0f);
            }
            bool plan = !radar.IsAirMode();
            float now = FcWorld.Now, px, py;
            if (plan)
            {
                GroundPicture(cx, bottom, side, radar);
                for (int ring = 1; ring <= 3; ring++)
                {
                    float around = side * ring / 4f, open = Mathf.Asin(Mathf.Min(0.866f, side * 0.5f / around)) * Mathf.Rad2Deg;
                    Arc(cx, bottom, around, 270f - open, 270f + open, DIM);
                }
                float edge = side * 0.5f / 0.866f;
                Line(cx, bottom, cx - edge * 0.866f, bottom - edge * 0.5f, DIM, 1f);
                Line(cx, bottom, cx + edge * 0.866f, bottom - edge * 0.5f, DIM, 1f);
            }
            else
            {
                for (int mark = 1; mark <= 3; mark++)
                    Line(x + RADAR_SIZE - 30f, bottom - side * mark / 4f, x + RADAR_SIZE - 18f, bottom - side * mark / 4f, GREEN, 2f);
                if (radar.Azimuth() < 60 && !radar.IsCombatMode())
                {
                    float centre = radar.ScanCentre();
                    float from = cx + (centre - radar.Azimuth()) / 120f * side, to = cx + (centre + radar.Azimuth()) / 120f * side;
                    Line(from, top, from, bottom, DIM, 2f);
                    Line(to, top, to, bottom, DIM, 2f);
                }
                float bank = Mathf.Atan2(-state.right.y, state.up.y);
                float pitch = Mathf.Asin(Mathf.Clamp(state.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                float hy = top + side * 0.5f + Mathf.Clamp(pitch, -60f, 60f) / 60f * side * 0.4f;
                float ax = Mathf.Cos(bank), ay = -Mathf.Sin(bank);
                Line(cx - ax * 80f, hy - ay * 80f, cx - ax * 20f, hy - ay * 20f, CYAN, 1f);
                Line(cx + ax * 20f, hy + ay * 20f, cx + ax * 80f, hy + ay * 80f, CYAN, 1f);
            }
            float azimuthAt = cx + Mathf.Clamp(radar.antennaAzimuth, -60f, 60f) / 120f * side;
            Line(azimuthAt, bottom + 10f, azimuthAt, bottom + 22f, WHITE, 3f);
            Line(azimuthAt - 6f, bottom + 10f, azimuthAt + 6f, bottom + 10f, WHITE, 3f);
            float elevationAt = top + side * 0.5f - Mathf.Clamp(radar.antennaElevation, -60f, 60f) / 120f * side;
            Line(x + 20f, elevationAt, x + 30f, elevationAt, WHITE, 3f);
            Line(x + 30f, elevationAt - 6f, x + 30f, elevationAt + 6f, WHITE, 3f);
            Vector3 ahead = FcRadar.Level(state), across = new Vector3(ahead.z, 0f, -ahead.x);
            foreach (FcTrack track in radar.tracks)
            {
                bool tracked = radar.mode == RadarMode.TWS && track.hits >= 2, bugged = track.id == radar.bug;
                Vector3 at = tracked || bugged ? track.At(now) : track.position;
                if (velocity)
                {
                    FcRadar.Angles(state, at - state.position, false, out float az, out _);
                    float closing = radar.Closure(track) * KNOTS / 1200f;
                    if (Mathf.Abs(az) > 60f || closing < 0f || closing > 1f) continue;
                    px = cx + az / 120f * side;
                    py = bottom - closing * side;
                }
                else if (!RadarPoint(state, at - state.position, scale, plan, left, bottom, side, out px, out py)) continue;
                uint colour = tracked || bugged ? YELLOW : WHITE;
                Rect(px - 4f, py - 4f, 8f, 8f, colour);
                if (!plan && radar.mode == RadarMode.RWS && !bugged)
                {
                    if (Vector3.Dot(track.velocity, state.position - at) > 0f) Line(px, py + 4f, px, py + 13f, colour, 2f);
                    else Line(px, py - 4f, px, py - 13f, colour, 2f);
                }
                if (tracked || bugged)
                {
                    float vx = Vector3.Dot(track.velocity, across), vy = Vector3.Dot(track.velocity, ahead);
                    float speed = Mathf.Sqrt(vx * vx + vy * vy);
                    if (speed > 3f) Line(px, py, px + vx / speed * 18f, py - vy / speed * 18f, colour, 2f);
                    if (!plan)
                    {
                        float under = 16f;
                        foreach (FcFlyout flyout in weapons.flyouts) if (flyout.target == track.id && flyout.ended == 0f) under = 28f;
                        Label(px, py + under, Mathf.RoundToInt((at.y - sea) * FEET / 1000f).ToString("00"), colour, 12);
                    }
                }
                if (bugged)
                {
                    uint identity = (track.flags & FcTarget.FRIEND) != 0 ? GREEN : (track.flags & FcTarget.HOSTILE) != 0 ? RED : CYAN;
                    Arc(px, py, 11f, 0f, 360f, identity);
                }
            }
            MissilesOnTargets(state, weapons, scale, plan, left, bottom, side);
            FcTrack bug = radar.Bugged();
            if (bug != null)
            {
                Vector3 sight = (bug.At(now) - state.position).normalized;
                int course = Mathf.RoundToInt(FcMath.Heading(bug.velocity)) % 360;
                int knots = Mathf.RoundToInt(bug.velocity.magnitude * KNOTS);
                int closure = Mathf.RoundToInt(Vector3.Dot(state.velocity - bug.velocity, sight) * KNOTS);
                Vector3 tail = -bug.velocity.normalized, toUs = -sight;
                int aspect = Mathf.RoundToInt(Mathf.Acos(Mathf.Clamp(Vector3.Dot(tail, toUs), -1f, 1f)) * Mathf.Rad2Deg / 10f);
                string hand = Vector3.Cross(bug.velocity, toUs).y > 0f ? "R" : "L";
                Label(x + 180f, y + 14f, N(aspect) + hand, WHITE, 14, 0f);
                Label(x + 226f, y + 14f, course.ToString("000"), WHITE, 14, 0f);
                Label(x + 270f, y + 14f, N(knots) + "K", WHITE, 14, 0f);
                Label(x + RADAR_SIZE - 8f, y + 14f, N(closure), WHITE, 14, 1f);
            }
            if (!radar.single)
            {
                float ux = cx + radar.cursorAzimuth / 120f * side, uy = bottom - radar.cursorRange * side;
                if (plan)
                {
                    float a = radar.cursorAzimuth * Mathf.Deg2Rad;
                    ux = cx + Mathf.Clamp(Mathf.Sin(a) * radar.cursorRange, -0.5f, 0.5f) * side;
                    uy = bottom - Mathf.Cos(a) * radar.cursorRange * side;
                }
                Line(ux - 7f, uy - 9f, ux - 7f, uy + 9f, WHITE, 2f);
                Line(ux + 7f, uy - 9f, ux + 7f, uy + 9f, WHITE, 2f);
                if (!plan && !radar.IsCombatMode() && !velocity)
                {
                    radar.CursorCoverage(sea, out float low, out float high);
                    Label(ux + 22f, uy - 8f, N(Mathf.RoundToInt(high / 1000f)), CYAN, 13);
                    Label(ux + 22f, uy + 8f, N(Mathf.RoundToInt(low / 1000f)), WHITE, 13);
                }
            }
            if (plan && weapons.designated && RadarPoint(state, weapons.target - state.position, scale, plan, left, bottom, side, out px, out py))
            {
                Line(px - 8f, py, px + 8f, py, CYAN, 2f);
                Line(px, py - 8f, px, py + 8f, CYAN, 2f);
            }
            if (!plan && bug != null && weapons.rangeMax > 0f && !velocity)
            {
                float full = scale * MILE, zone = x + RADAR_SIZE - 12f;
                float yMax = bottom - Mathf.Clamp01(weapons.rangeMax / full) * side;
                float yEscape = bottom - Mathf.Clamp01(weapons.rangeEscape / full) * side;
                float yMin = bottom - Mathf.Clamp01(weapons.rangeMin / full) * side;
                Line(zone, yMin, zone, yMax, GREEN, 2f);
                Line(zone - 5f, yEscape, zone, yEscape, GREEN, 2f);
                Line(zone - 5f, yMin, zone - 5f, yEscape, GREEN, 2f);
                float at = bottom - Mathf.Clamp01(Vector3.Distance(bug.At(now), state.position) / full) * side;
                Line(zone - 14f, at, zone - 6f, at, WHITE, 3f);
            }
        }

        /// <summary>A tail on every target a missile is on its way to; a cross over it in the last eight seconds and after it is over</summary>
        void MissilesOnTargets(FcState state, FcFireControl weapons, float scale, bool plan, float left, float bottom, float side)
        {
            if (plan || weapons.radar.IsVelocityPicture()) return;
            float now = FcWorld.Now;
            bool blink = now % 0.5f < 0.25f;
            foreach (FcFlyout flyout in weapons.flyouts)
            {
                FcTrack track = weapons.radar.Find(flyout.target);
                if (track == null || !RadarPoint(state, track.At(now) - state.position, scale, plan, left, bottom, side, out float px, out float py)) continue;
                bool over = flyout.ended != 0f;
                if (!over && (flyout.toActive > 0f || blink)) Rect(px - 3f, py + 6f, 6f, 14f, WHITE);
                bool last = !over && flyout.toImpact >= 0f && flyout.toImpact <= 8f;
                if (last || over && blink)
                {
                    Line(px - 10f, py - 10f, px + 10f, py + 10f, RED, 3f);
                    Line(px - 10f, py + 10f, px + 10f, py - 10f, RED, 3f);
                }
            }
        }

        /// <summary>The ground map under the sweep</summary>
        void GroundPicture(float cx, float bottom, float side, FcRadar radar)
        {
            float strength = radar.mode != RadarMode.GM ? 0.4f : 1f, step = side / FcGroundMap.RANGES, half = side * 0.5f;
            for (int column = 0; column < FcGroundMap.COLUMNS; column++)
            {
                float a = (column * 3 - 60) * Mathf.Deg2Rad, b = (column * 3 - 57) * Mathf.Deg2Rad;
                float sa = Mathf.Sin(a), ca = Mathf.Cos(a), sb = Mathf.Sin(b), cb = Mathf.Cos(b);
                for (int ring = 0; ring < FcGroundMap.RANGES; ring++)
                {
                    int level = Mathf.RoundToInt(radar.map.cells[column * FcGroundMap.RANGES + ring] * strength * 8f);
                    if (level <= 0) continue;
                    float near = ring * step, far = near + step;
                    if (sa * near > half && sb * near > half || sa * near < -half && sb * near < -half) continue;
                    Shape(Phosphor(level),
                        cx + Mathf.Clamp(sa * near, -half, half), bottom - ca * near,
                        cx + Mathf.Clamp(sa * far, -half, half), bottom - ca * far,
                        cx + Mathf.Clamp(sb * far, -half, half), bottom - cb * far,
                        cx + Mathf.Clamp(sb * near, -half, half), bottom - cb * near);
                }
            }
        }

        /// <summary>level 1..8</summary>
        static uint Phosphor(int level)
        {
            uint glow = (uint)Mathf.Clamp(level * 26, 0, 208);
            return 0xFF000000 | glow / 4 << 16 | glow << 8 | glow / 4;
        }

        /// <summary>The synthetic aperture image, away from the aircraft upward</summary>
        void SarPicture(float left, float top, float side, FcState state, FcFireControl weapons)
        {
            FcRadar radar = weapons.radar;
            Frame(left, top, side, side, DIM);
            if (!radar.image) return;
            FcSarPatch patch = radar.sar;
            const int cells = FcSarPatch.CELLS;
            float size = side / cells;
            for (int row = 0; row < patch.rows; row++)
            {
                // 最適化: 同じ明るさの続きは一つの矩形にまとめる
                float py = top + side - (row + 1) * size;
                int from = 0, level = Mathf.RoundToInt(patch.cells[row * cells] * 8f);
                for (int column = 1; column <= cells; column++)
                {
                    int next = column < cells ? Mathf.RoundToInt(patch.cells[row * cells + column] * 8f) : -1;
                    if (next == level) continue;
                    if (level > 0) Rect(left + from * size, py, (column - from) * size, size, Phosphor(level));
                    from = column;
                    level = next;
                }
            }
            float ux = left + (radar.patchX + 0.5f) * side, uy = top + (0.5f - radar.patchY) * side;
            Line(ux - 14f, uy, ux - 4f, uy, WHITE, 2f);
            Line(ux + 4f, uy, ux + 14f, uy, WHITE, 2f);
            Line(ux, uy - 14f, ux, uy - 4f, WHITE, 2f);
            Line(ux, uy + 4f, ux, uy + 14f, WHITE, 2f);
            Label(left + side * 0.5f, top + side + 14f, (Vector3.Distance(radar.PatchPoint(), state.position) / MILE).ToString("F1"), WHITE, 14);
            if (!weapons.designated) return;
            Vector3 way = weapons.target - patch.centre, aside = new Vector3(patch.ahead.z, 0f, -patch.ahead.x);
            float tx = Vector3.Dot(way, aside) / FcSarPatch.SIZE, ty = Vector3.Dot(way, patch.ahead) / FcSarPatch.SIZE;
            if (Mathf.Abs(tx) > 0.5f || Mathf.Abs(ty) > 0.5f) return;
            Arc(left + (tx + 0.5f) * side, top + (0.5f - ty) * side, 9f, 0f, 360f, CYAN);
        }

        /// <summary>False when outside the display</summary>
        static bool RadarPoint(FcState state, Vector3 way, float scale, bool plan, float left, float bottom, float side, out float px, out float py)
        {
            FcRadar.Angles(state, way, false, out float azimuth, out _);
            float share = way.magnitude / (scale * MILE);
            px = py = 0f;
            if (Mathf.Abs(azimuth) > 60f || share > 1f) return false;
            if (plan)
            {
                px = left + side * 0.5f + Mathf.Sin(azimuth * Mathf.Deg2Rad) * share * side;
                py = bottom - Mathf.Cos(azimuth * Mathf.Deg2Rad) * share * side;
                return Mathf.Abs(px - left - side * 0.5f) <= side * 0.5f;
            }
            px = left + side * 0.5f + azimuth / 120f * side;
            py = bottom - share * side;
            return true;
        }

        // ---- WPN, TGP, HAD ----

        /// <summary>The weapon page of the Maverick: what its seeker sees, from a camera of its own</summary>
        void MaverickPage(float x, float y, FcState state, FcFireControl weapons, Loadout loadout)
        {
            FcMaverickSight seeker = weapons.maverick;
            float left = x + 34f, top = y + 40f, side = RADAR_SIZE - 68f;
            Picture(video, left, top, side, state, seeker.SeekerEye(state), seeker.Direction(state), seeker.View());
            Surround(x, y, left, top, side);
            float cx = left + side * 0.5f, cy = top + side * 0.5f;
            Line(left + 20f, cy, cx - 24f, cy, GREEN, 2f);
            Line(cx + 24f, cy, left + side - 20f, cy, GREEN, 2f);
            Line(cx, top + 20f, cx, cy - 24f, GREEN, 2f);
            Line(cx, cy + 24f, cx, top + side - 20f, GREEN, 2f);
            if (seeker.locked)
                for (int a = -1; a <= 1; a += 2)
                    for (int d = -1; d <= 1; d += 2)
                    {
                        Line(cx + a * 20f, cy + d * 20f, cx + a * 8f, cy + d * 20f, WHITE, 3f);
                        Line(cx + a * 20f, cy + d * 20f, cx + a * 20f, cy + d * 8f, WHITE, 3f);
                    }
            Label(x + 8f, y + 14f, SeekerModes[(int)seeker.mode], GREEN, 16, 0f);
            WeaponData weapon = weapons.GroundData();
            string kind = weapon == null ? "" : weapon.Seeker == SeekerKind.Television ? "CCD" : weapon.Seeker == SeekerKind.Laser ? "LSR" : "IIR";
            Label(x + RADAR_SIZE * 0.5f, y + 14f, weapons.ground + " " + kind, WHITE, 16);
            Label(x + RADAR_SIZE - 8f, y + 14f, seeker.narrow ? "NARO" : "WIDE", GREEN, 16, 1f);
            Label(x + 8f, y + RADAR_SIZE - 14f, seeker.locked ? "LOCK" : seeker.cue, WHITE, 16, 0f);
            Label(x + RADAR_SIZE * 0.5f, y + RADAR_SIZE - 14f, (seeker.range / MILE).ToString("F1"), WHITE, 16);
            Label(x + RADAR_SIZE - 8f, y + RADAR_SIZE - 14f, Armed(weapons, loadout), AMBER, 16, 1f);
        }

        string Armed(FcFireControl weapons, Loadout loadout) =>
            (loadout != null && combat != null ? N(loadout.Count(combat, weapons.ground)) : "0") + (weapons.arm ? " ARM" : " SAFE");

        /// <summary>The background round a picture</summary>
        void Surround(float x, float y, float left, float top, float side)
        {
            Rect(x, y, RADAR_SIZE, top - y, BACK);
            Rect(x, top + side, RADAR_SIZE, y + RADAR_SIZE - top - side, BACK);
            Rect(x, top, left - x, side, BACK);
            Rect(left + side, top, x + RADAR_SIZE - left - side, side, BACK);
            Edge(x, y, RADAR_SIZE);
        }

        /// <summary>The targeting pod: its picture and the symbols of the pod page</summary>
        void PodPage(float x, float y, FcState state, FcFireControl weapons, float sea)
        {
            FcTargetPod pod = weapons.pod;
            float left = x + 34f, top = y + 40f, side = RADAR_SIZE - 68f, cx = left + side * 0.5f, cy = top + side * 0.5f, bottom = top + side;
            if (!pod.Active())
            {
                Rect(x, y, RADAR_SIZE, RADAR_SIZE, BACK);
                Edge(x, y, RADAR_SIZE);
                Label(x + 8f, y + 14f, "STBY", GREEN, 16, 0f);
                if (!pod.Ready())
                {
                    Label(cx, cy - 12f, "NOT TIMED OUT", WHITE, 18);
                    Label(cx, cy + 14f, N(Mathf.RoundToInt(pod.Warm() * 100f)) + " %", WHITE, 18);
                }
                return;
            }
            Vector3 eye = weapons.PodEye(), forward = pod.Direction(eye);
            Picture(video, left, top, side, state, eye, forward, pod.View());
            if (pod.Inset())
            {
                Picture(inset, left + side * 0.25f, top + side * 0.25f, side * 0.5f, state, eye, forward, pod.View() * 0.5f);
                Frame(left + side * 0.25f, top + side * 0.25f, side * 0.5f, side * 0.5f, GREEN);
            }
            Surround(x, y, left, top, side);
            Label(x + 8f, y + 14f, pod.air ? "A-A" : "A-G", GREEN, 16, 0f);
            Label(cx, y + 14f, Sensors[(int)pod.sensor], GREEN, 16);
            Label(x + RADAR_SIZE - 8f, y + 14f, pod.ViewName(), GREEN, 16, 1f);
            float now = FcWorld.Now;
            if (pod.lst) Label(x + 17f, y + 312f, "LSS", WHITE, 13);
            if (pod.snowplow) Label(x + 17f, y + 160f, "SP", WHITE, 14);
            if (pod.xr && (pod.Sharp() || now % 0.5f < 0.3f)) Label(x + RADAR_SIZE - 17f, cy, "XR", WHITE, 14);
            bool tracking = pod.track != PodTrack.SLAVE;
            float reach = tracking ? 40f : side * 0.46f;
            Line(cx - reach, cy, cx - 12f, cy, GREEN, 2f);
            Line(cx + 12f, cy, cx + reach, cy, GREEN, 2f);
            Line(cx, cy - reach, cx, cy - 12f, GREEN, 2f);
            Line(cx, cy + 12f, cx, cy + reach, GREEN, 2f);
            if (pod.track == PodTrack.POINT) Frame(cx - 18f, cy - 18f, 36f, 36f, WHITE);
            float right = Vector3.Dot(forward, state.right), up = Vector3.Dot(forward, state.up), ahead = Vector3.Dot(forward, state.forward);
            float off = Mathf.Min(1f, Mathf.Acos(Mathf.Clamp(-up, -1f, 1f)) * Mathf.Rad2Deg / 90f);
            float flat = Mathf.Max(0.001f, Mathf.Sqrt(right * right + ahead * ahead));
            Diamond(cx + right / flat * off * side * 0.44f, cy - ahead / flat * off * side * 0.44f, 6f, WHITE, 2f);
            Vector3 aside = Vector3.Cross(Vector3.up, forward);
            if (aside.sqrMagnitude > 0.001f)
            {
                aside.Normalize();
                Vector3 over = Vector3.Cross(forward, aside);
                float nx = aside.z, ny = over.z, qx = left + side - 36f, qy = bottom - 62f;
                Line(qx, qy, qx + nx * 24f, qy - ny * 24f, WHITE, 2f);
                Label(qx + nx * 33f, qy - ny * 33f, "N", WHITE, 13);
            }
            if (!pod.air)
            {
                var world = ISA.Core.WorldSpace.ToWorld(pod.point);
                Label(left + 6f, top + 12f, ((int)(world.x / 10.0) % 10000).ToString("0000") + " " + ((int)(world.z / 10.0) % 10000).ToString("0000"), WHITE, 14, 0f);
                Label(left + 6f, top + 30f, Mathf.RoundToInt((pod.point.y - sea) * FEET) + " FT", WHITE, 14, 0f);
            }
            int metres = Mathf.RoundToInt(2f * pod.range * Mathf.Tan(pod.View() * 0.5f * Mathf.Deg2Rad) * 24f / side);
            Label(cx, bottom - 12f, metres + " M", WHITE, 13);
            Label(left + side - 6f, top + 12f, pod.zoom.ToString("F1") + "X", WHITE, 14, 1f);
            if (pod.masked) Label(cx, top + 44f, "M", AMBER, 22);
            if (pod.lst) Label(cx, bottom - 32f, pod.spotFound ? "DETECT" : "SEARCH", WHITE, 14);
            Label(x + 8f, bottom + 14f, Tracks[(int)pod.track], WHITE, 16, 0f);
            string quality = weapons.lasing ? "L" : tracking ? "T" : "E";
            Label(cx, bottom + 14f, quality + " " + (pod.range / MILE).ToString("F1"), WHITE, 16);
            if (weapons.laserArm && (!weapons.lasing || now % 0.4f < 0.25f)) Label(x + RADAR_SIZE - 8f, bottom + 14f, "L", AMBER, 18, 1f);
        }

        /// <summary>The display of the HARM targeting system: the radars it hears, from above with the nose up</summary>
        void HadPage(float x, float y, FcState state, FcFireControl weapons)
        {
            FcHts hts = weapons.hts;
            Rect(x, y, RADAR_SIZE, RADAR_SIZE, BACK);
            Edge(x, y, RADAR_SIZE);
            Label(x + 8f, y + 14f, "HAD", GREEN, 16, 0f);
            if (!hts.Active()) { Label(x + RADAR_SIZE * 0.5f, y + RADAR_SIZE * 0.5f, "HTS OFF", DIM, 20); return; }
            if (!hts.Ready()) { Label(x + RADAR_SIZE * 0.5f, y + RADAR_SIZE * 0.5f, "HTS INIT", DIM, 20); return; }
            float cx = x + RADAR_SIZE * 0.5f, cy = y + RADAR_SIZE * 0.72f, reach = RADAR_SIZE * 0.56f;
            Arc(cx, cy, reach, -90f - FcHts.HALF_ANGLE, -90f + FcHts.HALF_ANGLE, DIM);
            Arc(cx, cy, reach * 0.5f, -90f - FcHts.HALF_ANGLE, -90f + FcHts.HALF_ANGLE, DIM);
            Line(cx, cy - 10f, cx, cy + 10f, CYAN, 2f);
            Line(cx - 10f, cy, cx + 10f, cy, CYAN, 2f);
            Label(x + 8f, y + 82f, N(hts.miles), GREEN, 15, 0f);
            float now = FcWorld.Now;
            foreach (FcTarget target in hts.heard)
            {
                Vector3 way = target.At(now) - state.position;
                FcRadar.Angles(state, way, false, out float azimuth, out _);
                float along = Mathf.Min(way.magnitude / (hts.miles * MILE), 1f) * reach;
                float px = cx + Mathf.Sin(azimuth * Mathf.Deg2Rad) * along, py = cy - Mathf.Cos(azimuth * Mathf.Deg2Rad) * along;
                string code = Codes[(target.flags / FcTarget.TYPE) % 4];
                Label(px, py, code, YELLOW, 18);
                if (target.id != hts.selected) continue;
                Frame(px - 11f, py - 11f, 22f, 22f, WHITE);
                Label(x + RADAR_SIZE * 0.5f, y + RADAR_SIZE - 14f, code + "  " + N(Mathf.RoundToInt(azimuth)) + "  " + (way.magnitude / MILE).ToString("F1"), WHITE, 16);
            }
            Label(x + RADAR_SIZE - 8f, y + 14f, N(hts.heard.Count), GREEN, 16, 1f);
            if (weapons.HadSoi()) Label(x + RADAR_SIZE * 0.5f, y + 14f, "SOI", WHITE, 16);
        }

        /// <summary>The weapon page of the HARM: the radars it hears, by bearing and distance</summary>
        void HarmPage(float x, float y, FcState state, FcFireControl weapons, Loadout loadout)
        {
            FcHarmSight harm = weapons.harm;
            float left = x + 34f, top = y + 40f, side = RADAR_SIZE - 68f, bottom = top + side, cx = left + side * 0.5f;
            Rect(x, y, RADAR_SIZE, RADAR_SIZE, BACK);
            Edge(x, y, RADAR_SIZE);
            Label(x + 8f, y + 14f, harm.mode == HarmMode.POS ? "POS" : "HAS", GREEN, 16, 0f);
            Label(x + RADAR_SIZE * 0.5f, y + 14f, weapons.ground, WHITE, 16);
            Label(x + RADAR_SIZE - 8f, y + RADAR_SIZE - 14f, Armed(weapons, loadout), AMBER, 16, 1f);
            float now = FcWorld.Now, farthest = 0f;
            foreach (FcTarget heard in harm.heard) farthest = Mathf.Max(farthest, Vector3.Distance(heard.At(now), state.position) / MILE);
            int miles = 20;
            while (miles < farthest && miles < 160) miles *= 2;
            Label(x + 8f, y + 82f, N(miles), GREEN, 15, 0f);
            Frame(left, top, side, side, DIM);
            Line(cx, top, cx, bottom, DIM, 1f);
            Line(left, top + side * 0.5f, left + side, top + side * 0.5f, DIM, 1f);
            foreach (FcTarget target in harm.heard)
            {
                Vector3 way = target.At(now) - state.position;
                FcRadar.Angles(state, way, false, out float azimuth, out _);
                float px = cx + Mathf.Clamp(azimuth / 120f, -0.5f, 0.5f) * side, py = bottom - Mathf.Clamp01(way.magnitude / (miles * MILE)) * side;
                Label(px, py, Codes[(target.flags / FcTarget.TYPE) % 4], YELLOW, 18);
                if (harm.mode == HarmMode.HAS && target.id == harm.selected) Frame(px - 11f, py - 11f, 22f, 22f, WHITE);
            }
            if (harm.mode == HarmMode.POS && weapons.designated)
            {
                FcRadar.Angles(state, weapons.target - state.position, false, out float bearing, out _);
                float ux = cx + Mathf.Clamp(bearing / 120f, -0.5f, 0.5f) * side, uy = bottom - Mathf.Clamp01(harm.range / (miles * MILE)) * side;
                Line(ux - 9f, uy, ux + 9f, uy, CYAN, 2f);
                Line(ux, uy - 9f, ux, uy + 9f, CYAN, 2f);
            }
            if (harm.range > 0f) Label(x + RADAR_SIZE * 0.5f, y + RADAR_SIZE - 14f, (harm.range / MILE).ToString("F1"), WHITE, 16);
            if (harm.inRange) Label(x + 8f, y + RADAR_SIZE - 14f, "IN RNG", WHITE, 16, 0f);
        }

        // ---- SMS ----

        /// <summary>Stores management: master mode, what is selected, what hangs where</summary>
        void Stores(float x, float y, FcFireControl weapons, Loadout loadout)
        {
            Panel(x, y, "SMS");
            Label(x + 8f, y + 14f, Modes[Mathf.Clamp((int)weapons.Master(), 0, 4)], GREEN, 16, 0f);
            Label(x + SIZE - 8f, y + 14f, weapons.arm ? "ARM" : "SAFE", weapons.arm ? AMBER : DIM, 16, 1f);
            if (combat == null || loadout == null) return;
            string selected = "", code = "";
            if (weapons.Bombs())
            {
                selected = weapons.ground;
                Label(x + 8f, y + 46f, Ways[(int)weapons.delivery], WHITE, 16, 0f);
            }
            else if (weapons.Missiles()) selected = weapons.Missile();
            if (weapons.Gun()) Label(x + SIZE - 8f, y + 46f, "GUN", WHITE, 16, 1f);
            if (selected != "")
            {
                foreach (StoreData store in combat.Arsenal.stores) if (store.weapon == selected && store.count == 1) code = store.code;
                Label(x + SIZE * 0.5f, y + 46f, N(loadout.Count(combat, selected)) + " " + code, GREEN, 16);
            }
            Label(x + SIZE * 0.5f, y + 70f, av != null && av.faults.Contains("STORES|CONFIG") ? "CAT III" : "CAT I", WHITE, 14);
            int count = combat.stations.Count, middle = count / 2;
            for (int i = 0; i < count; i++)
            {
                float px, row, side = 0f;
                if (i < middle) { px = x + 34f + i * 26f; row = y + 62f + i * 36f; }
                else if (i == middle && count % 2 == 1) { px = x + SIZE * 0.5f; row = y + 198f; side = 0.5f; }
                else
                {
                    int fromRight = count - 1 - i;
                    px = x + SIZE - 34f - fromRight * 26f;
                    row = y + 62f + fromRight * 36f;
                    side = 1f;
                }
                Label(px, row, combat.stations[i].Name(), DIM, 12, side);
                StoreData hung = i < loadout.stores.Count ? combat.Arsenal.Store(loadout.stores[i]) : null;
                if (hung == null) continue;
                uint colour = selected != "" && loadout.WeaponOn(combat, i) == selected ? WHITE : GREEN;
                string line = hung.code;
                if (hung.count > 0)
                {
                    line = N(loadout.left[i]) + hung.code;
                    if (loadout.left[i] == 0) colour = DIM;
                }
                Label(px, row + 15f, line, colour, 13, side);
            }
            string ammo = combat.Arsenal.ammo.Count > 0 ? combat.Arsenal.Ammo(loadout.ammo).name : "";
            if (ammo.Length > 3) ammo = ammo.Substring(0, 3);
            Label(x + 8f, y + 236f, N(loadout.rounds / 10) + " " + ammo, GREEN, 15, 0f);
            Label(x + 8f, y + 262f, "CHAFF " + N(loadout.chaff), GREEN, 15, 0f);
            Label(x + SIZE - 8f, y + 262f, "FLARE " + N(loadout.flares), GREEN, 15, 1f);
        }

        // ---- the words beside the buttons ----

        bool CntlUp(int side, int page) => pages.cntl[side] && (page == PAGE_FCR || page == PAGE_HSD);

        /// <summary>A word beside a button, boxed when lit. number as in Button(); '\n' parts it over two rows</summary>
        void Osb(int number, string text, bool lit)
        {
            float x, y, side = 0.5f;
            if (number <= 5) { x = BUTTON_AT + (number - 1) * BUTTON_STEP; y = 13f; }
            else if (number <= 10) { x = 500f; y = BUTTON_AT + (number - 6) * BUTTON_STEP; side = 1f; }
            else { x = 12f; y = BUTTON_AT + (20 - number) * BUTTON_STEP; side = 0f; }
            int split = text.IndexOf('\n');
            if (split < 0) OsbRow(x, y, text, lit, side);
            else
            {
                OsbRow(x, y - 8.5f, text.Substring(0, split), lit, side);
                OsbRow(x, y + 8.5f, text.Substring(split + 1), lit, side);
            }
        }

        void OsbRow(float x, float at, string row, bool lit, float side)
        {
            uint colour = GREEN;
            if (lit)
            {
                float width = row.Length * 10f + 8f;
                float from = side == 0f ? x - 4f : side == 1f ? x - width + 4f : x - width * 0.5f;
                Rect(from, at - 9f, width, 18f, GREEN);
                colour = BLACK;
            }
            Label(x, at, row, colour, 15, side);
        }

        void CntlLegends(int page)
        {
            Osb(5, "CNTL", true);
            if (page == PAGE_FCR)
            {
                Osb(1, "MTR\nLO", false);
                Osb(2, "ALT BLK\nOFF", false);
                Osb(3, "TGT HIS\n3", false);
                Osb(4, "LVL\n1", false);
                Osb(6, "CHAN\n1", false);
                Osb(7, "MK INT\n2", false);
                Osb(8, "BAND\nWIDE", false);
                Osb(9, "BCN DLY\n1.2", false);
                Osb(10, "DCPL", false);
                return;
            }
            Osb(1, "NAV1", pages.hsdRoute);
            Osb(2, "BULL", pages.hsdBull);
            Osb(10, "RINGS", pages.hsdRings);
            Osb(20, "FCR", pages.hsdFcr);
        }

        /// <summary>Up and down arrows on OSB 20 and 19 with the range between them</summary>
        void RangeArrows(int miles)
        {
            const float ax = 18f, upY = BUTTON_AT, downY = BUTTON_AT + BUTTON_STEP;
            Line(ax - 7f, upY + 5f, ax, upY - 6f, GREEN, 2f);
            Line(ax, upY - 6f, ax + 7f, upY + 5f, GREEN, 2f);
            Line(ax + 7f, upY + 5f, ax - 7f, upY + 5f, GREEN, 2f);
            Line(ax - 7f, downY - 5f, ax, downY + 6f, GREEN, 2f);
            Line(ax, downY + 6f, ax + 7f, downY - 5f, GREEN, 2f);
            Line(ax + 7f, downY - 5f, ax - 7f, downY - 5f, GREEN, 2f);
            Label(ax - 6f, (upY + downY) * 0.5f, N(miles), GREEN, 16, 0f);
        }

        static readonly string[] AzimuthLegends = { "A\n1", "A\n3", "A\n6" };
        static readonly string[] BarLegends = { "1\nB", "2\nB", "4\nB" };

        void FcrLegends(FcRadar radar)
        {
            Osb(1, Roots[(int)radar.mode], false);
            Osb(2, Subs[(int)radar.mode], false);
            Osb(3, "NORM", false);
            Osb(4, "OVRD", !radar.radiating);
            Osb(5, "CNTL", false);
            RangeArrows(radar.IsVelocityPicture() ? 1200 : Mathf.RoundToInt(radar.ScaleMiles()));
            int azimuth = radar.Azimuth();
            Osb(18, azimuth >= 60 ? AzimuthLegends[2] : azimuth >= 30 ? AzimuthLegends[1] : AzimuthLegends[0], false);
            int bars = radar.Bars();
            Osb(17, bars >= 4 ? BarLegends[2] : bars >= 2 ? BarLegends[1] : BarLegends[0], false);
            Osb(16, "M", false);
            Osb(6, "CONT", false);
            Osb(9, "C\nZ", false);
        }

        void HsdLegends()
        {
            Osb(1, pages.hsdCentred ? "CEN" : "DEP", false);
            Osb(2, pages.hsdCoupled ? "CPL" : "DCPL", pages.hsdCoupled);
            Osb(5, "CNTL", false);
            RangeArrows(HsdRange());
            Osb(10, "C\nZ", false);
        }

        void TgpLegends(FcFireControl weapons)
        {
            FcTargetPod pod = weapons.pod;
            Osb(1, pod.overrideStandby ? "STBY" : "OPER", true);
            Osb(2, "SOI", weapons.soi == Soi.TGP);
            Osb(3, pod.zoom > 3f ? "NARO" : "WIDE", false);
            Osb(4, Sensors[(int)pod.sensor], false);
            Osb(5, "TGP", false);
            Osb(20, "LASR", weapons.laserArm);
            Osb(18, "SP", pod.snowplow);
            Osb(17, "LST", pod.lst);
        }

        void HadLegends(FcFireControl weapons)
        {
            Osb(1, "HAS", weapons.soi == Soi.HAD);
            Osb(2, "TBL1", false);
            Osb(3, N(weapons.hts.miles), false);
            Osb(4, "SRCH", true);
            Osb(5, "UFC", false);
            Osb(7, "RS", false);
            RangeArrows(weapons.hts.miles);
        }

        void FcrControl()
        {
            Rect(0f, 0f, RADAR_SIZE, RADAR_SIZE, BACK);
            Label(RADAR_SIZE * 0.5f, RADAR_SIZE * 0.5f, "FCR CNTL", DIM, 20);
        }

        void HsdControl()
        {
            Rect(0f, 0f, SIZE, SIZE, BACK);
            Label(SIZE * 0.5f, SIZE * 0.5f, "HSD CNTL", DIM, 18);
        }

        void TfrLegends()
        {
            Osb(1, "NORM", pages.tfrMode == 1);
            Osb(2, "LPI", pages.tfrMode == 2);
            Osb(3, "STBY", pages.tfrMode == 3);
            Osb(5, "WX", pages.tfrMode == 4);
            Osb(6, "1000", pages.tfrClear >= 1000);
            Osb(7, "500", pages.tfrClear == 500);
            Osb(8, "300", pages.tfrClear == 300);
            Osb(9, "200", pages.tfrClear == 200);
            Osb(10, "VLC", pages.tfrClear < 200);
            Osb(17, "OFF", pages.tfrMode == 0);
        }

        void TcnLegends()
        {
            Osb(1, "CH\n" + N(av != null ? av.tacan : 0) + (av != null && av.tacanY ? "Y" : "X"), false);
            Osb(3, "T/R", false);
        }

        /// <summary>The buttons of the added formats and of the CNTL pages. True if the press was theirs</summary>
        bool MoreButton(int side, int page, int number)
        {
            if ((page == PAGE_FCR || page == PAGE_HSD) && number == 5) { pages.cntl[side] = !pages.cntl[side]; return true; }
            if (page == PAGE_HSD && !pages.cntl[side])
                switch (number)
                {
                    case 1: pages.hsdCentred = !pages.hsdCentred; return true;
                    case 2: pages.hsdCoupled = !pages.hsdCoupled; return true;
                    case 20: pages.hsdMiles = Mathf.Min(pages.hsdMiles * 2, 160); return true;
                    case 19: pages.hsdMiles = Mathf.Max(pages.hsdMiles / 2, 5); return true;
                }
            if (page == PAGE_HSD && pages.cntl[side])
            {
                switch (number)
                {
                    case 1: pages.hsdRoute = !pages.hsdRoute; break;
                    case 2: pages.hsdBull = !pages.hsdBull; break;
                    case 10: pages.hsdRings = !pages.hsdRings; break;
                    case 20: pages.hsdFcr = !pages.hsdFcr; break;
                }
                return true;
            }
            if (page == PAGE_FCR && pages.cntl[side]) return true;
            if (page == PAGE_TFR)
            {
                switch (number)
                {
                    case 1: pages.tfrMode = 1; break;
                    case 2: pages.tfrMode = 2; break;
                    case 3: pages.tfrMode = 3; break;
                    case 5: pages.tfrMode = 4; break;
                    case 6: pages.tfrClear = 1000; break;
                    case 7: pages.tfrClear = 500; break;
                    case 8: pages.tfrClear = 300; break;
                    case 9: pages.tfrClear = 200; break;
                    case 10: pages.tfrClear = 100; break;
                    case 17: pages.tfrMode = 0; break;
                }
                return true;
            }
            if (page == PAGE_DTE)
            {
                if (av == null) return true;
                if (number == 4) { Save(av); pages.dte = "SAVED"; }
                else if (number == 2)
                {
                    if (cartridge != null) { Load(av); pages.dte = "LOADED"; }
                    else pages.dte = "NO DATA";
                }
                return true;
            }
            if (page == PAGE_TCN)
            {
                if (av != null && number == 1) av.tacanY = !av.tacanY;
                return true;
            }
            return false;
        }

        /// <summary>The E-scope: the ground ahead in profile, the set clearance over it and the path flown now. Ten miles across, 2000 ft over and under</summary>
        void TfrPage(FcState state, Vector3 origin, float sea)
        {
            Rect(0f, 0f, SIZE, SIZE, BACK);
            const float left = 20f, right = SIZE - 20f, top = 40f, bottom = SIZE - 40f, middle = (top + bottom) * 0.5f, feetPerDot = 4000f / (bottom - top);
            Line(left, middle, right, middle, DIM, 1f);
            Line(left, top, left, bottom, DIM, 1f);
            foreach (float mark in TfrMarks)
            {
                float mx = left + (right - left) * Mathf.Sqrt(mark / 10f);
                Line(mx, bottom - 6f, mx, bottom, DIM, 1f);
                Label(mx, bottom + 10f, N((int)mark), DIM, 11);
            }
            Label(SIZE * 0.5f, 14f, "TFR " + TfrModes[pages.tfrMode], GREEN, 15);
            if (pages.tfrMode == 0 || pages.tfrMode == 3) { Label(SIZE * 0.5f, middle - 20f, TfrModes[pages.tfrMode], DIM, 18); return; }
            Vector3 ahead = state.velocity;
            ahead.y = 0f;
            if (ahead.sqrMagnitude < 1f) { ahead = state.forward; ahead.y = 0f; }
            ahead.Normalize();
            float clearance = pages.tfrClear / FEET, speed = Mathf.Max(state.velocity.magnitude, 1f);
            bool flyUp = false;
            const int samples = 24;
            float lastX = 0f, lastY = 0f, lastCy = 0f;
            for (int i = 0; i <= samples; i++)
            {
                float share = i / (float)samples, metres = share * share * 10f * MILE;
                float surface = Mathf.Max(FcWorld.Surface(origin + ahead * metres), sea);
                float gx = left + (right - left) * share;
                float gy = Mathf.Clamp(middle - (surface - origin.y) * FEET / feetPerDot, top, bottom);
                float cy = Mathf.Clamp(middle - (surface + clearance - origin.y) * FEET / feetPerDot, top, bottom);
                if (i > 0)
                {
                    Line(lastX, lastY, gx, gy, AMBER, 2f);
                    if (i % 2 == 0) Line(lastX, lastCy, gx, cy, GREEN, 1f);
                }
                lastX = gx; lastY = gy; lastCy = cy;
                float climbs = state.velocity.y / speed * metres;
                if (metres > 0f && metres < 3f * MILE && origin.y + climbs < surface + clearance * 0.5f) flyUp = true;
            }
            float horizontal = Mathf.Max(1f, new Vector2(state.velocity.x, state.velocity.z).magnitude);
            float endY = middle - state.velocity.y / horizontal * 10f * MILE * FEET / feetPerDot;
            Line(left, middle, right, Mathf.Clamp(endY, top, bottom), WHITE, 2f);
            if (flyUp) Label(SIZE * 0.5f, middle - 40f, "FLY UP", RED, 18);
            Label(right, top - 10f, pages.tfrClear < 200 ? "VLC" : "SET " + N(pages.tfrClear), WHITE, 13, 1f);
        }

        void DtePage()
        {
            Rect(0f, 0f, SIZE, SIZE, BACK);
            Label(SIZE * 0.5f, SIZE * 0.5f - 10f, "DTC ID", WHITE, 18);
            Label(SIZE * 0.5f, SIZE * 0.5f + 12f, cartridge != null ? "ISA" : "-----", WHITE, 18);
            if (pages.dte != "") Label(SIZE * 0.5f, SIZE * 0.5f + 40f, pages.dte, GREEN, 15);
        }

        void TcnPage(FcState state)
        {
            Rect(0f, 0f, SIZE, SIZE, BACK);
            if (av == null) return;
            Label(SIZE * 0.5f, SIZE * 0.5f - 12f, "MODE", WHITE, 18);
            Label(SIZE * 0.5f, SIZE * 0.5f + 10f, HSI_NOTES[Mathf.Clamp(av.hsi, 0, 3)], WHITE, 18);
            FcStation station = FcNav.Tacan(av.tacan, av.tacanY);
            string status = "NO SIGNAL";
            if (station != null)
            {
                Vector3 way = station.Beacon() - state.position;
                way.y = 0f;
                status = station.name + "  " + (way.magnitude / MILE).ToString("F1") + " NM";
            }
            Label(SIZE * 0.5f, SIZE - 40f, "STATUS", DIM, 14);
            Label(SIZE * 0.5f, SIZE - 22f, status, GREEN, 14);
        }
    }
}
