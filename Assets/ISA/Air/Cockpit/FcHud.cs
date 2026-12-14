// Ported from ISA Flight Core (ISA_FC_Hud.c). GPL-3.0-or-later.
using UnityEngine;

namespace ISA.Air
{
    /// <summary>
    /// The head up display, after the F-16's. Everything is placed by angles from the nose, as on a collimated glass,
    /// and projected into the pilot's view. HUD coordinates: degrees on a flat plane ahead, x right, y up.
    /// 最適化: FcCanvas に線を溜めて 1 バッチ描画(元はコマンドとテキストウィジェットを毎フレーム生成)。
    /// </summary>
    public class FcHud
    {
        const float FEET = 3.28084f, KNOTS = 1.94384f, FAR = 1000f;
        const float GLASS_HALF = 10.5f, GLASS_TOP = 2f, GLASS_BOTTOM = -17f;
        const float FIXED_HALF = 9.2f, FIXED_TOP = -2.9f, FIXED_BOTTOM = -13.6f;
        const float TAPE_X = 6f, TAPE_Y = -6.3f, TAPE_HALF = 2.25f, HEADING_Y = -9.2f, ROLL_Y = -9f, ROLL_RADIUS = 4f;
        const float RIGHT_X = 4.5f, LETTERS = 0.6f;
        const float ROW_RADAR = -9.4f, ROW_ALOW = -10.1f, ROW_RANGE = -10.75f, ROW_TIME = -11.4f, ROW_POINT = -12.1f, ROW_MORE = -12.8f;
        const float HMCS_BLANK = 12f;
        public static int GunSight;          // 0 EEGS, 1 SNAP
        public static bool Helmet = true;
        public static float HelmetBright = 1f;
        static readonly string[] Seekers = { "PRE", "VIS", "BORE" };
        static readonly int[] PathMarks = { -45, -30, -15, 0, 15, 30, 45 };
        static readonly int[] RollMarks = { -45, -30, -20, -10, 0, 10, 20, 30, 45 };

        readonly HudData data;
        readonly CombatData combat;
        public readonly FcCanvas canvas = new FcCanvas();
        Camera cam;
        Vector3 eye, origin, right, up, forward, screenRight, screenUp;
        float pixels, left, rightEdge, top, bottom, reference = 1f;
        FcAvionics av;
        Color32 colour;
        bool combiner, fit, ranged;
        float fitScale = 1f, raise, size = 1f, cockpitSize = 1f;
        float seenLeft = -1000f, seenRight = 1000f, seenBottom = -1000f, seenTop = 1000f;

        public FcHud(HudData data, CombatData combat) { this.data = data; this.combat = combat; }

        /// <summary>In a cockpit only what falls within the glass is seen. cockpit null outside; eye in the aircraft's frame</summary>
        public void SetCombiner(CockpitData cockpit, Vector3 eyeLocal)
        {
            combiner = false;
            cockpitSize = 1f;
            seenLeft = -1000f; seenRight = 1000f; seenBottom = -1000f; seenTop = 1000f;
            fitScale = 1f;
            raise = 0f;
            if (cockpit == null || cockpit.hudZ - eyeLocal.z < 0.1f) return;
            combiner = true;
            cockpitSize = cockpit.hudScale;
            float bottomZ = cockpit.hudBottomZ > 0f ? cockpit.hudBottomZ : cockpit.hudZ;
            float topZ = cockpit.hudTopZ > 0f ? cockpit.hudTopZ : cockpit.hudZ;
            float ahead = (bottomZ + topZ) * 0.5f - eyeLocal.z;
            float degrees = Mathf.Rad2Deg / (data.scale * cockpitSize);
            seenLeft = Mathf.Atan2(-cockpit.hudHalf - eyeLocal.x, ahead) * degrees;
            seenRight = Mathf.Atan2(cockpit.hudHalf - eyeLocal.x, ahead) * degrees;
            seenBottom = Mathf.Atan2(cockpit.hudBottom - eyeLocal.y, Mathf.Max(0.1f, bottomZ - eyeLocal.z)) * degrees;
            seenTop = Mathf.Atan2(cockpit.hudTop - eyeLocal.y, Mathf.Max(0.1f, topZ - eyeLocal.z)) * degrees;
            float high = FIXED_TOP - FIXED_BOTTOM;
            fitScale = Mathf.Clamp(Mathf.Min((seenTop - seenBottom - 0.8f) / high, (Mathf.Min(seenRight, -seenLeft) - 0.3f) / FIXED_HALF), 0.35f, 1f);
            raise = Mathf.Max(0f, seenBottom + 0.4f - FIXED_BOTTOM * fitScale);
            raise = Mathf.Min(raise, Mathf.Max(0f, seenTop - 0.4f - FIXED_TOP * fitScale));
        }

        void Fit(bool on)
        {
            if (on == fit) return;
            fit = on;
            if (on)
            {
                seenLeft /= fitScale; seenRight /= fitScale;
                seenBottom = (seenBottom - raise) / fitScale; seenTop = (seenTop - raise) / fitScale;
            }
            else
            {
                seenLeft *= fitScale; seenRight *= fitScale;
                seenBottom = seenBottom * fitScale + raise; seenTop = seenTop * fitScale + raise;
            }
            Glass();
        }

        /// <summary>Builds this frame's picture into the canvas. eye: the pilot's view, in world space. Draw it with canvas.DrawScreen()</summary>
        public void Build(Camera camera, FcState state, Vector3 eyeWorld, float ground, float sea, FcFireControl weapons, Loadout loadout, FcAvionics avionics)
        {
            canvas.Clear();
            if (camera == null || avionics == null || !avionics.hudPower || avionics.symbology < 0.05f) return;
            cam = camera;
            av = avionics;
            reference = FcCanvas.ScreenHeight / 1080f;
            byte strength = (byte)(combiner ? 50 + 205 * Mathf.Clamp01(avionics.bright) : 255);
            // 実機の HUD: 緑の光をガラスに映して遠く(無限遠)に見せる。光なので足し算で、まわりに少しにじむ
            colour = new Color32(0x58, 0xFF, 0x6C, strength);
            canvas.colour = colour;
            canvas.additive = true;
            canvas.glow = 2.2f * reference;
            eye = eyeWorld;
            right = state.right; up = state.up; forward = state.forward;
            origin = state.position;
            ranged = false;
            LevelWithScreen();
            size = data.scale * cockpitSize;
            Vector3 look = FcHelmet.LookAhead;
            bool intoCockpit = look.y < -0.28f && look.z > -0.2f;   // 計器盤を見ているときは消す(実機のヘルメットと同じ)
            // 操縦席: 首を振って HUD の外を見たとき。三人称: いつも(画面に固定した表示)
            bool helmet = Helmet && (combiner ? FcHelmet.Look && !intoCockpit && Vector3.Dot(look, Vector3.forward) < Mathf.Cos(HMCS_BLANK * Mathf.Deg2Rad) : true);
            bool glass = ToScreen(0f, 0f, out float x0, out float y0) & ToScreen(0f, -5f, out float x1, out float y1);
            if (!glass && !helmet) return;
            if (glass) pixels = Mathf.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) / (5f * size);
            if (glass && avionics.reticle != 2) Symbology(state, ground, sea, weapons, loadout);
            if (glass && avionics.reticle > 0) Reticle();
            if (helmet) HelmetSight(state, sea, weapons, loadout);
        }

        void Symbology(FcState state, float ground, float sea, FcFireControl weapons, Loadout loadout)
        {
            bool dogfight = weapons != null && (weapons.Master() == MasterMode.DGFT || weapons.Master() == MasterMode.AA && weapons.aaGun);
            float radar = (origin.y - ground) * FEET;
            float altitude = (origin.y - sea) * FEET;
            Glass();
            GunCross();
            if (!dogfight && av.fpm == 2 && av.attitude) Ladder(state);
            Glass();
            if (av.fpm > 0 && av.nav) FlightPath(state);
            if (av.Landing()) Needles(state);
            int velocity = dogfight || state.gear > 0.5f ? 2 : av.velocity;
            Fit(true);
            SpeedTape(state, velocity);
            bool above = av.radarAlt && (av.altitude == 2 || av.altitude == 0 && radar < 1500f);
            AltitudeTape(above ? radar : altitude, above ? "R" : "");
            if (av.scales == 2) Climb(state);
            float heading = FcMath.Heading(forward);
            Vector3 motion = state.velocity;
            motion.y = 0f;
            if (velocity == 0 && motion.sqrMagnitude > 25f) heading = FcMath.Heading(motion);
            if (av.attitude) HeadingTape(heading, velocity == 0, HEADING_Y);
            if (!dogfight && av.repeat == 0 && av.attitude) RollScale(Mathf.Atan2(-right.y, up.y) * Mathf.Rad2Deg);
            Fit(false);
            if (weapons != null) Weapons(state, weapons, loadout);
            Glass();
            Fit(true);
            string mode = weapons != null ? ModeText(weapons, loadout) : "NAV";
            if (weapons != null && weapons.jettisonPage) mode = "JETT";
            mode = ModeWindow(state, mode, weapons);
            Readouts(state, radar, mode, weapons);
            if (av.repeat > 0) RepeatLines(state);
            WarningWords(state, ground);
            AlignWord();
            Fit(false);
        }

        void LevelWithScreen()
        {
            screenRight = right;
            screenUp = up;
            Vector3 viewUp = cam.transform.up;
            Vector3 u = viewUp - forward * Vector3.Dot(viewUp, forward);
            if (u.sqrMagnitude < 0.01f) return;
            screenUp = u.normalized;
            screenRight = Vector3.Cross(screenUp, forward);
        }

        /// <summary>HUD degrees to the screen (GUI pixels). False behind the eye</summary>
        bool ToScreen(float x, float y, out float sx, out float sy)
        {
            if (fit) { x *= fitScale; y = raise + y * fitScale; }
            float across = Mathf.Tan(x * size * Mathf.Deg2Rad), above = Mathf.Tan(y * size * Mathf.Deg2Rad);
            Vector3 way = fit && !combiner ? forward + screenRight * across + screenUp * above : forward + right * across + up * above;
            Vector3 shown = cam.WorldToScreenPoint(eye + way.normalized * FAR);
            sx = shown.x;
            sy = FcCanvas.ScreenHeight - shown.y;
            return shown.z > 0f;
        }

        bool OnGlass(Vector3 way, out float x, out float y)
        {
            x = y = 0f;
            float ahead = Vector3.Dot(way, forward);
            if (ahead < 0.3f) return false;
            x = Mathf.Atan2(Vector3.Dot(way, right), ahead) * Mathf.Rad2Deg / size;
            y = Mathf.Atan2(Vector3.Dot(way, up), ahead) * Mathf.Rad2Deg / size;
            return true;
        }

        void Window(float l, float r, float b, float t)
        {
            left = Mathf.Max(l, seenLeft); rightEdge = Mathf.Min(r, seenRight);
            bottom = Mathf.Max(b, seenBottom); top = Mathf.Min(t, seenTop);
        }

        void Glass()
        {
            if (combiner) Window(seenLeft, seenRight, seenBottom, seenTop);
            else Window(-GLASS_HALF, GLASS_HALF, GLASS_BOTTOM, GLASS_TOP);
        }

        float GlassHalf() => combiner ? Mathf.Min(-seenLeft, seenRight) : GLASS_HALF;
        float GlassTop() => combiner ? seenTop : GLASS_TOP;
        float GlassBottom() => combiner ? seenBottom : GLASS_BOTTOM;

        /// <summary>A line in HUD degrees, cut at the clip window (Liang–Barsky)</summary>
        void Line(float x0, float y0, float x1, float y1)
        {
            float from = 0f, to = 1f, dx = x1 - x0, dy = y1 - y0;
            if (!Cut(-dx, x0 - left, ref from, ref to) || !Cut(dx, rightEdge - x0, ref from, ref to)
                || !Cut(-dy, y0 - bottom, ref from, ref to) || !Cut(dy, top - y0, ref from, ref to)) return;
            if (!ToScreen(x0 + dx * from, y0 + dy * from, out float ax, out float ay) || !ToScreen(x0 + dx * to, y0 + dy * to, out float bx, out float by)) return;
            canvas.Line(ax, ay, bx, by, Mathf.Clamp(pixels * 0.085f, 1.2f * reference, 3f * reference));
        }

        static bool Cut(float p, float q, ref float from, ref float to)
        {
            if (Mathf.Abs(p) < 0.00001f) return q >= 0f;
            float t = q / p;
            if (p < 0f) from = Mathf.Max(from, t); else to = Mathf.Min(to, t);
            return from <= to;
        }

        void Box(float x, float y, float hw, float hh)
        {
            Line(x - hw, y - hh, x + hw, y - hh);
            Line(x + hw, y - hh, x + hw, y + hh);
            Line(x + hw, y + hh, x - hw, y + hh);
            Line(x - hw, y + hh, x - hw, y - hh);
        }

        void Ring(float x, float y, float radius, int pieces)
        {
            float step = Mathf.PI * 2f / pieces;
            for (int i = 0; i < pieces; i++)
                Line(x + radius * Mathf.Cos(i * step), y + radius * Mathf.Sin(i * step),
                    x + radius * Mathf.Cos((i + 1) * step), y + radius * Mathf.Sin((i + 1) * step));
        }

        void Label(float x, float y, string text, float side = 0.5f)
        {
            if (x < left || x > rightEdge || y < bottom || y > top) return;
            if (combiner)
            {
                float high = LETTERS * cockpitSize, wide = 0.62f * high * text.Length;
                if (x - side * wide < seenLeft || x + (1f - side) * wide > seenRight || y - high * 0.5f < seenBottom || y + high * 0.5f > seenTop) return;
            }
            if (!ToScreen(x, y, out float sx, out float sy)) return;
            float letters = pixels * cockpitSize * LETTERS * (fit ? fitScale : 1f);
            canvas.Text(sx, sy, text, side, Mathf.Clamp(letters, 10f * reference, 44f * reference));
        }

        /// <summary>The helmet's sight: fixed in the view wherever the head turns</summary>
        void HelmetSight(FcState state, float sea, FcFireControl weapons, Loadout loadout)
        {
            float wide = FcCanvas.ScreenWidth, high = FcCanvas.ScreenHeight, cx = wide * 0.5f, cy = high * 0.5f, u = high * 0.01f;
            float pen = Mathf.Clamp(u * 0.18f, 1.2f, 2.5f * reference);
            float letters = Mathf.Clamp(u * 1.6f, 10f, 24f * reference);
            canvas.colour = new Color32(0x40, 0xFF, 0x60, (byte)Mathf.Round(220 * Mathf.Clamp(HelmetBright, 0.35f, 1f)));
            if (combiner)   // 三人称では画面の中心は機体なので照準の十字は出さない
            {
                canvas.Ring(cx, cy, 2.2f * u, pen);
                canvas.Line(cx - 4.5f * u, cy, cx - 2.2f * u, cy, pen);
                canvas.Line(cx + 2.2f * u, cy, cx + 4.5f * u, cy, pen);
                canvas.Line(cx, cy - 4.5f * u, cx, cy - 2.2f * u, pen);
                canvas.Line(cx, cy + 2.2f * u, cx, cy + 4.5f * u, pen);
            }
            int knots = Mathf.RoundToInt(state.indicated * KNOTS);
            int feet = Mathf.RoundToInt((state.position.y - sea) * FEET / 10f) * 10;
            float ax = cx - 20f * u, bx = cx + 20f * u, ty = cy - 12f * u;
            canvas.Box(ax, ty, 4.2f * u, 1.6f * u, pen);
            canvas.Text(ax, ty, knots.ToString(), 0.5f, letters);
            canvas.Box(bx, ty, 5f * u, 1.6f * u, pen);
            canvas.Text(bx, ty, feet.ToString(), 0.5f, letters);
            canvas.Text(ax, ty + 3.6f * u, "M " + state.mach.ToString("F2"), 0.5f, letters);
            canvas.Text(ax, ty + 6.4f * u, "G " + state.load.ToString("F1"), 0.5f, letters);
            int heading = Mathf.RoundToInt(FcMath.Heading(forward)) % 360;
            if (heading == 0) heading = 360;
            canvas.Text(cx, cy - 16f * u, heading.ToString("000"), 0.5f, letters);
            if (weapons == null) { canvas.colour = colour; return; }
            canvas.Text(ax, cy + 12f * u, weapons.simulate ? "SIM" : weapons.arm ? "ARM" : "", 0.5f, letters);
            canvas.Text(ax, cy + 15f * u, ModeText(weapons, loadout), 0.5f, letters);
            float now = FcWorld.Now;
            if (weapons.seeker != 0)
            {
                FcTarget held = FcContacts.Find(weapons.seeker);
                if (held != null)
                {
                    Vector3 seen = cam.WorldToScreenPoint(held.At(now));
                    if (seen.z > 0f) canvas.Ring(seen.x, high - seen.y, 2.5f * u, pen);
                }
            }
            FcTrack bug = weapons.radar.Bugged();
            if (bug != null)
            {
                Vector3 at = bug.At(now);
                Vector3 shown = cam.WorldToScreenPoint(at);
                float sx = shown.x, sy = high - shown.y;
                if (shown.z > 0f && sx > 0f && sx < wide && sy > 0f && sy < high) canvas.Box(sx, sy, 2f * u, 2f * u, pen);
                else
                {
                    float dx = sx - cx, dy = sy - cy;
                    if (shown.z <= 0f) { dx = -dx; dy = -dy; }
                    float length = Mathf.Max(0.001f, Mathf.Sqrt(dx * dx + dy * dy));
                    dx /= length; dy /= length;
                    canvas.Line(cx + dx * 2.2f * u, cy + dy * 2.2f * u, cx + dx * 12f * u, cy + dy * 12f * u, pen);
                    int off = Mathf.RoundToInt(Vector3.Angle(at - eye, cam.transform.forward));
                    canvas.Text(cx + dx * 14.5f * u, cy + dy * 14.5f * u, off.ToString(), 0.5f, letters);
                }
            }
            canvas.colour = colour;
        }

        void GunCross()
        {
            Line(-0.7f, 0f, -0.2f, 0f); Line(0.2f, 0f, 0.7f, 0f);
            Line(0f, -0.7f, 0f, -0.2f); Line(0f, 0.2f, 0f, 0.7f);
        }

        /// <summary>Horizon and a line every five degrees: whole above, broken below, the ticks toward the horizon</summary>
        void Ladder(FcState state)
        {
            Vector3 track = state.speed > 20f ? state.velocity : forward;
            Vector3 level = new Vector3(track.x, 0f, track.z);
            if (level.sqrMagnitude < 0.0001f) level = new Vector3(up.x, 0f, up.z);
            if (level.sqrMagnitude < 0.0001f) return;
            if (av.drift) level = new Vector3(forward.x, 0f, forward.z);
            level.Normalize();
            Vector3 aside = new Vector3(level.z, 0f, -level.x);
            if (combiner) Glass(); else Window(-9.4f, 9.4f, -12.5f, 1.6f);
            for (int pitch = -90; pitch <= 90; pitch += 5)
            {
                float angle = pitch * Mathf.Deg2Rad;
                Vector3 middle = level * Mathf.Cos(angle) + Vector3.up * Mathf.Sin(angle);
                if (Vector3.Dot(middle, forward) < 0.8f) continue;
                if (pitch == 0)
                {
                    Rung(middle, aside, 1.4f, 9.4f);
                    Rung(middle, aside, -1.4f, -9.4f);
                    continue;
                }
                Vector3 hook = Vector3.up * Mathf.Tan((pitch < 0 ? 0.35f : -0.35f) * size * Mathf.Deg2Rad);
                string shown = Mathf.Abs(pitch).ToString();
                for (int side = -1; side <= 1; side += 2)
                {
                    if (pitch > 0) Rung(middle, aside, side * 1.1f, side * 2.6f);
                    else for (int dash = 0; dash < 3; dash++) Rung(middle, aside, side * (1.1f + dash * 0.55f), side * (1.5f + dash * 0.55f));
                    Vector3 end = Aside(middle, aside, side * 1.1f);
                    if (OnGlass(end, out float ax, out float ay) && OnGlass(end + hook, out float bx, out float by)) Line(ax, ay, bx, by);
                    if (OnGlass(Aside(middle, aside, side * 2.45f) + hook, out ax, out ay)) Label(ax, ay, shown);
                }
            }
        }

        Vector3 Aside(Vector3 middle, Vector3 aside, float degrees) => (middle + aside * Mathf.Tan(degrees * size * Mathf.Deg2Rad)).normalized;

        void Rung(Vector3 middle, Vector3 aside, float from, float to)
        {
            if (OnGlass(Aside(middle, aside, from), out float ax, out float ay) && OnGlass(Aside(middle, aside, to), out float bx, out float by)) Line(ax, ay, bx, by);
        }

        /// <summary>The landing needles about the flight path. Dashed when not received</summary>
        void Needles(FcState state)
        {
            float x = 0f, y = -4f;
            if (state.speed > 20f && av.nav && OnGlass(state.velocity.normalized, out float px, out float py))
            {
                x = Mathf.Clamp(px, -5f, 5f);
                y = Mathf.Clamp(py, -11f, 1f);
            }
            bool valid = FcNav.Beams(FcNav.Ils(av.ils), origin, out float localizer, out float glide, out bool glideValid);
            float across = -Mathf.Clamp(localizer / FcNav.LOCALIZER_FULL, -1f, 1f) * 2.5f;
            float above = -Mathf.Clamp(glide / FcNav.GLIDE_FULL, -1f, 1f) * 2.5f;
            for (int i = -3; i < 3; i++)
            {
                float from = i * 0.9f;
                Line(x + across, y + from, x + across, y + from + (valid ? 0.9f : 0.45f));
                Line(x + from, y + above, x + from + (glideValid ? 0.9f : 0.45f), y + above);
            }
        }

        void FlightPath(FcState state)
        {
            Vector3 track = state.speed > 20f ? state.velocity.normalized : forward;
            bool found = OnGlass(track, out float x, out float y);
            if (av.drift) x = 0f;
            float held = Mathf.Clamp(x, -5f, 5f), low = Mathf.Clamp(y, -11f, 1f);
            bool off = !found || held != x || low != y;
            x = held; y = low;
            const float radius = 0.28f;
            Ring(x, y, radius, 12);
            Line(x - radius - 0.55f, y, x - radius, y);
            Line(x + radius, y, x + radius + 0.55f, y);
            Line(x, y + radius, x, y + radius + 0.35f);
            if (off)
            {
                Line(x - 0.45f, y - 0.45f, x + 0.45f, y + 0.45f);
                Line(x - 0.45f, y + 0.45f, x + 0.45f, y - 0.45f);
            }
            if (av.scales == 2)
            {
                foreach (int m in PathMarks)
                {
                    float a = m * Mathf.Deg2Rad;
                    float inner = m == 0 || m == 30 || m == -30 ? 0.95f : 1.15f;
                    Line(x + Mathf.Sin(a) * inner, y + Mathf.Cos(a) * inner, x + Mathf.Sin(a) * 1.4f, y + Mathf.Cos(a) * 1.4f);
                }
                float bank = Mathf.Clamp(Mathf.Atan2(-right.y, up.y), -0.8f, 0.8f);
                Line(x + Mathf.Sin(bank) * 0.7f, y + Mathf.Cos(bank) * 0.7f, x + Mathf.Sin(bank) * 0.95f, y + Mathf.Cos(bank) * 0.95f);
            }
            Vector3 way = av.Point() - av.Here(origin);
            if (way.sqrMagnitude > 10000f && av.pointSet[av.point] && av.nav)
            {
                if (OnGlass(way.normalized, out float px, out float py))
                {
                    Line(px - 0.3f, py, px, py + 0.3f); Line(px, py + 0.3f, px + 0.3f, py);
                    Line(px + 0.3f, py, px, py - 0.3f); Line(px, py - 0.3f, px - 0.3f, py);
                }
                float turn = Mathf.DeltaAngle(FcMath.Heading(forward), FcMath.Heading(way));
                Ring(x + Mathf.Clamp(turn * 0.1f, -2.5f, 2.5f), y, 0.18f, 8);
            }
            if (state.gear < 0.5f || state.onGround) return;
            float centre = y + Mathf.Clamp(state.alpha * Mathf.Rad2Deg - data.approachAoa, -6f, 6f);
            Line(x - 1.5f, centre - 2f, x - 1.5f, centre + 2f);
            Line(x - 1.5f, centre - 2f, x - 1.1f, centre - 2f);
            Line(x - 1.5f, centre + 2f, x - 1.1f, centre + 2f);
        }

        /// <summary>Airspeed, numbers in tens. kind 2 calibrated, 1 true, 0 over the ground</summary>
        void SpeedTape(FcState state, int kind)
        {
            float knots = state.indicated * KNOTS;
            string letter = "C";
            if (kind == 1) { knots = state.velocity.magnitude * KNOTS; letter = "T"; }
            else if (kind == 0) { Vector3 m = state.velocity; m.y = 0f; knots = m.magnitude * KNOTS; letter = "G"; }
            const float scale = 0.0296f;
            if (av.scales > 0)
            {
                int first = Mathf.CeilToInt((knots - TAPE_HALF / scale) / 10f), last = Mathf.FloorToInt((knots + TAPE_HALF / scale) / 10f);
                for (int i = Mathf.Max(0, first); i <= last; i++)
                {
                    float y = TAPE_Y + (i * 10 - knots) * scale;
                    Line(-TAPE_X - (i % 5 == 0 ? 0.6f : 0.35f), y, -TAPE_X, y);
                    if (i % 5 == 0 && Mathf.Abs(y - TAPE_Y) > 0.6f) Label(-TAPE_X - 0.65f, y, i.ToString(), 1f);
                }
                Label(-TAPE_X + 0.4f, TAPE_Y + 0.6f, letter);
            }
            float tip = -TAPE_X - 0.65f;
            Line(tip, TAPE_Y, tip - 0.3f, TAPE_Y + 0.37f);
            Line(tip - 0.3f, TAPE_Y + 0.37f, tip - 1.9f, TAPE_Y + 0.37f);
            Line(tip - 1.9f, TAPE_Y + 0.37f, tip - 1.9f, TAPE_Y - 0.37f);
            Line(tip - 1.9f, TAPE_Y - 0.37f, tip - 0.3f, TAPE_Y - 0.37f);
            Line(tip - 0.3f, TAPE_Y - 0.37f, tip, TAPE_Y);
            Label(tip - 0.4f, TAPE_Y, Mathf.RoundToInt(knots).ToString(), 1f);
        }

        void AltitudeTape(float feet, string letter)
        {
            const float scale = 0.00292f;
            if (av.scales > 0)
            {
                int first = Mathf.CeilToInt((feet - TAPE_HALF / scale) / 100f), last = Mathf.FloorToInt((feet + TAPE_HALF / scale) / 100f);
                for (int i = first; i <= last; i++)
                {
                    float y = TAPE_Y + (i * 100 - feet) * scale;
                    Line(TAPE_X, y, TAPE_X + (i % 5 == 0 ? 0.6f : 0.35f), y);
                    if (i % 5 == 0 && i >= 0 && Mathf.Abs(y - TAPE_Y) > 0.6f) Label(TAPE_X + 0.75f, y, (i / 10) + "," + (i % 10), 0f);
                }
            }
            float tip = TAPE_X + 0.65f;
            Line(tip, TAPE_Y, tip + 0.3f, TAPE_Y + 0.37f);
            Line(tip + 0.3f, TAPE_Y + 0.37f, tip + 2.4f, TAPE_Y + 0.37f);
            Line(tip + 2.4f, TAPE_Y + 0.37f, tip + 2.4f, TAPE_Y - 0.37f);
            Line(tip + 2.4f, TAPE_Y - 0.37f, tip + 0.3f, TAPE_Y - 0.37f);
            Line(tip + 0.3f, TAPE_Y - 0.37f, tip, TAPE_Y);
            Label(tip + 2.25f, TAPE_Y, Feet(feet), 1f);
            if (letter != "") Label(TAPE_X - 0.4f, TAPE_Y + 0.6f, letter);
        }

        void Climb(FcState state)
        {
            float rate = Mathf.Clamp(state.velocity.y * 196.85f / 1000f, -2.2f, 2.2f);
            float x = TAPE_X - 0.55f, y = TAPE_Y + rate;
            Line(x, y + 0.22f, x + 0.28f, y);
            Line(x + 0.28f, y, x, y - 0.22f);
        }

        public static string Feet(float feet)
        {
            int tens = Mathf.RoundToInt(feet / 10f);
            int value = Mathf.Abs(tens) * 10;
            string sign = tens < 0 ? "-" : "";
            return value < 1000 ? sign + value : sign + (value / 1000) + "," + (value % 1000).ToString("000");
        }

        void HeadingTape(float heading, bool track, float scaleY)
        {
            const float scale = 0.23f, half = 2.8f;
            if (av.scales > 0)
            {
                int first = Mathf.CeilToInt((heading - half / scale) / 5f), last = Mathf.FloorToInt((heading + half / scale) / 5f);
                for (int i = first; i <= last; i++)
                {
                    float x = (i * 5 - heading) * scale;
                    bool even = (i & 1) == 0;
                    Line(x, scaleY, x, scaleY + (even ? 0.4f : 0.2f));
                    if (!even || Mathf.Abs(x) < 1.2f) continue;
                    int tens = ((i / 2) % 36 + 36) % 36;
                    if (tens % 2 == 0) Label(x, scaleY - 0.55f, tens.ToString("00"));
                }
                Line(0f, scaleY + 0.4f, 0f, scaleY + 1.1f);
                Vector3 way = av.Point() - av.Here(origin);
                if (way.sqrMagnitude > 10000f && av.pointSet[av.point] && av.nav)
                {
                    float cue = Mathf.Clamp(Mathf.DeltaAngle(heading, FcMath.Heading(way)) * scale, -half, half);
                    Line(cue - 0.2f, scaleY + 0.9f, cue, scaleY + 0.55f);
                    Line(cue, scaleY + 0.55f, cue + 0.2f, scaleY + 0.9f);
                }
            }
            Box(0f, scaleY - 0.7f, 0.65f, 0.36f);
            Label(0f, scaleY - 0.7f, (Mathf.RoundToInt(heading) % 360).ToString("000"));
            if (track)
            {
                Line(-0.2f, scaleY + 1.5f, 0.2f, scaleY + 1.5f);
                Line(-0.2f, scaleY + 1.5f, 0f, scaleY + 1.15f);
                Line(0.2f, scaleY + 1.5f, 0f, scaleY + 1.15f);
            }
        }

        void RollScale(float bank)
        {
            foreach (int m in RollMarks)
            {
                float a = m * Mathf.Deg2Rad;
                float length = m % 10 == 0 && m != 30 && m != -30 && m != 0 ? 0.22f : 0.45f;
                Line((ROLL_RADIUS - length) * Mathf.Sin(a), ROLL_Y - (ROLL_RADIUS - length) * Mathf.Cos(a), ROLL_RADIUS * Mathf.Sin(a), ROLL_Y - ROLL_RADIUS * Mathf.Cos(a));
            }
            float b = Mathf.Clamp(bank, -45f, 45f) * Mathf.Deg2Rad;
            float tipX = (ROLL_RADIUS + 0.05f) * Mathf.Sin(b), tipY = ROLL_Y - (ROLL_RADIUS + 0.05f) * Mathf.Cos(b);
            float baseX = (ROLL_RADIUS + 0.5f) * Mathf.Sin(b), baseY = ROLL_Y - (ROLL_RADIUS + 0.5f) * Mathf.Cos(b);
            float wx = 0.22f * Mathf.Cos(b), wy = 0.22f * Mathf.Sin(b);
            Line(tipX, tipY, baseX + wx, baseY + wy);
            Line(baseX + wx, baseY + wy, baseX - wx, baseY - wy);
            Line(baseX - wx, baseY - wy, tipX, tipY);
        }

        void Readouts(FcState state, float radar, string mode, FcFireControl weapons)
        {
            Label(-5.8f, -3.4f, state.load.ToString("F1"));
            if (weapons != null && weapons.simulate) Label(-5.8f, -9.1f, "SIM", 0f);
            else if (weapons != null && weapons.arm) Label(-5.8f, -9.1f, "ARM", 0f);
            Label(-6f, -9.8f, state.mach.ToString("F2"), 0f);
            Label(-6.9f, -10.4f, av.mostG.ToString("F1"), 0f);
            Label(-7f, -11f, mode, 0f);
            if (av.radarAlt)
            {
                Label(RIGHT_X, ROW_RADAR, "R", 0f);
                Box(RIGHT_X + 1.65f, ROW_RADAR, 1.1f, 0.35f);
                Label(RIGHT_X + 2.6f, ROW_RADAR, Feet(Mathf.Max(0f, radar)), 1f);
            }
            bool below = !state.onGround && state.gear < 0.5f && radar < av.caraLow;
            if (!below || FcWorld.Now % 0.5f < 0.25f) Label(RIGHT_X, ROW_ALOW, "AL " + av.caraLow, 0f);
            if (!av.pointSet[av.point] || !av.nav) return;
            Vector3 way = av.Point() - av.Here(origin);
            float slant = way.magnitude / 1852f;
            way.y = 0f;
            float miles = way.magnitude / 1852f;
            if (!ranged)
            {
                Label(RIGHT_X, ROW_RANGE, "B " + Miles(slant), 0f);
                Vector3 motion = state.velocity;
                motion.y = 0f;
                float knots = motion.magnitude * KNOTS;
                if (knots > 30f)
                {
                    int seconds = (int)(miles / knots * 3600f);
                    Label(RIGHT_X, ROW_TIME, Mathf.Min(seconds / 60, 999).ToString("00") + ":" + (seconds % 60).ToString("00"), 0f);
                }
            }
            Label(RIGHT_X, ROW_POINT, Mathf.RoundToInt(miles).ToString("000") + ">" + av.point.ToString("00"), 0f);
            FcStation station = av.TunedTacan();
            if (station != null)
            {
                Vector3 to = station.Beacon() - origin;
                to.y = 0f;
                Label(-7f, -11.6f, Miles(to.magnitude / 1852f) + " TCN" + (Mathf.RoundToInt(FcMath.Heading(to)) % 360).ToString("000"), 0f);
            }
        }

        public static string Miles(float miles)
        {
            int tenths = Mathf.RoundToInt(miles * 10f);
            return (tenths / 10).ToString("000") + "." + tenths % 10;
        }

        void RepeatLines(FcState state)
        {
            if (av.repeat == 2)
            {
                var lines = av.ded.Lines(state);
                for (int i = 0; i < lines.Count && i < 5; i++) Label(-3.4f, -11f - i * 0.65f, lines[i], 0f);
                return;
            }
            for (int i = 0; i < av.listed.Count && i < 5; i++) Label(-3.4f, -11f - i * 0.65f, av.listed[i].Replace('|', ' '), 0f);
        }

        string ModeWindow(FcState state, string mode, FcFireControl weapons)
        {
            if (av.parkingBrake) return "BRAKES";
            if (state.flaps > 0.05f || state.gear > 0.5f) return "F " + Mathf.RoundToInt(state.flaps * 20f) + (state.gear > 0.5f ? " G" : "");
            if (weapons != null && weapons.Master() != MasterMode.NAV) return mode;
            if (av.Landing()) return "ILS";
            if (av.insReady && !av.nav) return "ALIGN";
            return mode;
        }

        static float TimeToGround(FcState state, float ground)
        {
            float sink = -state.velocity.y;
            if (sink < 1f || state.onGround) return -1f;
            return Mathf.Max(0f, state.position.y - ground) / sink;
        }

        void WarningWords(FcState state, float ground)
        {
            float crash = TimeToGround(state, ground);
            if (crash >= 0f && crash < 8f && state.gear < 0.5f)
            {
                Label(0f, -4.5f, "FLYUP");
                Line(-1.2f, -1.2f, 1.2f, 1.2f);
                Line(-1.2f, 1.2f, 1.2f, -1.2f);
                return;
            }
            if (FcWorld.Now % 0.5f > 0.3f) return;
            if (av.flcsWarn || !state.onGround && state.engine != EngineState.Running) Label(0f, -4.5f, "WARN");
            if (av.fuelWarn) Label(0f, -5.4f, "FUEL");
        }

        void AlignWord()
        {
            if (!av.insReady || av.insFull && FcWorld.Now % 0.8f > 0.45f) return;
            Label(0f, -3.6f, "ALIGN");
        }

        void Reticle()
        {
            Glass();
            float down = -av.depression * 0.0573f / size, radius = 1.4f / size;
            Ring(0f, down, radius, 24);
            Ring(0f, down, 0.1f, 6);
            Line(-radius - 0.5f, down, -radius, down);
            Line(radius, down, radius + 0.5f, down);
            Line(0f, down - radius - 0.5f, 0f, down - radius);
            Line(0f, down + radius, 0f, down + radius + 0.5f);
            Label(-4.2f, -12.2f, av.depression.ToString());
        }

        string ModeText(FcFireControl weapons, Loadout loadout)
        {
            MasterMode master = weapons.Master();
            if (master == MasterMode.NAV) return "NAV";
            if (master == MasterMode.DGFT) return "DGFT";
            if (master == MasterMode.AG)
            {
                if (weapons.delivery == Delivery.STRF) return "STRF";
                if (weapons.Maverick()) return Seekers[(int)weapons.maverick.mode];
                if (weapons.Harm()) return weapons.harm.mode == HarmMode.POS ? "POS" : "HAS";
                return weapons.delivery == Delivery.CCRP ? "CCRP" : "CCIP";
            }
            if (master == MasterMode.AA && weapons.aaGun) return GunSight == 1 ? "SNAP" : "EEGS";
            WeaponData missile = weapons.MissileData();
            if (missile == null || loadout == null) return "AAM";
            string kind = missile.Kind == WeaponKind.IrMissile ? missile.seekerGimbal > 60f ? "HOB" : "SRM" : "MRM";
            return loadout.Count(combat, missile.id) + " " + kind;
        }

        /// <summary>A direction from the aircraft, held at the edge of the glass. false if it had to be held</summary>
        bool Place(Vector3 way, out float x, out float y)
        {
            way.Normalize();
            if (!OnGlass(way, out x, out y))
            {
                float aside = Vector3.Dot(way, right), above = Vector3.Dot(way, up);
                float length = Mathf.Max(0.001f, Mathf.Sqrt(aside * aside + above * above));
                x = aside / length * 40f;
                y = above / length * 40f;
            }
            float hx = Mathf.Clamp(x, -GlassHalf() + 1f, GlassHalf() - 1f), hy = Mathf.Clamp(y, GlassBottom() + 1f, GlassTop() - 0.5f);
            bool inside = hx == x && hy == y;
            x = hx; y = hy;
            return inside;
        }

        void Weapons(FcState state, FcFireControl weapons, Loadout loadout)
        {
            Glass();
            float now = FcWorld.Now;
            MasterMode master = weapons.Master();
            if (master != MasterMode.NAV && weapons.Gun() && loadout != null) Label(-6.9f, -12.9f, (loadout.rounds / 10) + " GUN", 0f);
            FcTrack bug = weapons.radar.Bugged();
            if (bug != null)
            {
                Vector3 way = bug.At(now) - state.position;
                float range = way.magnitude;
                if (Place(way, out float x, out float y)) Box(x, y, 0.8f, 0.8f);
                else
                {
                    float length = Mathf.Max(0.001f, Mathf.Sqrt(x * x + y * y));
                    Line(x / length, y / length, x / length * 4f, y / length * 4f);
                    Label(x / length * 5f, y / length * 5f, Mathf.RoundToInt(Vector3.Angle(way, forward)).ToString());
                }
                int closing = Mathf.RoundToInt(Vector3.Dot(state.velocity - bug.velocity, way / Mathf.Max(1f, range)) * KNOTS);
                ranged = true;
                Label(RIGHT_X, ROW_RANGE, "F " + Distance(range), 0f);
                Label(RIGHT_X, ROW_TIME, closing.ToString(), 0f);
            }
            else if (!state.onGround && weapons.radar.IsCombatMode())
            {
                if (weapons.radar.mode == RadarMode.ACM60) Line(0f, -1f, 0f, GlassBottom());
                else if (weapons.radar.mode == RadarMode.BORE) Ring(0f, -3f, 1.5f, 16);
            }
            if (weapons.Missiles()) MissileSight(state, weapons, loadout, bug);
            Timers(weapons);
            if (weapons.Gun()) GunSightDraw(weapons, master);
            if (weapons.Bombs() && av.nav) BombSight(state, weapons);
            if (weapons.Maverick()) MaverickSight(weapons);
            if (weapons.Harm()) HarmSight(weapons);
            if (weapons.laserArm && (!weapons.lasing || FcWorld.Now % 0.4f < 0.25f)) Label(-6.9f, ROW_MORE, "L", 0f);
        }

        static string Distance(float metres) =>
            metres > 1852f ? "F " + (metres / 1852f).ToString("F1") : "F " + Mathf.RoundToInt(metres * FEET / 100f) + "00";

        void MissileSight(FcState state, FcFireControl weapons, Loadout loadout, FcTrack bug)
        {
            WeaponData missile = weapons.MissileData();
            if (missile == null || loadout == null || loadout.Count(combat, missile.id) == 0) return;
            float now = FcWorld.Now;
            if (missile.Kind == WeaponKind.IrMissile)
            {
                float x = 0f, y = -3f, s = 0.6f;
                FcTarget locked = FcContacts.Find(weapons.seeker);
                if (locked != null) { Place(locked.At(now) - state.position, out x, out y); s = 1f; }
                Line(x - s, y, x, y + s); Line(x, y + s, x + s, y); Line(x + s, y, x, y - s); Line(x, y - s, x - s, y);
            }
            else Ring(0f, -6f, 4f, 32);
            if (bug == null || weapons.rangeMax <= 0f) return;
            Vector3 to = bug.At(now) - state.position;
            float range = to.magnitude;
            Vector3 sight = to / Mathf.Max(1f, range);
            int closing = Mathf.RoundToInt(Vector3.Dot(state.velocity - bug.velocity, sight) * KNOTS);
            float loft = Loft(state, weapons, range);
            if (missile.Kind != WeaponKind.IrMissile) SteeringCircle(weapons, range, sight, loft);
            LaunchZone(weapons, range, closing, loft);
            bool launch = weapons.arm && range < weapons.rangeMax && range > weapons.rangeMin;
            if (launch && (range < weapons.rangeEscape || now % 0.5f < 0.25f)) Label(0f, -10.7f, "SHOOT");
        }

        static float Loft(FcState state, FcFireControl weapons, float range)
        {
            if (range <= weapons.rangeEscape || weapons.rangeMax <= weapons.rangeEscape) return 0f;
            float share = Mathf.Clamp((range - weapons.rangeEscape) / (weapons.rangeMax - weapons.rangeEscape), 0f, 1.5f);
            float high = Mathf.Clamp01(FcMath.AboveSea(state.position.y) / 12000f);
            return share * 25f * (1f - high * 0.5f);
        }

        void SteeringCircle(FcFireControl weapons, float range, Vector3 sight, float loft)
        {
            float s = 1f;
            if (weapons.rangeEscape > weapons.rangeMin && range < weapons.rangeEscape)
                s = Mathf.Clamp((range - weapons.rangeMin) / (weapons.rangeEscape - weapons.rangeMin), 0.25f, 1f);
            float radius = 4f * s, cx = 0f, cy = -6f + 4f - radius;
            Ring(cx, cy, radius, 32);
            Vector3 raised = (sight + Vector3.up * Mathf.Tan(loft * Mathf.Deg2Rad)).normalized;
            if (!OnGlass(raised, out float x, out float y)) return;
            float dx = x / 6f * radius, dy = y / 6f * radius, length = Mathf.Sqrt(dx * dx + dy * dy);
            if (length > radius) { dx *= radius / length; dy *= radius / length; }
            Ring(cx + dx, cy + dy, 0.25f, 8);
            Ring(cx + dx, cy + dy, 0.1f, 6);
        }

        void LaunchZone(FcFireControl weapons, float range, int closing, float loft)
        {
            float t = TAPE_Y + 3f, b = TAPE_Y - 3f, scale = weapons.rangeMax * 1.2f, side = TAPE_X - 2.2f, width = 0.7f;
            float yMin = b + (t - b) * weapons.rangeMin / scale, yEscape = b + (t - b) * weapons.rangeEscape / scale, yMax = b + (t - b) * weapons.rangeMax / scale;
            Line(side, b, side + width, b);
            Line(side, b, side, yMin);
            Line(side, yMin, side + width, yMin);
            Line(side + width, yMin, side + width, yEscape);
            Line(side + width, yEscape, side, yEscape);
            Line(side, yMin, side, yMax);
            Line(side, yMax, side + width, yMax);
            Line(side, t, side + width, t + 0.2f);
            Line(side + width, t + 0.2f, side + width, t - 0.2f);
            Line(side + width, t - 0.2f, side, t);
            float at = b + (t - b) * Mathf.Clamp01(range / scale);
            Line(side - 0.8f, at + 0.35f, side - 0.1f, at);
            Line(side - 0.8f, at - 0.35f, side - 0.1f, at);
            Label(side - 0.9f, at, (closing < 0 ? "" : "+") + closing, 1f);
            if (range > scale * 1.25f) Label(side + width * 0.5f, t + 0.8f, ((int)weapons.radar.ScaleMiles()).ToString());
            else if (loft >= 1f) Label(side + width * 0.5f, t + 0.8f, Mathf.RoundToInt(loft) + "°");
        }

        void Timers(FcFireControl weapons)
        {
            float active, impact, pole;
            FcFlyout flyout = weapons.MissileOfInterest();
            if (flyout != null) { active = flyout.toActive; impact = flyout.toImpact; pole = flyout.pole; }
            else
            {
                if (!weapons.Missiles() || weapons.rangeMax <= 0f) return;
                active = weapons.preActive; impact = weapons.preImpact; pole = weapons.prePole;
            }
            string miles = (pole / 1852f).ToString("F1");
            if (active > 0f) Label(RIGHT_X, ROW_MORE, "A" + Mathf.RoundToInt(active) + "  M " + miles, 0f);
            else if (impact >= 0f) Label(RIGHT_X, ROW_MORE, "T" + Mathf.RoundToInt(impact) + "  F " + miles, 0f);
        }

        void GunSightDraw(FcFireControl weapons, MasterMode master)
        {
            float x, y;
            if (master == MasterMode.AG)
            {
                if (!weapons.impact || !Place(weapons.impactPoint - origin, out x, out y)) return;
                Ring(x, y, 2f, 24);
                Ring(x, y, 0.15f, 6);
                float slant = Vector3.Distance(weapons.impactPoint, origin);
                RangeArc(x, y, 1.7f, slant * FEET / 12000f);
                ranged = true;
                Label(RIGHT_X, ROW_RANGE, Distance(slant), 0f);
                return;
            }
            float lastX = 0f, lastY = 0f, lastHalf = 0f;
            for (int i = 0; i < weapons.funnelCount; i++)
            {
                Vector3 way = weapons.funnel[i] - origin;
                float distance = way.magnitude;
                if (!OnGlass(way / Mathf.Max(0.01f, distance), out x, out y)) break;
                float half = Mathf.Atan2(5.5f, distance) * Mathf.Rad2Deg;
                if (i > 0)
                {
                    if (GunSight == 0)
                    {
                        Line(lastX - lastHalf, lastY, x - half, y);
                        Line(lastX + lastHalf, lastY, x + half, y);
                    }
                    else Line(lastX, lastY, x, y);
                }
                if (GunSight == 1 && i % 2 == 1) Line(x - 0.3f, y, x + 0.3f, y);
                lastX = x; lastY = y; lastHalf = half;
            }
            if (!weapons.pipper || !Place(weapons.pipperPoint - origin, out x, out y)) return;
            Ring(x, y, 0.8f, 16);
            Ring(x, y, 0.12f, 6);
            FcTrack bug = weapons.radar.Bugged();
            if (bug == null) return;
            RangeArc(x, y, 1f, Vector3.Distance(bug.At(FcWorld.Now), origin) * FEET / 12000f);
            float reach = Mathf.PI * 0.5f - 3000f / 12000f * Mathf.PI * 2f;
            Line(x + Mathf.Cos(reach), y + Mathf.Sin(reach), x + 1.4f * Mathf.Cos(reach), y + 1.4f * Mathf.Sin(reach));
        }

        void RangeArc(float x, float y, float r, float share)
        {
            int pieces = Mathf.CeilToInt(Mathf.Clamp01(share) * 24f);
            const float step = Mathf.PI * 2f / 24f;
            for (int i = 0; i < pieces; i++)
            {
                float a = Mathf.PI * 0.5f - i * step, b = a - step;
                Line(x + r * Mathf.Cos(a), y + r * Mathf.Sin(a), x + r * Mathf.Cos(b), y + r * Mathf.Sin(b));
            }
        }

        void MaverickSight(FcFireControl weapons)
        {
            FcMaverickSight seeker = weapons.maverick;
            if (!seeker.on) return;
            Place(seeker.point - origin, out float x, out float y);
            Line(x - 0.9f, y, x - 0.3f, y); Line(x + 0.3f, y, x + 0.9f, y);
            Line(x, y - 0.9f, x, y - 0.3f); Line(x, y + 0.3f, x, y + 0.9f);
            if (seeker.locked) Box(x, y, 0.9f, 0.9f);
            ranged = true;
            Label(RIGHT_X, ROW_RANGE, Distance(seeker.range), 0f);
            if (seeker.Ready() && seeker.inRange) Label(0f, -10.7f, "IN RNG");
            if (seeker.rangeMax <= 0f) return;
            float t = TAPE_Y + 3f, b = TAPE_Y - 3f, most = Mathf.Max(seeker.range, seeker.rangeMax) * 1.1f, side = TAPE_X - 1.4f;
            Line(side, b, side, t);
            float yMax = b + (t - b) * seeker.rangeMax / most, yMin = b + (t - b) * FcMaverickSight.RANGE_MIN / most;
            Line(side - 0.7f, yMax, side, yMax);
            Line(side - 0.7f, yMin, side, yMin);
            Line(side - 0.7f, yMin, side - 0.7f, yMax);
            float at = b + (t - b) * Mathf.Clamp01(seeker.range / most);
            Line(side - 1.6f, at + 0.4f, side - 0.9f, at);
            Line(side - 1.6f, at - 0.4f, side - 0.9f, at);
        }

        void HarmSight(FcFireControl weapons)
        {
            FcHarmSight harm = weapons.harm;
            FcTarget chosen = harm.Chosen();
            Vector3 at;
            if (harm.mode == HarmMode.HAS && chosen != null) at = chosen.At(FcWorld.Now);
            else if (harm.mode == HarmMode.POS && weapons.designated) at = weapons.target;
            else return;
            Place(at - origin, out float x, out float y);
            Box(x, y, 0.8f, 0.8f);
            ranged = true;
            Label(RIGHT_X, ROW_RANGE, Distance(harm.range), 0f);
            if (harm.inRange) Label(0f, -10.7f, "IN RNG");
        }

        void BombSight(FcState state, FcFireControl weapons)
        {
            if (!OnGlass(state.velocity.normalized, out float fx, out float fy)) return;
            fx = Mathf.Clamp(fx, -6f, 6f);
            fy = Mathf.Clamp(fy, -11f, 1f);
            float x, y;
            if (weapons.delivery == Delivery.CCIP)
            {
                if (!weapons.impact) return;
                bool inside = Place(weapons.impactPoint - origin, out x, out y);
                Line(fx, fy - 0.4f, x, y);
                Ring(x, y, 0.5f, 12);
                Ring(x, y, 0.08f, 6);
                if (!inside) Line(x - 1f, y + 1.2f, x + 1f, y + 1.2f);
                ranged = true;
                Label(RIGHT_X, ROW_RANGE, Distance(Vector3.Distance(weapons.impactPoint, origin)), 0f);
                return;
            }
            if (!weapons.designated) return;
            if (Place(weapons.target - origin, out x, out y)) { Box(x, y, 0.7f, 0.7f); Ring(x, y, 0.1f, 6); }
            float line = Mathf.Clamp(fx + weapons.steer, -9f, 9f);
            Line(line, GlassBottom() + 2f, line, GlassTop() - 0.5f);
            if (weapons.inZone) Label(0f, -10.7f, "IN RNG");
            if (weapons.toRelease < 0f) return;
            float cue = fy + Mathf.Clamp(weapons.toRelease, 0f, 10f) * 0.6f;
            Line(line - 1.2f, cue, line + 1.2f, cue);
            Label(RIGHT_X, ROW_MORE, "TREL " + Mathf.RoundToInt(weapons.toRelease), 0f);
        }
    }
}
