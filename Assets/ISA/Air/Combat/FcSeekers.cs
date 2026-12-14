// Ported from ISA Flight Core (ISA_FC_Seekers.c). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>Light and weather the seekers see through. Set by whatever runs the sky; defaults to a clear day.</summary>
    public static class FcWeather
    {
        public static float Rain;     // 0..1
        public static bool Night;
        public static float StartSeconds = 10f * 3600f;  // the time of day the mission starts
        public static float Cloud = 0.4f;             // 0 clear .. 1 overcast
        public static int Preset = -1;                // FcWeatherPreset、-1 なら Cloud と Rain から選ぶ
        public static int Year = System.DateTime.Now.Year, Month = System.DateTime.Now.Month, Day = System.DateTime.Now.Day;
        public static int Clock => (int)((StartSeconds + UnityEngine.Time.time) % 86400f);
    }

    public enum MaverickMode { PRE, VIS, BORE }

    /// <summary>The seeker of an AGM-65: where it looks and what it holds</summary>
    public class FcMaverickSight
    {
        const float REACH = 40000f;
        public const float RANGE_MIN = 900f;

        public MaverickMode mode = MaverickMode.PRE;
        public bool on, narrow, locked;
        public Vector3 point;
        public int lockId;
        int spot = -1;
        bool hasPoint, slewed;
        public float range, rangeMax;
        public bool inRange;
        float zoneNext;
        public string cue = "";
        public Vector3 rail = new Vector3(0f, -1.5f, 0f);
        public bool auto = true;
        float correlate;

        public FcMaverickSight() => ISA.Core.WorldSpace.OriginShifted += d => point += d;

        public float View() => narrow ? 3f : 6f;

        public void Reset() { Break(); hasPoint = false; slewed = false; }
        public void CycleMode() { mode = (MaverickMode)(((int)mode + 1) % 3); Reset(); }
        public void Break() { locked = false; lockId = 0; spot = -1; }
        public void Slaved() { Break(); slewed = false; }
        public bool Ready() => locked;

        public Vector3 SeekerEye(FcState s) => s.position + s.right * rail.x + s.up * rail.y + s.forward * rail.z;

        /// <summary>Automatic handoff: the pod holds a point and the picture of the missile has the same thing in its middle</summary>
        public void Handoff(FcState s, WeaponData w, Vector3 held, Vector3 reference, float dt)
        {
            Vector3 off = OffFrom(s, held, reference);
            if (!auto || w.Seeker != SeekerKind.HeatImage || mode != MaverickMode.PRE || locked || slewed || off.magnitude > 0.3f)
            {
                correlate = 0f;
                return;
            }
            correlate += dt;
            if (correlate >= 1.5f) Lock(s, w);
        }

        static Vector3 Beside(FcState s, Vector3 way, Vector3 off)
        {
            Vector3 right = Vector3.Cross(s.up, way).normalized;
            Vector3 up = Vector3.Cross(way, right);
            return (way + right * Mathf.Tan(off.x * Mathf.Deg2Rad) + up * Mathf.Tan(off.y * Mathf.Deg2Rad)).normalized;
        }

        /// <summary>How far it looks beside the line from the reference point, [deg] right and up</summary>
        public Vector3 OffFrom(FcState s, Vector3 p, Vector3 reference)
        {
            Vector3 way = (p - reference).normalized;
            Vector3 right = Vector3.Cross(s.up, way).normalized;
            Vector3 up = Vector3.Cross(way, right);
            Vector3 seen = Direction(s);
            float ahead = Vector3.Dot(seen, way);
            return new Vector3(Mathf.Atan2(Vector3.Dot(seen, right), ahead) * Mathf.Rad2Deg, Mathf.Atan2(Vector3.Dot(seen, up), ahead) * Mathf.Rad2Deg, 0f);
        }

        public Vector3 Direction(FcState s) => (point - SeekerEye(s)).normalized;

        static Vector3 Bore(FcState s) => (s.forward - s.up * 0.05f).normalized;

        static readonly RaycastHit[] hits = new RaycastHit[8];

        /// <summary>Where a line of sight meets a thing, else ground or water</summary>
        public static Vector3 Ground(Vector3 from, Vector3 way)
        {
            Vector3 end = Terrain(from, way);
            Vector3 start = from + way * 15f;
            float length = Vector3.Distance(start, end);
            if (Vector3.Distance(from, end) <= 15f) return end;
            int n = Physics.RaycastNonAlloc(start, way, hits, length, FcOrdnance.HitMask, QueryTriggerInteraction.Ignore);
            float best = length;
            for (int i = 0; i < n; i++) if (hits[i].distance < best) best = hits[i].distance;
            return start + way * best;
        }

        /// <summary>How far up a cursor may be walked</summary>
        public static float Highest(Vector3 from) => from.y - FcWorld.Surface(from) < 20f ? 0.2f : -0.003f;

        /// <summary>March then bisect onto the surface (heightmap only: no physics)</summary>
        static Vector3 Terrain(Vector3 from, Vector3 way)
        {
            float step = 100f, before = 0f;
            for (float along = step; along < REACH; along += step)
            {
                Vector3 p = from + way * along;
                if (p.y <= FcWorld.Surface(p))
                {
                    float low = before, high = along;
                    for (int i = 0; i < 8; i++)
                    {
                        float middle = (low + high) * 0.5f;
                        Vector3 b = from + way * middle;
                        if (b.y <= FcWorld.Surface(b)) high = middle; else low = middle;
                    }
                    return from + way * high;
                }
                before = along;
                step = Mathf.Min(step * 1.05f, 400f);
            }
            return from + way * 20000f;
        }

        /// <summary>The cursor keys walk it over the ground, which lets go of a lock</summary>
        public void Slew(FcState s, float across, float away, float dt)
        {
            if (!hasPoint || Mathf.Abs(across) < 0.1f && Mathf.Abs(away) < 0.1f) return;
            Break();
            slewed = true;
            float rate = View() * 0.35f * Mathf.Deg2Rad * dt;
            Vector3 way = Direction(s);
            Vector3 right = Vector3.Cross(Vector3.up, way).normalized;
            Vector3 up = Vector3.Cross(way, right);
            way = (way + right * (across * rate) + up * (away * rate)).normalized;
            Vector3 eye = SeekerEye(s);
            way.y = Mathf.Min(way.y, Highest(eye));
            point = Ground(eye, way.normalized);
        }

        /// <summary>How far it can make out a target in this light and weather [m], 0 when it sees nothing</summary>
        public static float Reach(WeaponData w)
        {
            float rain = Mathf.Clamp01(FcWeather.Rain);
            switch (w.Seeker)
            {
                case SeekerKind.Television: return FcWeather.Night ? 0f : w.seekerRange * (1f - 0.6f * rain);
                case SeekerKind.Laser: return w.seekerRange * (1f - 0.4f * rain);
                default: return w.seekerRange * (1f - 0.3f * rain);
            }
        }

        public void Update(FcState s, WeaponData w, bool designated, Vector3 target, Vector3 bore, Vector3 reference)
        {
            float now = FcWorld.Now;
            Vector3 eye = SeekerEye(s);
            if (locked)
            {
                if (lockId != 0)
                {
                    FcTarget held = FcContacts.Find(lockId);
                    if (held != null) point = held.At(now); else Break();
                }
                else if (spot >= 0)
                {
                    FcSpot sp = FcLaser.Heard.Of(spot);
                    if (sp != null) point = sp.position; else Break();
                }
            }
            else if (mode == MaverickMode.PRE && designated && !slewed)
            {
                Vector3 line = target - reference;
                point = eye + Beside(s, line.normalized, bore) * Vector3.Distance(target, eye);
                hasPoint = true;
            }
            else if (mode == MaverickMode.BORE || !hasPoint)
            {
                point = Ground(eye, Bore(s));
                hasPoint = true;
            }

            if (Vector3.Dot(Direction(s), s.forward) < Mathf.Cos(w.seekerGimbal * Mathf.Deg2Rad)) { Reset(); return; }
            range = Vector3.Distance(point, eye);
            float reach = Reach(w);
            cue = "";
            if (reach <= 0f) { cue = "NIGHT"; Break(); }
            if (now >= zoneNext)
            {
                zoneNext = now + 0.5f;
                rangeMax = Carries(s, w, point);
            }
            inRange = range > RANGE_MIN && range < rangeMax;
            if (w.Seeker != SeekerKind.Laser || locked) return;
            cue = "NO LASE";
            Vector3 dir = Direction(s);
            float widest = Mathf.Cos(10f * Mathf.Deg2Rad);
            foreach (FcSpot found in FcLaser.Heard.Spots)
            {
                Vector3 to = found.position - eye;
                if (found.code != FcLaser.BombCode || Vector3.Dot(to.normalized, dir) < widest) continue;
                if (!FcWorld.GroundClear(eye, found.position + Vector3.up * 2f)) continue;
                spot = found.owner;
                point = found.position;
                locked = true;
                cue = "";
                return;
            }
        }

        /// <summary>From how far off a missile let go now would reach a point as high as this one [m]</summary>
        public static float Carries(FcState s, WeaponData w, Vector3 p)
        {
            Vector3 way = p - s.position;
            way.y = 0f;
            way.Normalize();
            return FcOrdnance.MaxRange(w, s.position.y, Vector3.Dot(s.velocity, way), p.y, 0f);
        }

        /// <summary>Takes what is in the middle of the picture: a vehicle if there is one, else the spot of ground itself</summary>
        public void Lock(FcState s, WeaponData w)
        {
            if (!on || w.Seeker == SeekerKind.Laser || Reach(w) <= 0f) return;
            Vector3 eye = SeekerEye(s);
            if (!FcWorld.GroundClear(eye, point + Vector3.up * 2f)) return;
            float now = FcWorld.Now;
            Vector3 way = Direction(s);
            float best = Mathf.Cos(View() * 0.2f * Mathf.Deg2Rad);
            lockId = 0;
            foreach (var t in FcContacts.Targets)
            {
                if (t.IsAir()) continue;
                float o = Vector3.Dot((t.At(now) - eye).normalized, way);
                if (o > best) { best = o; lockId = t.id; }
            }
            locked = true;
            hasPoint = true;
        }
    }

    public enum HarmMode { HAS, POS }

    /// <summary>The AGM-88 before launch</summary>
    public class FcHarmSight
    {
        public HarmMode mode = HarmMode.HAS;
        public readonly List<FcTarget> heard = new List<FcTarget>();
        public int selected;
        public bool on, inRange;
        public float range;
        float most, zoneNext;

        public void Update(FcState s, WeaponData w, bool designated, Vector3 p)
        {
            float now = FcWorld.Now;
            heard.Clear();
            if (!on) { selected = 0; range = 0f; inRange = false; return; }
            float reach2 = w.seekerRange * w.seekerRange;
            foreach (var t in FcContacts.Targets)
            {
                if ((t.flags & FcTarget.RADIATING) == 0) continue;
                Vector3 way = t.At(now) - s.position;
                float d2 = way.sqrMagnitude;
                if (d2 > reach2 || Vector3.Dot(way, s.forward) < 0.5f * Mathf.Sqrt(d2)) continue;
                heard.Add(t);
            }
            FcTarget chosen = Chosen();
            range = 0f;
            if (mode == HarmMode.HAS && chosen != null) range = Vector3.Distance(chosen.At(now), s.position);
            else if (mode == HarmMode.POS && designated) range = Vector3.Distance(p, s.position);
            Vector3 at = mode == HarmMode.HAS && chosen != null ? chosen.At(now) : p;
            if (range > 0f && now >= zoneNext)
            {
                zoneNext = now + 0.5f;
                most = Mathf.Min(FcMaverickSight.Carries(s, w, at), w.seekerRange);
            }
            inRange = range > 3000f && range < most;
        }

        public FcTarget Chosen()
        {
            foreach (var t in heard) if (t.id == selected) return t;
            return null;
        }

        public void Step()
        {
            if (heard.Count == 0) { selected = 0; return; }
            int at = -1;
            for (int i = 0; i < heard.Count; i++) if (heard[i].id == selected) at = i;
            selected = heard[(at + 1) % heard.Count].id;
        }
    }

    /// <summary>The HARM targeting system AN/ASQ-213: finds the radars that are on and hands one over as the target point</summary>
    public class FcHts
    {
        public const float HALF_ANGLE = 100f;
        const float WARM = 10f;
        public bool aboard, power = true;
        public float powered;
        public readonly List<FcTarget> heard = new List<FcTarget>();
        public int selected;
        public int miles = 40;

        public bool Active() => aboard && power;
        public bool Ready() => Active() && powered >= WARM;

        public void StepScale(int way) => miles = way > 0 ? Mathf.Min(miles * 2, 80) : Mathf.Max(miles / 2, 10);

        static Vector3 sortFrom;
        static float sortNow;
        static readonly System.Comparison<FcTarget> Nearer = (a, b) =>
            (a.At(sortNow) - sortFrom).sqrMagnitude.CompareTo((b.At(sortNow) - sortFrom).sqrMagnitude);

        public void Update(FcState s, bool isAboard, float dt)
        {
            aboard = isAboard;
            powered = Active() ? powered + dt : 0f;
            heard.Clear();
            if (!Ready()) { selected = 0; return; }
            float now = FcWorld.Now;
            foreach (var t in FcContacts.Targets)
            {
                if ((t.flags & FcTarget.RADIATING) == 0 || t.IsAir()) continue;
                FcRadar.Angles(s, t.At(now) - s.position, false, out float az, out _);
                if (Mathf.Abs(az) > HALF_ANGLE) continue;
                heard.Add(t);
            }
            sortFrom = s.position; sortNow = now;
            heard.Sort(Nearer);
        }

        public FcTarget Chosen()
        {
            foreach (var t in heard) if (t.id == selected) return t;
            return null;
        }

        /// <summary>The next radar, going outwards</summary>
        public FcTarget Step()
        {
            if (heard.Count == 0) { selected = 0; return null; }
            int at = -1;
            for (int i = 0; i < heard.Count; i++) if (heard[i].id == selected) at = i;
            FcTarget next = heard[(at + 1) % heard.Count];
            selected = next.id;
            return next;
        }
    }
}
