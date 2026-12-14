// Ported from ISA Flight Core (ISA_FC_Ordnance.c). GPL-3.0-or-later.
using System.Collections.Generic;
using ISA.Core;
using UnityEngine;

namespace ISA.Air
{
    public class FcShot
    {
        public int serial;
        public WeaponData weapon;      // null for a gun round
        public AmmoData ammo;          // null for all else
        public bool authority;
        public AircraftController shooter;
        public Vector3 position, velocity;
        public float time;
        public float delay;            // gun round: waiting for its turn at the muzzle
        public int target;             // WorldEntity id, 0 none
        public Vector3 aim, aimVelocity;
        public bool hasAim;
        public bool active;            // radar missile, AARGM: on its own radar
        public bool drifted;           // HARM: its radar went quiet and it flies on from memory
        public bool done;
        public GameObject body;
        public ParticleSystem flame, plume;
        public bool wingsOut;
        public int code;               // laser code it was set to

        public void Clear()
        {
            weapon = null; ammo = null; shooter = null; body = null; flame = null; plume = null;
            time = delay = 0; target = 0; hasAim = active = drifted = done = wingsOut = false; code = 0;
            aimVelocity = Vector3.zero;
        }
    }

    /// <summary>
    /// 機体を離れた物: ミサイル・爆弾・機関砲弾。権限のある側(サーバー)の弾が当たりを決め、ほかの機械は見せるだけの写しを飛ばす。
    /// 最適化: 弾は使い回し(new しない)、機関砲弾は 4 発に 1 発だけ曳光弾を描く、当たり判定は 1 歩 1 回の Raycast(割り当てなし)。
    /// </summary>
    public class FcOrdnance : MonoBehaviour
    {
        const float STEP = 0.0166f, GUN_LIFE = 5f, BOMB_LIFE = 90f, PITBULL_NOTCH = 30f, WINGS_OUT = 0.6f, HEARD_NEAR = 5000f;
        const float SUSTAIN_SMOKE = 0.45f;

        static readonly List<FcShot> shots = new List<FcShot>();
        static readonly Stack<FcShot> spare = new Stack<FcShot>();
        static int serialCounter;
        static FcOrdnance runner;
        static readonly RaycastHit[] hits = new RaycastHit[8];
        static readonly Collider[] near = new Collider[64];
        public static LayerMask HitMask = Physics.DefaultRaycastLayers;

        /// <summary>Server: a weapon has burst (serial, point, blast) for the network to pass on</summary>
        public static event System.Action<FcShot, Vector3, bool> Bursted;

        public static IReadOnlyList<FcShot> Shots => shots;
        public static int NextSerial() => ++serialCounter;

        public static FcShot NewShot()
        {
            FcShot s = spare.Count > 0 ? spare.Pop() : new FcShot();
            s.Clear();
            return s;
        }

        void Awake() => WorldSpace.OriginShifted += Shift;
        void OnDestroy() => WorldSpace.OriginShifted -= Shift;

        static void Shift(Vector3 d)
        {
            foreach (var s in shots) { s.position += d; s.aim += d; }
        }

        // ------------------------------------------------------------------ physics of a weapon

        /// <summary>How the drag of a body rises through the speed of sound, as a factor on the slow value</summary>
        public static float MachFactor(float mach)
        {
            if (mach < 0.85f) return 1f;
            if (mach < 1.15f) return 1f + (mach - 0.85f) / 0.3f * 1.1f;
            return 1.4f + 0.7f / (1f + (mach - 1.15f) * 0.8f);
        }

        /// <summary>Deceleration by drag of a missile or bomb [m/s2]. height: local y</summary>
        public static float DragOf(WeaponData w, float speed, float height, float mass)
        {
            FcMath.Air(FcMath.AboveSea(height), out float density, out float sound, out _, out float temperature);
            float area = 0.785f * w.diameter * w.diameter;
            float coefficient = w.dragCoefficient * (0.6f + 0.4f * FcMath.Friction(density, temperature));
            return 0.5f * density * speed * speed * area * coefficient * MachFactor(speed / sound) / Mathf.Max(1f, mass);
        }

        /// <summary>Thrust and mass of a missile at a time after launch</summary>
        public static void Motor(WeaponData w, float time, out float thrust, out float mass)
        {
            thrust = 0f;
            float impulse = w.boostThrust * w.boostTime + w.sustainThrust * w.sustainTime;
            float burnt;
            if (time < w.boostTime) { thrust = w.boostThrust; burnt = w.boostThrust * time; }
            else
            {
                float since = time - w.boostTime;
                if (since < w.sustainTime) thrust = w.sustainThrust;
                burnt = w.boostThrust * w.boostTime + w.sustainThrust * Mathf.Min(since, w.sustainTime);
            }
            mass = w.mass;
            if (impulse > 0f) mass -= w.propellant * burnt / impulse;
        }

        /// <summary>The climb a lofting missile puts on top of its line to the target [rad]</summary>
        public static float Loft(WeaponData w, float flat, float height)
        {
            float start, most, ceiling;
            if (w.Kind == WeaponKind.RadarMissile) { start = 12000f; most = 30f; ceiling = 18000f; }
            else if (w.Kind == WeaponKind.Harm) { start = 20000f; most = 45f; ceiling = 24000f; }
            else return 0f;
            float share = Mathf.Clamp01((flat - start) / (start * 3f)) * Mathf.Clamp01((ceiling - height) / 6000f);
            return share * most * Mathf.Deg2Rad;
        }

        /// <summary>Slower than this with the motor out it can reach nothing any more [m/s]</summary>
        public static float Slowest(WeaponData w) => w.IsAirToAir() ? 220f : 130f;

        /// <summary>One flight in the upright plane through launcher and target. true if it gets there</summary>
        static bool Gets(WeaponData w, float height, float speed, float targetHeight, float theirs, float distance)
        {
            const float step = 0.5f;
            float along = 0f, up = height, path = 0f, target = distance;
            float area = 0.785f * w.diameter * w.diameter;
            for (float time = 0f; time < w.battery; time += step)
            {
                float dx = target - along, dy = targetHeight - up;
                float left = Mathf.Sqrt(dx * dx + dy * dy);
                if (left <= Mathf.Max(100f, speed * step * 1.2f)) return true;
                if (dx <= 0f) return left < 600f;
                Motor(w, time, out float thrust, out float mass);
                thrust *= FcMath.Nozzle(FcMath.AboveSea(up));
                FcMath.Atmosphere(FcMath.AboveSea(up), out float density, out _);
                float pressure = 0.5f * density * speed * speed;
                float wanted = Mathf.Min(Mathf.Atan2(dy, dx) + Loft(w, dx, FcMath.AboveSea(up)), 50f * Mathf.Deg2Rad);
                float most = Mathf.Min(w.maxG * FcMath.GRAVITY, pressure * area * 14f / mass) / Mathf.Max(1f, speed);
                float turn = Mathf.Clamp(wanted - path, -most * step, most * step);
                float asked = Mathf.Abs(turn / step * speed + FcMath.GRAVITY * Mathf.Cos(path));
                float induced = 0.05f * (asked * mass) * (asked * mass) / Mathf.Max(1f, pressure * area) / mass;
                speed += (thrust / mass - DragOf(w, speed, up, mass) - induced - FcMath.GRAVITY * Mathf.Sin(path)) * step;
                speed = Mathf.Max(1f, speed);
                path += turn;
                along += speed * Mathf.Cos(path) * step;
                up += speed * Mathf.Sin(path) * step;
                target -= theirs * step;
                if (time > w.boostTime + w.sustainTime + 3f && speed < Slowest(w)) return false;
                if (up < targetHeight - 300f && dx > 1000f) return false;
            }
            return false;
        }

        // 射程の計算は重い(二分探索 11 回 × 飛行): 同じ条件なら 0.5 秒間は前の答えを使う
        struct RangeKey { public WeaponData w; public int h, s, th, t; }
        static readonly Dictionary<RangeKey, (float range, float time)> rangeCache = new Dictionary<RangeKey, (float, float)>();

        /// <summary>speed of the launcher toward the target, theirs speed of the target toward the launcher.
        /// From how far off it can be let go and still get there [m]</summary>
        public static float MaxRange(WeaponData w, float height, float speed, float targetHeight, float theirs)
        {
            var key = new RangeKey { w = w, h = Mathf.RoundToInt(height / 100f), s = Mathf.RoundToInt(speed / 10f), th = Mathf.RoundToInt(targetHeight / 100f), t = Mathf.RoundToInt(theirs / 10f) };
            if (rangeCache.TryGetValue(key, out var c) && Time.time - c.time < 0.5f) return c.range;
            float low = 500f, high = 400000f;
            for (int i = 0; i < 11; i++)
            {
                float middle = (low + high) * 0.5f;
                if (Gets(w, height, Mathf.Max(50f, speed), targetHeight, theirs, middle)) low = middle; else high = middle;
            }
            float rise = targetHeight - height;
            float r = Mathf.Sqrt(low * low + rise * rise);
            if (rangeCache.Count > 512) rangeCache.Clear();
            rangeCache[key] = (r, Time.time);
            return r;
        }

        /// <summary>How long from now until the seeker of a radar missile comes on, and until it meets the target. -1 where it does not get that far</summary>
        public static void Predict(WeaponData w, float since, float speed, float range, float theirs, float height, out float toActive, out float toImpact)
        {
            toActive = -1f; toImpact = -1f;
            float time = 0f;
            while (since + time < w.battery)
            {
                if (toActive < 0f && range <= w.seekerRange) toActive = time;
                if (range <= 0f) { toImpact = time; return; }
                Motor(w, since + time, out float thrust, out float mass);
                thrust *= FcMath.Nozzle(FcMath.AboveSea(height));
                speed = Mathf.Max(100f, speed + (thrust / mass - DragOf(w, speed, height, mass)) * 0.25f);
                range -= (speed + theirs) * 0.25f;
                time += 0.25f;
            }
        }

        /// <summary>Missiles homing on this one with their own radar</summary>
        public static void Homing(int target, List<FcShot> found)
        {
            found.Clear();
            if (target == 0) return;
            foreach (var s in shots)
                if (s.active && !s.done && s.target == target && s.weapon != null && s.weapon.Kind == WeaponKind.RadarMissile) found.Add(s);
        }

        /// <summary>The radar missiles of this aircraft still flying toward a target</summary>
        public static void Flying(AircraftController shooter, List<FcShot> found)
        {
            found.Clear();
            foreach (var s in shots)
                if (s.shooter == shooter && !s.done && s.hasAim && s.weapon != null && s.weapon.Kind == WeaponKind.RadarMissile && s.target != 0) found.Add(s);
        }

        /// <summary>One step of a free fall with drag: bombs and gun rounds, and the sights that foretell them</summary>
        public static void Fall(WeaponData w, AmmoData ammo, ref Vector3 position, ref Vector3 velocity, float dt)
        {
            float speed = velocity.magnitude;
            float slow = 0f;
            if (w != null) slow = DragOf(w, speed, position.y, w.mass);
            else if (ammo != null)
            {
                FcMath.Atmosphere(FcMath.AboveSea(position.y), out float density, out _);
                slow = ammo.drag * speed * speed * density / FcMath.SEA_DENSITY;
            }
            Vector3 change = new Vector3(0f, -FcMath.GRAVITY, 0f);
            if (speed > 1f) change -= velocity * (slow / speed);
            position += velocity * dt + change * (0.5f * dt * dt);
            velocity += change * dt;
        }

        /// <summary>Where something let go now would come down. false if not within the time</summary>
        public static bool Impact(WeaponData w, AmmoData ammo, Vector3 position, Vector3 velocity, float longest, out Vector3 point, out float time)
        {
            float dt = ammo != null ? 0.05f : 0.1f;
            time = 0f;
            while (time < longest)
            {
                Vector3 before = position;
                Fall(w, ammo, ref position, ref velocity, dt);
                time += dt;
                float surface = FcWorld.Surface(position);
                if (position.y <= surface)
                {
                    float above = before.y - FcWorld.Surface(before);
                    float share = above / Mathf.Max(0.01f, above + surface - position.y);
                    point = before + (position - before) * Mathf.Clamp01(share);
                    time -= dt * (1f - share);
                    return true;
                }
            }
            point = position;
            return false;
        }

        // ------------------------------------------------------------------ the list

        public static void Add(FcShot shot)
        {
            if (shot.target != 0)
            {
                var t = FcWorld.EntityOf(shot.target);
                if (t != null)
                {
                    shot.aim = FcWorld.CentreOf(t);
                    shot.aimVelocity = FcWorld.VelocityOf(t);
                    shot.hasAim = true;
                }
            }
            shots.Add(shot);
            if (runner == null)
            {
                runner = new GameObject("FcOrdnance").AddComponent<FcOrdnance>();
                DontDestroyOnLoad(runner.gameObject);
            }
        }

        /// <summary>A copy on another machine: the server has seen it burst</summary>
        public static void Remove(int serial)
        {
            foreach (var s in shots) if (s.serial == serial) Finish(s);
        }

        /// <summary>A decoy has been dropped by aircraft: server only</summary>
        public static void Decoy(AircraftController aircraft, Vector3 flare, Vector3 flareVelocity, bool hasFlare, bool hasChaff)
        {
            int id = aircraft.Entity != null ? aircraft.Entity.Id : 0;
            foreach (var s in shots)
            {
                if (!s.authority || s.weapon == null || s.target != id || s.done) continue;
                Vector3 way = aircraft.State.position - s.position;
                if (way.magnitude > 6000f) continue;
                float chance = 0f;
                if (s.weapon.Kind == WeaponKind.IrMissile && hasFlare)
                {
                    chance = (1f - s.weapon.decoyResistance) * 0.5f;
                    // an engine in afterburner outshines the flares
                    if (aircraft.State.afterburner > 0.05f) chance *= 0.3f;
                }
                else if (s.weapon.Kind == WeaponKind.RadarMissile && hasChaff && s.active)
                {
                    chance = (1f - s.weapon.decoyResistance) * 0.15f;
                    // chaff works on a target crossing the sight line
                    float radial = Mathf.Abs(Vector3.Dot(aircraft.State.velocity, way.normalized));
                    if (radial < 80f) chance *= 3f;
                }
                if (Random.value >= chance) continue;
                s.target = 0;
                s.aim = flare;
                s.aimVelocity = flareVelocity;
            }
        }

        void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            for (int i = shots.Count - 1; i >= 0; i--)
            {
                FcShot s = shots[i];
                float left = dt;
                while (left > 0.0001f && !s.done)
                {
                    float step = Mathf.Min(left, STEP);
                    left -= step;
                    Advance(s, step);
                }
                if (s.done)
                {
                    // 入れ替えて末尾を消す: 途中を消して詰め直さない
                    shots[i] = shots[shots.Count - 1];
                    shots.RemoveAt(shots.Count - 1);
                    spare.Push(s);
                }
                else if (s.delay <= 0f) Show(s);
            }
        }

        // ------------------------------------------------------------------ flight

        static void Advance(FcShot s, float dt)
        {
            if (s.delay > 0f) { s.delay -= dt; return; }
            Vector3 before = s.position;
            s.time += dt;
            float life = s.ammo != null ? GUN_LIFE : s.weapon.Kind != WeaponKind.Bomb ? s.weapon.battery : BOMB_LIFE;

            if (s.ammo != null || s.weapon.Kind == WeaponKind.Bomb)
            {
                Fall(s.weapon, s.ammo, ref s.position, ref s.velocity, dt);
                if (s.weapon != null && s.time > s.weapon.guideDelay)
                {
                    if (s.weapon.Seeker == SeekerKind.Laser) Paveway(s, dt);
                    else if (s.weapon.gps && s.hasAim) Glide(s, dt);
                }
            }
            else Fly(s, dt);

            // a proximity fuze: the closest the two come during this step
            if (s.weapon != null && s.weapon.fuze > 0f && s.hasAim && s.target != 0 && s.time > s.weapon.armTime)
            {
                Vector3 then = before - (s.aim - s.aimVelocity * dt);
                Vector3 change = (s.position - s.aim) - then;
                float share = 0f;
                if (change.sqrMagnitude > 0.0001f) share = Mathf.Clamp01(-Vector3.Dot(then, change) / change.sqrMagnitude);
                if ((then + change * share).magnitude < s.weapon.fuze && share < 1f)
                {
                    Burst(s, before + (s.position - before) * share, null);
                    return;
                }
            }

            Vector3 move = s.position - before;
            float length = move.magnitude;
            if (length > 0.0001f)
            {
                int n = Physics.RaycastNonAlloc(before, move / length, hits, length, HitMask, QueryTriggerInteraction.Ignore);
                float best = float.MaxValue;
                Collider struck = null;
                Vector3 point = default;
                Transform own = s.shooter != null ? s.shooter.transform : null;
                for (int i = 0; i < n; i++)
                {
                    if (hits[i].distance >= best) continue;
                    if (own != null && hits[i].transform.IsChildOf(own)) continue;
                    best = hits[i].distance; struck = hits[i].collider; point = hits[i].point;
                }
                if (struck != null) { Burst(s, point, struck); return; }
            }
            float surface = FcWorld.Surface(s.position);
            if (s.position.y < surface)
            {
                Vector3 p = s.position; p.y = surface;
                Burst(s, p, null);
                return;
            }
            if (s.time > life)
            {
                if (s.weapon != null && s.weapon.Kind != WeaponKind.Bomb) Burst(s, s.position, null);
                else Finish(s);
            }
        }

        static FcLaser SpotsFor(FcShot s) => s.authority ? FcLaser.Server : FcLaser.Heard;

        /// <summary>A laser guided bomb steers for the spot its seeker sees, and falls on without one</summary>
        static void Paveway(FcShot s, float dt)
        {
            WeaponData w = s.weapon;
            FcLaser spots = SpotsFor(s);
            spots.Prune();
            FcSpot found = null;
            if (s.hasAim) found = spots.Near(s.aim, 150f, s.code);
            if (found != null && !InSight(s, found.position)) found = null;
            if (found == null)
            {
                float best = -1f;
                Vector3 ahead = s.velocity.normalized;
                foreach (var spot in spots.Spots)
                {
                    Vector3 way = spot.position - s.position;
                    if (spot.code != s.code || way.magnitude > w.seekerRange) continue;
                    float on = Vector3.Dot(way.normalized, ahead);
                    if (on <= best || !InSight(s, spot.position)) continue;
                    best = on; found = spot;
                }
            }
            if (found == null) return;
            s.aim = found.position;
            s.aimVelocity = w.lead ? found.velocity : Vector3.zero;
            s.hasAim = true;
            Glide(s, dt);
        }

        /// <summary>A guided bomb bends its fall toward the point it knows</summary>
        static void Glide(FcShot s, float dt)
        {
            float speed = Mathf.Max(1f, s.velocity.magnitude);
            Vector3 ahead = s.velocity / speed;
            Vector3 way = s.aim - s.position;
            float range = Mathf.Max(1f, way.magnitude);
            Vector3 sight = way / range;
            Vector3 relative = s.aimVelocity - s.velocity;
            float closing = Mathf.Max(50f, -Vector3.Dot(sight, relative));
            Vector3 turning = Vector3.Cross(way, relative) / (range * range);
            Vector3 steer = Vector3.Cross(turning, sight) * (s.weapon.navGain * closing);
            steer += Vector3.up * FcMath.GRAVITY;
            steer -= ahead * Vector3.Dot(steer, ahead);
            float most = s.weapon.maxG * FcMath.GRAVITY;
            float asked = steer.magnitude;
            if (asked > most) steer *= most / asked;
            s.position += steer * (0.5f * dt * dt);
            s.velocity += steer * dt;
        }

        /// <summary>A missile: motor, drag, gravity and proportional navigation toward what it knows of the target</summary>
        static void Fly(FcShot s, float dt)
        {
            WeaponData w = s.weapon;
            float speed = Mathf.Max(1f, s.velocity.magnitude);
            Vector3 ahead = s.velocity / speed;
            Motor(w, s.time, out float thrust, out float mass);
            thrust *= FcMath.Nozzle(FcMath.AboveSea(s.position.y));
            FcMath.Atmosphere(FcMath.AboveSea(s.position.y), out float density, out _);
            float area = 0.785f * w.diameter * w.diameter;
            float pressure = 0.5f * density * speed * speed;

            Seek(s, dt);

            Vector3 steer = Vector3.zero;
            if (s.hasAim && s.time > w.guideDelay)
            {
                Vector3 way = s.aim - s.position;
                float range = Mathf.Max(1f, way.magnitude);
                Vector3 sight = way / range;
                Vector3 relative = s.aimVelocity - s.velocity;
                float closing = Mathf.Max(100f, -Vector3.Dot(sight, relative));
                Vector3 turning = Vector3.Cross(way, relative) / (range * range);
                steer = Vector3.Cross(turning, sight) * (w.navGain * closing);
                // a far target: climb first into the thinner air, the homing starts as it comes down
                float flat = Mathf.Sqrt(way.x * way.x + way.z * way.z);
                float loft = Loft(w, flat, FcMath.AboveSea(s.position.y));
                if (loft > 0f)
                {
                    float climb = Mathf.Min(Mathf.Atan2(way.y, flat) + loft, 50f * Mathf.Deg2Rad);
                    Vector3 level = new Vector3(way.x, 0f, way.z) / Mathf.Max(1f, flat);
                    Vector3 wanted = level * Mathf.Cos(climb) + Vector3.up * Mathf.Sin(climb);
                    steer = wanted * (speed / 3f);
                    steer -= ahead * Vector3.Dot(steer, ahead);
                }
                steer += Vector3.up * FcMath.GRAVITY;
                steer -= ahead * Vector3.Dot(steer, ahead);
            }

            float most = Mathf.Min(w.maxG * FcMath.GRAVITY, pressure * area * 14f / mass);
            float asked = steer.magnitude;
            if (asked > most && asked > 0f) { steer *= most / asked; asked = most; }

            float induced = 0f;
            if (pressure > 100f) induced = 0.05f * (asked * mass) * (asked * mass) / (pressure * area) / mass;
            float along = thrust / mass - DragOf(w, speed, s.position.y, mass) - induced;
            Vector3 change = ahead * along + steer + new Vector3(0f, -FcMath.GRAVITY, 0f);
            s.position += s.velocity * dt + change * (0.5f * dt * dt);
            s.velocity += change * dt;

            // spent and slow, it can reach nothing any more
            if (s.time > w.boostTime + w.sustainTime + 3f && speed < Slowest(w)) s.time = Mathf.Max(s.time, w.battery + 1f);
        }

        /// <summary>What the missile learns of its target</summary>
        static void Seek(FcShot s, float dt)
        {
            s.aim += s.aimVelocity * dt;
            if (!s.weapon.IsAirToAir()) { SeekGround(s); return; }
            if (s.target == 0)
            {
                // no target given: a radar missile shot ahead looks for one by itself, so does a heat seeker
                if (s.authority && !s.hasAim && s.time > s.weapon.guideDelay) Search(s);
                return;
            }
            WorldEntity target = FcWorld.EntityOf(s.target);
            if (target == null)
            {
                FcTarget heard = FcContacts.Find(s.target);
                if (heard != null) { s.aim = heard.At(FcWorld.Now); s.aimVelocity = heard.velocity; s.hasAim = true; }
                return;
            }
            Vector3 centre = FcWorld.CentreOf(target);
            Vector3 velocity = FcWorld.VelocityOf(target);
            Vector3 way = centre - s.position;
            float range = way.magnitude;
            float off = Vector3.Angle(way, s.velocity);

            bool sees;
            if (s.weapon.Kind == WeaponKind.IrMissile)
                sees = off < s.weapon.seekerGimbal && FcWorld.GroundClear(s.position, centre);
            else if (range < s.weapon.seekerRange)
            {
                s.active = true;
                sees = off < s.weapon.seekerGimbal && FcWorld.GroundClear(s.position, centre);
                // looking down on a target that does not close or open
                Vector3 sight = way / Mathf.Max(1f, range);
                if (sight.y < -0.02f && Mathf.Abs(Vector3.Dot(velocity, sight)) < PITBULL_NOTCH) sees = false;
            }
            else
            {
                // on the way out the launching aircraft must still hold the target in front of its antenna
                sees = false;
                if (s.shooter != null)
                {
                    Vector3 from = centre - s.shooter.State.position;
                    sees = Vector3.Dot(from.normalized, s.shooter.State.forward) > 0.5f && FcWorld.GroundClear(s.shooter.State.position, centre);
                }
            }
            if (!sees) return;
            // a jammed radar is told the target is elsewhere, and now and then loses it; closer in it burns through
            if (s.authority && s.weapon.Kind == WeaponKind.RadarMissile && range > FcEcm.MISSILE_BURN
                && FcEcm.Jams(target.GetComponent<AircraftController>(), s.position))
            {
                if (Random.value < FcEcm.MISSILE_LOSS) return;
                float error = range * FcEcm.MISSILE_ERROR;
                centre += new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), Random.Range(-1f, 1f)) * error;
                velocity += new Vector3(Random.Range(-1f, 1f), Random.Range(-0.5f, 0.5f), Random.Range(-1f, 1f)) * 40f;
            }
            s.aim = centre;
            s.aimVelocity = velocity;
            s.hasAim = true;
        }

        /// <summary>true if the point is within the gimbal and no ground is in the way</summary>
        static bool InSight(FcShot s, Vector3 point)
        {
            Vector3 way = point - s.position;
            float on = Vector3.Dot(way.normalized, s.velocity.normalized);
            return on > Mathf.Cos(s.weapon.seekerGimbal * Mathf.Deg2Rad) && FcWorld.GroundClear(s.position, point + Vector3.up);
        }

        /// <summary>Maverick and HARM</summary>
        static void SeekGround(FcShot s)
        {
            WeaponData w = s.weapon;
            if (w.Kind == WeaponKind.Harm) { SeekRadar(s); return; }
            s.aimVelocity = Vector3.zero;
            if (w.Seeker == SeekerKind.Laser)
            {
                FcSpot spot = SpotsFor(s).Near(s.aim, 150f, s.code);
                if (spot == null || !InSight(s, spot.position)) return;
                s.aim = spot.position;
                if (w.lead) s.aimVelocity = spot.velocity;
                return;
            }
            // a picture: a thing that was locked is followed, a place stays where it is
            WorldEntity target = FcWorld.EntityOf(s.target);
            if (target == null) return;
            Vector3 centre = FcWorld.CentreOf(target);
            if (!InSight(s, centre)) return;
            s.aim = centre;
            s.aimVelocity = FcWorld.VelocityOf(target);
        }

        static void SeekRadar(FcShot s)
        {
            WeaponData w = s.weapon;
            s.aimVelocity = Vector3.zero;
            bool memory = w.Seeker == SeekerKind.AntiradarActive;

            // fired at a place: the radar heard nearest to it is taken
            if (s.target == 0 && s.authority && s.time > w.guideDelay)
            {
                float nearest = HEARD_NEAR;
                foreach (var heard in FcEmitter.All)
                {
                    if (heard == null || !heard.IsRadiating()) continue;
                    Vector3 at = FcWorld.CentreOf(heard);
                    float away = Vector3.Distance(at, s.aim);
                    if (away > nearest || !InSight(s, at)) continue;
                    nearest = away;
                    s.target = FcWorld.IdOf(heard);
                }
            }

            WorldEntity target = FcWorld.EntityOf(s.target);
            FcEmitter emitter = FcEmitter.Of(target);
            if (target == null || emitter == null || emitter.IsDestroyed()) return;
            Vector3 centre = FcWorld.CentreOf(target);
            float range = Vector3.Distance(centre, s.position);
            if (s.authority && range < 15000f) emitter.Warn();

            // its own radar finds the set itself, on or off, even if it has been driven away
            if (memory && range < w.activeRange && InSight(s, centre))
            {
                s.active = true; s.aim = centre; s.aimVelocity = FcWorld.VelocityOf(target);
                return;
            }
            if (emitter.IsRadiating() && InSight(s, centre)) { s.aim = centre; s.drifted = false; return; }
            // gone quiet: with satellite navigation the place is kept, without it the aim wanders off
            if (!memory && !s.drifted && s.authority)
            {
                s.drifted = true;
                float angle = Random.Range(0f, Mathf.PI * 2f);
                float miss = Random.Range(20f, 70f);
                s.aim += new Vector3(Mathf.Cos(angle) * miss, 0f, Mathf.Sin(angle) * miss);
            }
        }

        /// <summary>A target in the narrow view of a seeker shot without one</summary>
        static void Search(FcShot s)
        {
            Vector3 ahead = s.velocity.normalized;
            float reach = s.weapon.seekerRange;
            float best = Mathf.Cos(Mathf.Max(s.weapon.seekerView, 3f) * Mathf.Deg2Rad);
            foreach (var plane in AircraftController.All)
            {
                if (plane == s.shooter || plane.State.crashed || plane.State.onGround) continue;
                Vector3 way = plane.State.position - s.position;
                if (way.sqrMagnitude > reach * reach) continue;
                float on = Vector3.Dot(way.normalized, ahead);
                if (on > best) { best = on; s.target = plane.Entity != null ? plane.Entity.Id : 0; }
            }
        }

        // ------------------------------------------------------------------ bursts

        static void Burst(FcShot s, Vector3 point, Collider struck)
        {
            if (s.authority)
            {
                if (s.ammo != null) { if (struck != null) Hurt(s, struck, point, s.ammo.damage, DamageKind.Kinetic); }
                else Explode(s, point);
            }
            else if (s.ammo != null && struck != null) FcFx.Burst(FxKind.Smoke, point, 2, 0.4f);
            Finish(s);
        }

        static int Instigator(FcShot s) => s.shooter != null && s.shooter.Entity != null ? s.shooter.Entity.Id : 0;

        static void Hurt(FcShot s, Component struck, Vector3 point, float damage, DamageKind kind)
        {
            var plane = struck.GetComponentInParent<AircraftController>();
            if (plane != null) { plane.Hit(damage); return; }
            WorldDamage.Apply(struck, damage, point, kind, Instigator(s));
        }

        static readonly HashSet<Transform> struckRoots = new HashSet<Transform>();

        static void Explode(FcShot s, Vector3 point)
        {
            WeaponData w = s.weapon;
            bool dud = w.Kind == WeaponKind.Bomb && s.time < w.armTime;
            Bursted?.Invoke(s, point, !dud);
            if (!dud) FcFx.Flash(point, Mathf.Clamp(Mathf.Sqrt(w.blastRadius / 12f), 0.6f, 3f));
            if (dud) return;

            // aircraft of this sim
            var planes = AircraftController.All;
            for (int i = planes.Count - 1; i >= 0; i--)
            {
                var plane = planes[i];
                float range = Vector3.Distance(plane.State.position, point) - 4f;
                if (range < w.blastRadius) plane.Hit(w.damage * (1f - Mathf.Clamp01(range / w.blastRadius) * 0.7f));
            }
            // the target of a missile, a vehicle on the ground
            WorldEntity target = FcWorld.EntityOf(s.target);
            if (target != null && target.GetComponent<AircraftController>() == null
                && Vector3.Distance(FcWorld.CentreOf(target), point) < w.blastRadius)
                Hurt(s, target, point, w.damage * 20f, DamageKind.Explosive);

            for (int i = FcEmitter.All.Count - 1; i >= 0; i--)
            {
                var radar = FcEmitter.All[i];
                if (radar != null && Vector3.Distance(FcWorld.CentreOf(radar), point) < w.blastRadius) radar.Destroy();
            }

            // the blast on everything else (原作ではゲームの地雷を爆発させていた): 物ごとに 1 回だけ
            float reach = w.blastRadius * (1.5f + 0.25f * w.charges);
            int n = Physics.OverlapSphereNonAlloc(point, reach, near, HitMask, QueryTriggerInteraction.Ignore);
            struckRoots.Clear();
            for (int i = 0; i < n; i++)
            {
                Collider c = near[i];
                if (c is TerrainCollider || c.GetComponentInParent<AircraftController>() != null) continue;
                Transform root = c.transform.root;
                if (!struckRoots.Add(root)) continue;
                if (target != null && root == target.transform.root) continue;
                float away = Vector3.Distance(c.ClosestPoint(point), point);
                float share = 1f - Mathf.Clamp01(away / reach);
                if (share > 0f) WorldDamage.Apply(c, w.damage * w.charges * 6f * share * share, point, DamageKind.Explosive, Instigator(s));
            }
        }

        // ------------------------------------------------------------------ what is seen

        static void Show(FcShot s)
        {
            Quaternion rot = s.velocity.sqrMagnitude > 0.01f ? Quaternion.LookRotation(s.velocity) : Quaternion.identity;
            if (s.ammo != null)
            {
                // only every fourth gun round is a tracer
                if (s.serial % 4 == 0) FcTracers.Draw(s.position, s.velocity);
                return;
            }
            WeaponData w = s.weapon;
            string model = w.model;
            if (!string.IsNullOrEmpty(w.modelOut) && s.time > WINGS_OUT)
            {
                if (!s.wingsOut && s.body != null) { FcModels.Release(s.body); s.body = null; }
                model = w.modelOut;
                s.wingsOut = true;
            }
            if (s.body == null)
            {
                s.body = FcModels.Spawn(model, null, s.position, rot);
                if (s.body == null) s.body = Stand(w);
            }
            s.body.transform.SetPositionAndRotation(s.position, rot);

            bool burning = s.time < w.boostTime + w.sustainTime;
            if (!burning) { BurnOut(s); return; }
            Vector3 nozzle = s.position - s.velocity.normalized * (w.length * 0.5f);
            if (s.flame == null)
            {
                s.flame = FcFx.Attach(s.body.transform, FxKind.Flame, new Vector3(0f, 0f, -w.length * 0.5f));
                s.plume = FcFx.Attach(s.body.transform, FxKind.Smoke, new Vector3(0f, 0f, -w.length * 0.5f - 0.5f));
                var main = s.plume.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(3f, 6f);
                var em = s.plume.emission;
                em.rateOverTime = 0f;
                em.rateOverDistance = 0.25f;
            }
            float smoke = s.time >= w.boostTime ? SUSTAIN_SMOKE : 1f;
            FcFx.Show(s.flame, 1f, 120f, 0.5f + w.diameter * 3f);
            FcFx.Show(s.plume, smoke, 0.25f, 1.2f);
        }

        /// <summary>A model-less stand-in: a grey stick of the weapon's size</summary>
        static GameObject Stand(WeaponData w)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.Destroy(go.GetComponent<Collider>());
            go.name = "stand";
            var child = go.transform;
            child.localScale = new Vector3(w.diameter, w.length * 0.5f, w.diameter);
            var holder = new GameObject("shot");
            child.SetParent(holder.transform, false);
            child.localRotation = Quaternion.Euler(90f, 0f, 0f);
            return holder;
        }

        /// <summary>The motor is out: the flame goes, the smoke already in the air lives out its time</summary>
        static void BurnOut(FcShot s)
        {
            if (s.flame != null) { Object.Destroy(s.flame.gameObject); s.flame = null; }
            if (s.plume != null)
            {
                s.plume.transform.SetParent(null, true);
                s.plume.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                Object.Destroy(s.plume.gameObject, 7f);
                s.plume = null;
            }
        }

        static void Finish(FcShot s)
        {
            s.done = true;
            BurnOut(s);
            if (s.body != null)
            {
                if (s.body.name == "shot") Object.Destroy(s.body); else FcModels.Release(s.body);
            }
            s.body = null;
        }
    }

    /// <summary>
    /// 曳光弾: 毎フレーム描き直す細長い光の棒を、1 つのメッシュにまとめて Graphics.RenderMesh で 1 回で描く(GameObject なし)。
    /// </summary>
    public static class FcTracers
    {
        static readonly List<Matrix4x4> batch = new List<Matrix4x4>(256);
        static Mesh quad;
        static Material mat;
        static int frame = -1;

        public static void Draw(Vector3 at, Vector3 velocity)
        {
            if (frame != Time.frameCount) { batch.Clear(); frame = Time.frameCount; FcTracerRunner.Ensure(); }
            if (batch.Count >= 1023) return;
            float speed = velocity.magnitude;
            if (speed < 1f) return;
            Vector3 dir = velocity / speed;
            Camera cam = Camera.main;
            Vector3 toCam = cam != null ? (cam.transform.position - at).normalized : Vector3.up;
            float far = cam != null ? Vector3.Distance(cam.transform.position, at) : 100f;
            float width = Mathf.Clamp(far * 0.0025f, 0.15f, 6f);
            Vector3 side = Vector3.Cross(dir, toCam).normalized;
            Vector3 normal = Vector3.Cross(side, dir);
            var rot = Quaternion.LookRotation(normal, dir);
            batch.Add(Matrix4x4.TRS(at - dir * 6f, rot, new Vector3(width, 12f, 1f)));
        }

        internal static void Render()
        {
            if (frame != Time.frameCount || batch.Count == 0) return;
            if (quad == null)
            {
                quad = new Mesh { name = "TracerQuad" };
                quad.SetVertices(new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) });
                quad.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) });
                quad.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
                quad.RecalculateBounds();
                mat = new Material(FcFx.Material(true, 8000f)) { enableInstancing = true };
                mat.SetColor("_UnlitColor", new Color(1f, 0.6f, 0.3f));
            }
            var rp = new RenderParams(mat) { worldBounds = new Bounds(Vector3.zero, Vector3.one * 100000f) };
            Graphics.RenderMeshInstanced(rp, quad, 0, batch);
        }
    }

    class FcTracerRunner : MonoBehaviour
    {
        static FcTracerRunner me;
        public static void Ensure()
        {
            if (me != null) return;
            me = new GameObject("FcTracers").AddComponent<FcTracerRunner>();
            DontDestroyOnLoad(me.gameObject);
        }
        void LateUpdate() => FcTracers.Render();
    }
}
