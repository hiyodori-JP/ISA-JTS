// Ported from ISA Flight Core (ISA_FC_Sensor.c). GPL-3.0-or-later.
using System.Collections.Generic;
using ISA.Core;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>One thing out there, as last heard of</summary>
    public class FcTarget
    {
        public const int AIR = 1, FRIEND = 2, HOSTILE = 4, HOT = 8, EMITTER = 16, RADIATING = 32, TYPE = 64, JAMMING = 256, SECTION = 512;

        public int id;
        public Vector3 position, velocity, forward;
        public int flags;
        public float time;

        public bool IsAir() => (flags & AIR) != 0;
        public bool IsJamming() => (flags & JAMMING) != 0;
        public float Section() => (flags / SECTION) * 0.1f;
        public Vector3 At(float now) => position + velocity * (now - time);
    }

    /// <summary>Pilot's machine: what the server has told</summary>
    public static class FcContacts
    {
        public static readonly List<FcTarget> Targets = new List<FcTarget>();
        static readonly Dictionary<int, FcTarget> byId = new Dictionary<int, FcTarget>();
        static readonly Stack<FcTarget> spare = new Stack<FcTarget>();
        const float KEPT = 1.6f;

        static FcContacts() => WorldSpace.OriginShifted += d => { foreach (var t in Targets) t.position += d; };

        public static FcTarget Find(int id)
        {
            return id != 0 && byId.TryGetValue(id, out FcTarget t) ? t : null;
        }

        public static void Put(int id, Vector3 position, Vector3 velocity, Vector3 forward, int flags)
        {
            FcTarget t = Find(id);
            if (t == null)
            {
                t = spare.Count > 0 ? spare.Pop() : new FcTarget();
                t.id = id;
                Targets.Add(t);
                byId[id] = t;
            }
            t.position = position; t.velocity = velocity; t.forward = forward; t.flags = flags; t.time = FcWorld.Now;
        }

        public static void Prune()
        {
            float now = FcWorld.Now;
            for (int i = Targets.Count - 1; i >= 0; i--)
            {
                float age = now - Targets[i].time;
                if (age <= KEPT && age >= -1f) continue;
                FcTarget t = Targets[i];
                byId.Remove(t.id);
                spare.Push(t);
                int last = Targets.Count - 1;
                Targets[i] = Targets[last];
                Targets.RemoveAt(last);
            }
        }
    }

    /// <summary>World queries shared by the combat systems (Enfusion's world calls, in Unity terms)</summary>
    public static class FcWorld
    {
        const float SIGHT_STEP = 150f;
        public static LayerMask GroundMask = Physics.DefaultRaycastLayers;

        public static float Now => Time.time;

        /// <summary>Height of the sea (local y)</summary>
        public static float SeaLevel => FcMath.SeaLevel;

        // 地形の一覧はタイルが読み込まれたときだけ変わる: 毎回 Terrain.activeTerrains を作らない
        static Terrain[] terrains = new Terrain[0];
        static int terrainFrame = -1;
        static Terrain lastTerrain;

        static void RefreshTerrains()
        {
            if (terrainFrame == Time.frameCount) return;
            terrainFrame = Time.frameCount;
            if (Time.frameCount % 30 == 0 || terrains.Length == 0) terrains = Terrain.activeTerrains;
        }

        /// <summary>Height of ground or water under a point (地形の高さを直接読む。物理クエリなし)</summary>
        public static float Surface(Vector3 at) => Mathf.Max(TerrainHeight(at), SeaLevel);

        public static float TerrainHeight(Vector3 at)
        {
            if (lastTerrain != null && Inside(lastTerrain, at)) return lastTerrain.SampleHeight(at) + lastTerrain.GetPosition().y;
            RefreshTerrains();
            foreach (var t in terrains)
            {
                if (t == null || !Inside(t, at)) continue;
                lastTerrain = t;
                return t.SampleHeight(at) + t.GetPosition().y;
            }
            return SeaLevel;
        }

        static bool Inside(Terrain t, Vector3 at)
        {
            Vector3 p = t.GetPosition();
            Vector3 s = t.terrainData.size;
            return at.x >= p.x && at.z >= p.z && at.x <= p.x + s.x && at.z <= p.z + s.z;
        }

        public static bool IsWater(Vector3 at) => TerrainHeight(at) < SeaLevel;

        /// <summary>true if no ground rises above the straight line between the two points</summary>
        public static bool GroundClear(Vector3 from, Vector3 to)
        {
            Vector3 way = to - from;
            float flat = new Vector2(way.x, way.z).magnitude;
            int steps = Mathf.Min(Mathf.CeilToInt(flat / SIGHT_STEP), 200);
            for (int i = 1; i < steps; i++)
            {
                Vector3 p = from + way * ((float)i / steps);
                if (TerrainHeight(p) > p.y) return false;
            }
            return true;
        }

        public static int IdOf(Component c)
        {
            if (c == null) return 0;
            var e = c.GetComponentInParent<WorldEntity>();
            return e != null ? e.Id : 0;
        }

        public static WorldEntity EntityOf(int id) => WorldEntity.Find(id);

        public static Vector3 VelocityOf(Component c)
        {
            var plane = c.GetComponentInParent<AircraftController>();
            if (plane != null) return plane.State.velocity;
            var body = c.GetComponentInParent<Rigidbody>();
            return body != null ? body.linearVelocity : Vector3.zero;
        }

        /// <summary>A point of it worth aiming at</summary>
        public static Vector3 CentreOf(Component c)
        {
            var plane = c.GetComponentInParent<AircraftController>();
            if (plane != null) return plane.State.position;
            var r = c.GetComponentInChildren<Renderer>();
            if (r != null) return r.bounds.center;
            var col = c.GetComponentInChildren<Collider>();
            return col != null ? col.bounds.center : c.transform.position;
        }

        public static int FactionOf(Component c)
        {
            if (c == null) return 0;
            var e = c.GetComponentInParent<WorldEntity>();
            return e != null ? e.faction : 0;
        }
    }

    /// <summary>Server: looks around one aircraft</summary>
    public class FcSensor
    {
        const float PERIOD = 0.25f, REACH = 160000f, AIRBORNE = 15f;
        const int MOST = 32;

        float wait;
        readonly List<WorldEntity> candidates = new List<WorldEntity>();
        readonly HashSet<WorldEntity> listed = new HashSet<WorldEntity>();

        /// <summary>true when there is something new to hand on, in found</summary>
        public bool Look(AircraftController own, float dt, List<FcTarget> found)
        {
            wait -= dt;
            if (wait > 0f) return false;
            wait = PERIOD;
            FcState state = own.State;
            candidates.Clear();
            listed.Clear();
            foreach (var em in FcEmitter.All)
                if (em != null && !em.IsDestroyed() && Vector3.Distance(em.transform.position, state.position) < REACH)
                {
                    var we = em.GetComponentInParent<WorldEntity>();
                    if (we != null && listed.Add(we)) candidates.Add(we);
                }
            foreach (var plane in AircraftController.All)
                if (plane != own && !plane.State.crashed && plane.Entity != null && listed.Add(plane.Entity)) candidates.Add(plane.Entity);
            foreach (var we in WorldEntity.All)
            {
                if (we.destroyed || (we.category != EntityCategory.GroundVehicle && we.category != EntityCategory.Static)) continue;
                if ((we.transform.position - state.position).sqrMagnitude < REACH * REACH && listed.Add(we)) candidates.Add(we);
            }

            int side = own.Entity != null ? own.Entity.faction : 0;
            Vector3 eye = state.position;
            found.Clear();
            foreach (var entity in candidates)
            {
                if (found.Count >= MOST) break;
                Vector3 centre = FcWorld.CentreOf(entity);
                Vector3 way = centre - eye;
                FcEmitter radar = FcEmitter.Of(entity);
                // the antenna and the seekers look forward only; the HARM targeting system hears radars to the sides too
                float ahead = Vector3.Dot(way.normalized, state.forward);
                if (ahead < 0.2f && (ahead < -0.3f || radar == null)) continue;
                if (!FcWorld.GroundClear(eye, centre + Vector3.up)) continue;

                var t = new FcTarget { id = entity.Id, position = centre, velocity = FcWorld.VelocityOf(entity), forward = entity.transform.forward };
                float section = 3f;
                var other = entity.GetComponent<AircraftController>();
                if (other != null)
                {
                    section = other.data.structure.radarSection;
                    if (other.State.afterburner > 0.05f) t.flags |= FcTarget.HOT;
                    if (FcEcm.Jams(other, eye)) t.flags |= FcTarget.JAMMING;
                }
                if (radar != null)
                {
                    section = 20f;
                    t.flags |= FcTarget.EMITTER;
                    if (radar.IsRadiating()) t.flags |= FcTarget.RADIATING;
                    t.flags |= (int)radar.type * FcTarget.TYPE;
                }
                else if (centre.y - FcWorld.Surface(centre) > AIRBORNE) t.flags |= FcTarget.AIR;
                int theirs = entity.faction;
                if (side != 0 && theirs != 0) t.flags |= side == theirs ? FcTarget.FRIEND : FcTarget.HOSTILE;
                int tenths = Mathf.Clamp(Mathf.RoundToInt(section * 10f), 1, 5000);
                t.flags |= tenths * FcTarget.SECTION;
                found.Add(t);
            }
            return true;
        }
    }

    /// <summary>The jammer: a radar finds the aircraft only nearer, a ground radar takes longer to hold it,
    /// and a radar guided missile's look is pulled off it and now and then lost until it is close</summary>
    public static class FcEcm
    {
        public const float BURN_THROUGH = 0.5f, SLOWER_TRACK = 3f, MISSILE_BURN = 5000f, MISSILE_LOSS = 0.5f, MISSILE_ERROR = 0.02f;

        /// <summary>The aircraft's jammer reaches a radar at from: with XMIT 1 only through its aft antenna</summary>
        public static bool Jams(AircraftController plane, Vector3 from)
        {
            if (plane == null || plane.Combat == null) return false;
            int mode = plane.Combat.Jamming();
            if (mode == 0) return false;
            if (mode > 1) return true;
            return Vector3.Dot(from - plane.State.position, plane.State.forward) < 0f;
        }
    }
}
