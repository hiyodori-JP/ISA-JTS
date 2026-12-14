// Ported from ISA Flight Core (ISA_FC_Radar.c, ISA_FC_RadarImage.c). GPL-3.0-or-later.
using System.Collections.Generic;
using ISA.Core;
using UnityEngine;

namespace ISA.Air
{
    public enum RadarMode { RWS, TWS, VS, ACM20, ACM60, BORE, GM, SAR, GMT, SEA, AGR }

    /// <summary>A return or a track</summary>
    public class FcTrack
    {
        public int id;
        public Vector3 position, velocity, forward;
        public int flags, hits;
        public float painted;
        public Vector3 At(float now) => position + velocity * (now - painted);
    }

    /// <summary>
    /// 火器管制レーダー(AN/APG-68(V)9 相当)。機械式アンテナ: ビームが通ったときだけ目標が更新され、見下ろしではゆっくり近づく/遠ざかる目標はノッチに消える。
    /// 最適化: 航跡は id の辞書で引く(線形探索なし)、地図・SAR 画像は配列。
    /// </summary>
    public class FcRadar
    {
        public const float MILE = 1852f;
        const float BAR_SPACING = 2.2f, BEAM_HALF = 1.6f, BAR_HALF = 2.4f, MOVING = 4f, STALE_LOCK = 2f, DWELL = 1f;
        static readonly int[] Scales = { 5, 10, 20, 40, 80, 160 };

        readonly RadarData data;
        public RadarMode mode = RadarMode.RWS;
        public bool radiating;
        public int scale = 2;
        public int azimuth = 60;
        public int bars = 4;
        public float elevation;
        public float cursorAzimuth;
        public float cursorRange = 0.5f;
        public float antennaAzimuth, antennaElevation;
        int direction = 1, bar;

        public readonly List<FcTrack> tracks = new List<FcTrack>();
        readonly Dictionary<int, FcTrack> byId = new Dictionary<int, FcTrack>();
        public int bug;          // the target of interest
        public bool single;      // single target track (or a locked ground target)
        float dwell, acmWait;
        int rejected;
        float rejectedUntil;

        public readonly FcGroundMap map = new FcGroundMap();
        public readonly FcSarPatch sar = new FcSarPatch();
        public bool image;
        public float patchX, patchY;
        bool patchWanted;

        FcState own;
        float now;

        public FcRadar(RadarData data)
        {
            this.data = data;
            WorldSpace.OriginShifted += Shift;
        }

        void Shift(Vector3 d)
        {
            foreach (var t in tracks) t.position += d;
            sar.Shift(d);
        }

        public bool IsAirMode() => mode <= RadarMode.BORE;
        public bool IsGroundMode() => mode >= RadarMode.GM && mode <= RadarMode.SEA;
        public bool IsVelocityPicture() => mode == RadarMode.VS && !single;
        public bool IsCombatMode() => mode >= RadarMode.ACM20 && mode <= RadarMode.BORE;

        /// <summary>Closing speed of a track [m/s]</summary>
        public float Closure(FcTrack t)
        {
            Vector3 sight = (t.At(now) - own.position).normalized;
            return Vector3.Dot(own.velocity - t.velocity, sight);
        }

        public float ScaleMiles() => IsCombatMode() && mode != RadarMode.BORE ? 10f : Scales[Mathf.Clamp(scale, 0, 5)];

        /// <summary>Half width of the scan now [deg]: narrowed onto the target in track while scan</summary>
        public int Azimuth()
        {
            if (mode == RadarMode.TWS && bug != 0) return 25;
            if (bug != 0 && mode == RadarMode.RWS) return 30;
            return azimuth;
        }

        public int Bars()
        {
            if (IsGroundMode()) return 1;
            if (mode == RadarMode.TWS && bug != 0) return 3;
            return bars;
        }

        public float ScanCentre()
        {
            int half = Azimuth();
            if (half >= 60) return 0f;
            float centre = cursorAzimuth;
            FcTrack b = Find(bug);
            if (b != null && mode == RadarMode.TWS) { Angles(own, b.At(now) - own.position, false, out centre, out _); }
            return Mathf.Clamp(centre, -60 + half, 60 - half);
        }

        public FcTrack Find(int id) => id != 0 && byId.TryGetValue(id, out FcTrack t) ? t : null;
        public FcTrack Bugged() => Find(bug);

        /// <summary>Azimuth and elevation of a direction [deg]. Body: from the nose; else from the heading and the horizon</summary>
        public static void Angles(FcState own, Vector3 way, bool body, out float az, out float el)
        {
            if (body)
            {
                float x = Vector3.Dot(way, own.right), y = Vector3.Dot(way, own.up), z = Vector3.Dot(way, own.forward);
                az = Mathf.Atan2(x, z) * Mathf.Rad2Deg;
                el = Mathf.Atan2(y, Mathf.Sqrt(x * x + z * z)) * Mathf.Rad2Deg;
                return;
            }
            Vector3 ahead = Level(own);
            Vector3 aside = new Vector3(ahead.z, 0f, -ahead.x);
            float right = Vector3.Dot(way, aside), forth = Vector3.Dot(way, ahead);
            az = Mathf.Atan2(right, forth) * Mathf.Rad2Deg;
            el = Mathf.Atan2(way.y, Mathf.Sqrt(right * right + forth * forth)) * Mathf.Rad2Deg;
        }

        /// <summary>The heading as a level direction</summary>
        public static Vector3 Level(FcState own)
        {
            Vector3 ahead = new Vector3(own.forward.x, 0f, own.forward.z);
            if (ahead.sqrMagnitude < 0.0004f) ahead = new Vector3(own.up.x, 0f, own.up.z) * -FcMath.Sign(own.forward.y);
            return ahead.normalized;
        }

        /// <summary>Can the beam see it at all, wherever it is pointed now: antenna travel, range and the ground behind</summary>
        bool Detectable(FcTarget target, bool certain)
        {
            Vector3 way = target.At(now) - own.position;
            float range = way.magnitude;
            Angles(own, way, true, out float az, out float el);
            if (Mathf.Abs(az) > data.gimbal || Mathf.Abs(el) > data.gimbal) return false;
            float speed = target.velocity.magnitude;
            if (IsGroundMode())
            {
                if (target.IsAir() || range > ScaleMiles() * MILE * 1.05f) return false;
                if (mode == RadarMode.SEA) return FcWorld.IsWater(target.position);
                if (mode == RadarMode.GMT) return speed >= MOVING;
                return speed < MOVING;
            }
            if (!target.IsAir()) return false;
            float limit = data.detectRange * MILE * Mathf.Pow(Mathf.Max(0.1f, target.Section()) / 5f, 0.25f);
            if (target.IsJamming()) limit *= FcEcm.BURN_THROUGH;
            Vector3 sight = way / Mathf.Max(1f, range);
            float coming = -Vector3.Dot(target.velocity, sight);
            float clutter = data.clutterSpeed / 1.94384f;
            if (mode == RadarMode.VS && !single)
            {
                if (coming < clutter) return false;
                limit *= 1.3f;
            }
            else if (coming < 0f) limit *= 0.7f;
            if (sight.y < -0.02f)
            {
                limit *= data.lookDown;
                if (Mathf.Abs(Vector3.Dot(target.velocity, sight)) < clutter) return false;
            }
            if (certain) return range < limit * 1.1f;
            return range < limit * (0.8f + 0.3f * Random.value);
        }

        /// <summary>The beam has passed over it</summary>
        void Paint(FcTarget target)
        {
            FcTrack t = Find(target.id);
            if (t == null)
            {
                if (mode == RadarMode.TWS && tracks.Count >= data.tracks) return;
                t = new FcTrack { id = target.id };
                tracks.Add(t);
                byId[t.id] = t;
            }
            t.position = target.At(now);
            t.velocity = target.velocity;
            t.forward = target.forward;
            t.flags = target.flags;
            t.painted = now;
            t.hits++;
        }

        public void Update(FcState state, float dt, bool radiate)
        {
            own = state;
            now = FcWorld.Now;
            radiating = radiate && mode != RadarMode.AGR;
            if (!radiating) { Clear(); return; }
            if (mode == RadarMode.SAR) TakeImage();
            else if (single) Hold();
            else if (IsCombatMode()) Acquire(dt);
            else Sweep(dt);
            Age();
            Bump();
        }

        /// <summary>Synthetic aperture: a patch is taken where the map cursor stood</summary>
        void TakeImage()
        {
            if (patchWanted)
            {
                patchWanted = false;
                image = false;
                float a = cursorAzimuth * Mathf.Deg2Rad;
                Vector3 ahead = Level(own);
                Vector3 aside = new Vector3(ahead.z, 0f, -ahead.x);
                float range = cursorRange * ScaleMiles() * MILE;
                Vector3 centre = own.position + ahead * (Mathf.Cos(a) * range) + aside * (Mathf.Sin(a) * range);
                centre.y = FcWorld.Surface(centre);
                if (Mathf.Abs(cursorAzimuth) < FcSarPatch.BLIND) return;
                sar.Start(centre, own.position);
                image = true;
                patchX = patchY = 0f;
            }
            if (!image) return;
            if (!sar.Done()) sar.Build();
            Angles(own, sar.centre - own.position, false, out float az, out float el);
            antennaAzimuth = Mathf.Clamp(az, -data.gimbal, data.gimbal);
            antennaElevation = el;
        }

        public Vector3 PatchPoint()
        {
            Vector3 at = sar.Point(patchX, patchY);
            at.y = FcWorld.Surface(at);
            return at;
        }

        /// <summary>A new image where the cursor of the old one is</summary>
        public void Retake()
        {
            if (mode != RadarMode.SAR || !image || own == null) return;
            Vector3 way = PatchPoint() - own.position;
            Angles(own, way, false, out float az, out _);
            cursorAzimuth = Mathf.Clamp(az, -60f, 60f);
            cursorRange = Mathf.Clamp(Mathf.Sqrt(way.x * way.x + way.z * way.z) / (ScaleMiles() * MILE), 0.04f, 1f);
            patchWanted = true;
        }

        /// <summary>Single target track: the antenna stays on it</summary>
        void Hold()
        {
            FcTrack t = Find(bug);
            if (t == null) { Release(); return; }
            FcTarget target = FcContacts.Find(bug);
            bool seen = target != null && (Detectable(target, true) || !IsAirMode() && !target.IsAir());
            if (seen) Paint(target);
            else if (now - t.painted > STALE_LOCK) { Release(); return; }
            Angles(own, t.At(now) - own.position, false, out antennaAzimuth, out antennaElevation);
        }

        /// <summary>Air combat modes: a small volume close ahead, the first one found is locked</summary>
        void Acquire(float dt)
        {
            float half = 15f, low = -16f, high = 4f;
            if (mode == RadarMode.ACM60) { half = 5f; low = -7f; high = 53f; }
            if (mode == RadarMode.BORE) { antennaAzimuth = 0f; antennaElevation = -3f; }
            else
            {
                float phase = now * 3f;
                antennaAzimuth = Mathf.Sin(phase * 4f) * half;
                antennaElevation = low + (high - low) * (0.5f + 0.5f * Mathf.Sin(phase));
            }
            acmWait += dt;
            if (acmWait < 0.6f) return;
            FcTarget best = null;
            float nearest = ScaleMiles() * MILE;
            foreach (var target in FcContacts.Targets)
            {
                if (target.id == rejected && now < rejectedUntil) continue;
                Vector3 way = target.At(now) - own.position;
                float range = way.magnitude;
                if (range >= nearest) continue;
                Angles(own, way, true, out float az, out float el);
                bool inside = mode == RadarMode.BORE ? Mathf.Abs(az) < 3f && Mathf.Abs(el + 3f) < 3f : Mathf.Abs(az) < half && el > low && el < high;
                if (!inside || !Detectable(target, true)) continue;
                best = target; nearest = range;
            }
            if (best == null) return;
            Paint(best);
            bug = best.id;
            single = true;
        }

        /// <summary>Search: the antenna goes to and fro, a bar at a time</summary>
        void Sweep(float dt)
        {
            float half = Azimuth();
            float centre = ScanCentre();
            int nBars = Bars();
            bool ground = IsGroundMode();
            float el0 = elevation;
            FcTrack b = Find(bug);
            if (b != null && mode == RadarMode.TWS) Angles(own, b.At(now) - own.position, false, out _, out el0);

            float before = Mathf.Clamp(antennaAzimuth, centre - half, centre + half);
            float after = before + direction * data.scanSpeed * dt;
            if (after >= centre + half || after <= centre - half)
            {
                after = Mathf.Clamp(after, centre - half, centre + half);
                direction = -direction;
                bar++;
            }
            bar %= nBars;
            antennaAzimuth = after;
            antennaElevation = el0 + (bar - (nBars - 1) * 0.5f) * BAR_SPACING;

            float from = Mathf.Min(before, after) - BEAM_HALF;
            float to = Mathf.Max(before, after) + BEAM_HALF;
            if (ground) map.Paint(own.position, Level(own), ScaleMiles() * MILE, from, to);
            foreach (var target in FcContacts.Targets)
            {
                Angles(own, target.At(now) - own.position, false, out float az, out float el);
                if (az < from || az > to) continue;
                if (!ground && Mathf.Abs(el - antennaElevation) > BAR_HALF) continue;
                FcTrack known = Find(target.id);
                if (known != null && now - known.painted < 0.4f) continue;
                if (Detectable(target, false)) Paint(target);
            }
            // situation awareness: between the bars a look at the target of interest
            if (mode != RadarMode.TWS && bug != 0)
            {
                dwell -= dt;
                FcTarget held = FcContacts.Find(bug);
                if (dwell <= 0f && held != null && Detectable(held, true)) { dwell = DWELL; Paint(held); }
            }
        }

        void Age()
        {
            float memory = data.trackMemory;
            if (mode == RadarMode.RWS || mode == RadarMode.VS || IsGroundMode())
                memory = Mathf.Max(3f, Azimuth() * 2f * Bars() / data.scanSpeed * 2f);
            for (int i = tracks.Count - 1; i >= 0; i--)
            {
                FcTrack t = tracks[i];
                float keep = t.id == bug ? Mathf.Min(data.trackMemory, Mathf.Max(memory, 4f)) : memory;
                if (now - t.painted <= keep) continue;
                if (t.id == bug) Release();
                byId.Remove(t.id);
                tracks.RemoveAt(i);
            }
        }

        /// <summary>The range scale follows the target of interest, and close in it is taken into single target track</summary>
        void Bump()
        {
            FcTrack b = Find(bug);
            if (b == null) { single = false; return; }
            float miles = Vector3.Distance(b.At(now), own.position) / MILE;
            if (miles > ScaleMiles() * 0.9f && scale < 5) scale++;
            else if (miles < ScaleMiles() * 0.4f && scale > 0) scale--;
            if (!single && mode == RadarMode.RWS && miles < 3f) single = true;
        }

        public void Clear()
        {
            tracks.Clear();
            byId.Clear();
            Release();
        }

        public void Release()
        {
            bug = 0;
            single = false;
            acmWait = 0f;
        }

        public void SetMode(RadarMode m)
        {
            if (m == mode) return;
            bool air = IsAirMode();
            mode = m;
            if (air != IsAirMode() || !IsAirMode()) Clear();
            if (m == RadarMode.VS && !single) Release();
            if (!IsAirMode()) scale = Mathf.Clamp(scale, 1, 5);
            map.Clear();
            image = false;
            patchWanted = m == RadarMode.SAR;
        }

        FcTrack UnderCursor()
        {
            if (own == null) return null;
            FcTrack best = null;
            float nearest = 0.12f;
            foreach (var t in tracks)
            {
                Vector3 way = t.At(now) - own.position;
                Angles(own, way, false, out float az, out _);
                float dx = (az - cursorAzimuth) / 120f;
                float dy = IsVelocityPicture() ? Closure(t) * 1.94384f / 1200f - cursorRange : way.magnitude / (ScaleMiles() * MILE) - cursorRange;
                float off = Mathf.Sqrt(dx * dx + dy * dy);
                if (off < nearest) { best = t; nearest = off; }
            }
            return best;
        }

        /// <summary>Target management forward. false if there was nothing to take</summary>
        public bool Designate()
        {
            if (!radiating || mode == RadarMode.SAR) return false;
            if (IsCombatMode()) { SetMode(RadarMode.BORE); return true; }
            FcTrack t = UnderCursor();
            FcTrack b = Find(bug);
            if (b != null && (t == null || t == b)) { single = true; return true; }
            if (t == null) return false;
            bug = t.id;
            single = IsGroundMode() || mode == RadarMode.VS;
            dwell = 0f;
            return true;
        }

        /// <summary>Target management aft</summary>
        public void Reject()
        {
            if (IsCombatMode()) { rejected = bug; rejectedUntil = now + 3f; Clear(); return; }
            if (single && mode == RadarMode.VS) Release();
            else if (single && IsAirMode()) single = false;
            else if (bug != 0) Release();
            else { tracks.Clear(); byId.Clear(); }
        }

        /// <summary>Target management right: the next track by range becomes the one of interest</summary>
        public void Step()
        {
            if (!radiating || single || mode == RadarMode.VS) return;
            float after = -1f;
            FcTrack b = Find(bug);
            if (b != null) after = Vector3.Distance(b.At(now), own.position);
            FcTrack next = null, first = null;
            float nextRange = 1e7f, firstRange = 1e7f;
            foreach (var t in tracks)
            {
                if (mode == RadarMode.TWS && t.hits < 2) continue;
                float range = Vector3.Distance(t.At(now), own.position);
                if (range < firstRange) { first = t; firstRange = range; }
                if (range > after && range < nextRange) { next = t; nextRange = range; }
            }
            if (next == null) next = first;
            if (next != null) bug = next.id;
        }

        /// <summary>dx -1..1 azimuth, dy -1..1 range</summary>
        public void Slew(float dx, float dy, float dt)
        {
            if (mode == RadarMode.SAR)
            {
                patchX = Mathf.Clamp(patchX + dx * 0.35f * dt, -0.5f, 0.5f);
                patchY = Mathf.Clamp(patchY + dy * 0.35f * dt, -0.5f, 0.5f);
                return;
            }
            cursorAzimuth = Mathf.Clamp(cursorAzimuth + dx * 40f * dt, -60f, 60f);
            cursorRange += dy * 0.5f * dt;
            if (cursorRange > 1f)
            {
                cursorRange = 1f;
                if (scale < 5 && !IsVelocityPicture()) { scale++; cursorRange = 0.55f; }
            }
            else if (cursorRange < 0.04f)
            {
                cursorRange = 0.04f;
                if (scale > 0 && (IsAirMode() || scale > 1) && !IsVelocityPicture()) { scale--; cursorRange = 0.9f; }
            }
        }

        public void Tilt(float dy, float dt) => elevation = Mathf.Clamp(elevation + dy * 8f * dt, -30f, 30f);
        public void StepScale(int way) => scale = Mathf.Clamp(scale + way, 0, 5);
        public void CycleAzimuth() => azimuth = azimuth == 60 ? 30 : azimuth == 30 ? 10 : 60;
        public void CycleBars() => bars = bars == 4 ? 2 : bars == 2 ? 1 : 4;

        /// <summary>Heights [ft above the sea] the scan covers at the cursor</summary>
        public void CursorCoverage(float sea, out float low, out float high)
        {
            low = high = 0f;
            if (own == null) return;
            float range = cursorRange * ScaleMiles() * MILE;
            float half = (Bars() - 1) * 0.5f * BAR_SPACING + BAR_HALF;
            float o = own.position.y - sea;
            low = (o + range * Mathf.Tan((elevation - half) * Mathf.Deg2Rad)) * 3.28084f;
            high = (o + range * Mathf.Tan((elevation + half) * Mathf.Deg2Rad)) * 3.28084f;
        }
    }

    /// <summary>The map of the sweeping beam, from the height of the terrain with the shadows a beam would leave</summary>
    public class FcGroundMap
    {
        public const int COLUMNS = 40, RANGES = 32;
        public readonly float[] cells = new float[COLUMNS * RANGES];
        float reach;

        public void Clear() => System.Array.Clear(cells, 0, cells.Length);

        public void Paint(Vector3 own, Vector3 ahead, float newReach, float from, float to)
        {
            if (newReach != reach) { reach = newReach; Clear(); }
            Vector3 aside = new Vector3(ahead.z, 0f, -ahead.x);
            int first = Mathf.Clamp(Mathf.FloorToInt((from + 60f) / 3f), 0, COLUMNS - 1);
            int last = Mathf.Clamp(Mathf.FloorToInt((to + 60f) / 3f), 0, COLUMNS - 1);
            float step = reach / RANGES;
            for (int column = first; column <= last; column++)
            {
                float a = (column * 3f - 58.5f) * Mathf.Deg2Rad;
                Vector3 way = ahead * Mathf.Cos(a) + aside * Mathf.Sin(a);
                float highest = -10f;
                float previous = FcWorld.Surface(own);
                for (int ring = 0; ring < RANGES; ring++)
                {
                    float range = (ring + 0.5f) * step;
                    Vector3 at = own + way * range;
                    float terrain = FcWorld.TerrainHeight(at);
                    float ground = Mathf.Max(terrain, FcWorld.SeaLevel);
                    float angle = (ground - own.y) / range;
                    float brightness = 0.03f;
                    if (angle >= highest)
                    {
                        highest = angle;
                        brightness = terrain < FcWorld.SeaLevel ? 0.05f : Mathf.Clamp((0.38f + (ground - previous) / step * 3f), 0.15f, 1f);
                    }
                    previous = ground;
                    cells[column * RANGES + ring] = brightness;
                }
            }
        }
    }

    /// <summary>The sharp image of a patch (synthetic aperture)</summary>
    public class FcSarPatch
    {
        public const int CELLS = 56;
        public const float SIZE = 1100f, BLIND = 10f;
        const int ROWS_PER_CALL = 2;

        public Vector3 centre, ahead;
        public readonly float[] cells = new float[CELLS * CELLS];
        public int rows;
        Vector3 from;

        public void Shift(Vector3 d) { centre += d; from += d; }

        public void Start(Vector3 c, Vector3 own)
        {
            centre = c; from = own;
            ahead = new Vector3(c.x - own.x, 0f, c.z - own.z).normalized;
            rows = 0;
            System.Array.Clear(cells, 0, cells.Length);
        }

        public bool Done() => rows >= CELLS;

        /// <summary>u -0.5..0.5 to the right, v -0.5..0.5 away</summary>
        public Vector3 Point(float u, float v)
        {
            Vector3 aside = new Vector3(ahead.z, 0f, -ahead.x);
            return centre + aside * (u * SIZE) + ahead * (v * SIZE);
        }

        public void Build()
        {
            for (int n = 0; n < ROWS_PER_CALL && !Done(); n++)
            {
                float v = (rows + 0.5f) / CELLS - 0.5f;
                for (int column = 0; column < CELLS; column++)
                {
                    float u = (column + 0.5f) / CELLS - 0.5f;
                    Vector3 at = Point(u, v);
                    float terrain = FcWorld.TerrainHeight(at);
                    float brightness = 0.06f;
                    if (terrain >= FcWorld.SeaLevel)
                    {
                        Vector3 nearer = at - ahead * (SIZE / CELLS);
                        float slope = (terrain - FcWorld.Surface(nearer)) * CELLS / SIZE;
                        brightness = Mathf.Clamp(0.34f + slope * 2.5f + Random.Range(-0.05f, 0.05f), 0.12f, 0.8f);
                        at.y = terrain + 1f;
                        if (!FcWorld.GroundClear(from, at)) brightness = 0.03f;
                    }
                    cells[rows * CELLS + column] = brightness;
                }
                rows++;
                if (Done()) Objects();
            }
        }

        /// <summary>Buildings, and what stands about, come out bright</summary>
        void Objects()
        {
            Vector3 aside = new Vector3(ahead.z, 0f, -ahead.x);
            float reach = SIZE * 0.71f;
            foreach (var e in WorldEntity.All)
            {
                if (e.category != EntityCategory.Static && e.category != EntityCategory.GroundVehicle) continue;
                Mark(e.transform.position, aside, reach);
            }
            foreach (var t in FcContacts.Targets) if (!t.IsAir()) Mark(t.position, aside, reach);
        }

        void Mark(Vector3 at, Vector3 aside, float reach)
        {
            Vector3 way = at - centre;
            if (way.sqrMagnitude > reach * reach) return;
            int column = Mathf.FloorToInt((Vector3.Dot(way, aside) / SIZE + 0.5f) * CELLS);
            int row = Mathf.FloorToInt((Vector3.Dot(way, ahead) / SIZE + 0.5f) * CELLS);
            if (column >= 0 && column < CELLS && row >= 0 && row < CELLS) cells[row * CELLS + column] = 1f;
        }
    }
}
