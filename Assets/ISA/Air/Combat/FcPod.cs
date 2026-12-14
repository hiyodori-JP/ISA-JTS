// Ported from ISA Flight Core (ISA_FC_Pod.c). GPL-3.0-or-later.
using ISA.Core;
using UnityEngine;

namespace ISA.Air
{
    public enum PodTrack { SLAVE, AREA, POINT, INR }
    public enum PodSensor { WHOT, BHOT, TV }
    public enum Soi { FCR, TGP, WPN, HAD }

    /// <summary>The targeting pod (AN/AAQ-33) on the pilot's machine: where its turret looks, how it holds on, its cameras</summary>
    public class FcTargetPod
    {
        const float XR_TIME = 3f, REACH = 40000f, LASER_REACH = 20000f, SEARCH = 20f;
        static readonly string[] TvNames = { "TV WIDE", "TV PIP", "TV" };

        public bool aboard;
        public float powered, startTime = 60f;
        public bool overrideStandby, air;
        public PodTrack track = PodTrack.SLAVE;
        public PodSensor sensor = PodSensor.WHOT;
        int flirFov, tvFov;
        public bool xr;
        float xrTime;
        public float zoom = 1f;
        public bool snowplow;
        float snowAcross, snowDown = 10f;
        public bool lst, spotFound;
        int spot = -1;
        public Vector3 point;
        Vector3 drift;
        public int target;
        public bool masked, free, isTarget;
        bool keep, moved;
        public float range;
        bool slewing, acquire;
        float slewed;
        public int ownId;    // whose laser is ours, for the spot tracker

        public FcTargetPod() => WorldSpace.OriginShifted += d => point += d;

        public bool Ready() => aboard && powered >= startTime;
        public bool Active() => Ready() && !overrideStandby;
        public float Warm() => Mathf.Clamp01(powered / Mathf.Max(1f, startTime));

        public Vector3 Direction(Vector3 eye)
        {
            Vector3 way = point - eye;
            return way.sqrMagnitude < 1f ? Vector3.forward : way.normalized;
        }

        public bool Sharp() => xr && xrTime >= XR_TIME;

        float Optics()
        {
            if (sensor == PodSensor.TV) return tvFov == 2 ? 0.5f : tvFov == 1 ? 1f : 3.6f;
            return flirFov == 1 ? 1f : 3.6f;
        }

        public float View() => Sharp() ? Optics() / 3f : Optics() / zoom;
        public bool Inset() => sensor == PodSensor.TV && tvFov == 1;
        public string ViewName() => sensor == PodSensor.TV ? TvNames[tvFov] : flirFov == 1 ? "NARO" : "WIDE";

        public void CycleSensor() { sensor = (PodSensor)(((int)sensor + 1) % 3); xrTime = 0f; }

        public void CycleFov(int step)
        {
            if (sensor == PodSensor.TV) tvFov = (tvFov + step + 3) % 3;
            else flirFov = (flirFov + step + 2) % 2;
            xrTime = 0f;
        }

        public void ToggleXr()
        {
            xr = !xr;
            xrTime = 0f;
            if (xr) zoom = 1f;
        }

        public void Zoom(float way, float dt)
        {
            if (!xr) zoom = Mathf.Clamp(zoom * Mathf.Pow(2f, way * 1.4f * dt), 1f, 32f);
        }

        public void Slave()
        {
            track = PodTrack.SLAVE;
            target = 0;
            acquire = lst = spotFound = moved = keep = false;
            drift = Vector3.zero;
        }

        public void TrackArea()
        {
            if (air) return;
            track = PodTrack.AREA;
            target = 0;
            snowplow = acquire = false;
            drift = Vector3.zero;
        }

        public void TrackInertial()
        {
            if (air) return;
            track = PodTrack.INR;
            target = 0;
            snowplow = acquire = false;
        }

        /// <summary>Takes the object in the middle of the picture. Without one the ground is held instead</summary>
        public void TrackPoint(Vector3 eye)
        {
            float now = FcWorld.Now;
            Vector3 way = Direction(eye);
            float best = Mathf.Cos(Mathf.Max(0.4f, View() * 0.2f) * Mathf.Deg2Rad);
            int found = 0;
            foreach (var t in FcContacts.Targets)
            {
                if (t.IsAir() != air) continue;
                float on = Vector3.Dot((t.At(now) - eye).normalized, way);
                if (on > best) { best = on; found = t.id; }
            }
            snowplow = acquire = false;
            if (found == 0) { TrackArea(); return; }
            track = PodTrack.POINT;
            target = found;
        }

        public void ToggleSnowplow()
        {
            if (air) return;
            bool on = !snowplow;
            Slave();
            snowplow = on;
            snowAcross = 0f;
            snowDown = 10f;
        }

        public void ToggleSpotTracker()
        {
            if (air) return;
            bool on = !lst;
            Slave();
            lst = on;
        }

        /// <summary>The cursor keys. true if the line of sight moved</summary>
        public bool Slew(Vector3 eye, float across, float away, float dt)
        {
            slewing = Mathf.Abs(across) > 0.1f || Mathf.Abs(away) > 0.1f;
            if (!slewing || !Active()) { slewed = 0f; return false; }
            slewed += dt;
            float rate = View() * (0.8f + 4f * FcMath.Share(slewed, 0.2f, 1.2f)) * dt;
            moved = true;
            xrTime = 0f;
            lst = spotFound = false;
            if (snowplow)
            {
                rate = Mathf.Max(rate, 4f * dt);
                snowAcross = Mathf.Clamp(snowAcross + across * rate, -60f, 60f);
                snowDown = Mathf.Clamp(snowDown - away * rate, 2f, 80f);
                return true;
            }
            if (track == PodTrack.POINT) { target = 0; acquire = true; }
            Vector3 way = Direction(eye);
            float r = Vector3.Distance(point, eye);
            Vector3 right = Vector3.Cross(Vector3.up, way).normalized;
            Vector3 up = Vector3.Cross(way, right);
            way = (way + right * (across * rate * Mathf.Deg2Rad) + up * (away * rate * Mathf.Deg2Rad)).normalized;
            if (air) { point = eye + way * r; return true; }
            way.y = Mathf.Min(way.y, FcMaverickSight.Highest(eye));
            point = FcMaverickSight.Ground(eye, way.normalized);
            return true;
        }

        /// <summary>air: the master mode is an air to air one. aim: what the pod looks at while it is slaved</summary>
        public void Update(FcState state, Vector3 eye, float dt, bool isAir, Vector3 aim)
        {
            if (!aboard) { powered = 0f; spotFound = false; Slave(); return; }
            powered += dt;
            if (isAir != air)
            {
                air = isAir;
                snowplow = false;
                bool stayed = keep || moved || track != PodTrack.SLAVE;
                Slave();
                keep = stayed;
            }
            if (!Active()) { masked = false; return; }
            float now = FcWorld.Now;
            Vector3 before = point;
            if (snowplow)
            {
                Vector3 ahead = FcRadar.Level(state);
                Vector3 aside = new Vector3(ahead.z, 0f, -ahead.x);
                float turn = snowAcross * Mathf.Deg2Rad, down = snowDown * Mathf.Deg2Rad;
                Vector3 way = (ahead * Mathf.Cos(turn) + aside * Mathf.Sin(turn)) * Mathf.Cos(down) - Vector3.up * Mathf.Sin(down);
                point = FcMaverickSight.Ground(eye, way);
            }
            else if (lst) Search(eye, aim);
            else if (track == PodTrack.SLAVE)
            {
                if (isTarget && !slewing) { point = aim; keep = true; moved = false; }
                else if (!slewing && !(free && (keep || moved))) point = aim;
            }
            else if (track == PodTrack.POINT)
            {
                if (acquire && !slewing) TrackPoint(eye);
                else if (target != 0)
                {
                    FcTarget held = FcContacts.Find(target);
                    if (held != null) { point = held.At(now); drift = held.velocity; }
                    else if (air) Slave();
                    else TrackInertial();
                }
            }
            else if (track == PodTrack.INR && !slewing) point += drift * dt;
            if (track == PodTrack.INR && slewing && dt > 0f) drift = (point - before) / dt;
            range = Vector3.Distance(point, eye);
            masked = Masked(state, Direction(eye));
            if (masked && (track == PodTrack.POINT || track == PodTrack.AREA))
            {
                if (air) Slave(); else TrackInertial();
            }
            xrTime = xr && track != PodTrack.SLAVE && !slewing ? xrTime + dt : 0f;
        }

        /// <summary>The turret hangs under the intake, right of the centre line: what is above and behind is hidden</summary>
        static bool Masked(FcState s, Vector3 way)
        {
            float right = Vector3.Dot(way, s.right), up = Vector3.Dot(way, s.up), front = Vector3.Dot(way, s.forward);
            return up > 0.42f || front < 0f && up > 0.09f || right < -0.7f && up > -0.1f;
        }

        public bool CanLase(Vector3 eye) =>
            Active() && !air && !masked && range < LASER_REACH && FcWorld.GroundClear(eye, point + Vector3.up * 2f);

        /// <summary>The spot tracker looks for someone else's laser round where the system point is</summary>
        void Search(Vector3 eye, Vector3 aim)
        {
            if (spotFound)
            {
                FcSpot held = FcLaser.Heard.Of(spot);
                if (held != null) { point = held.position; return; }
                spotFound = false;
            }
            else point = aim;
            Vector3 way = Direction(eye);
            float widest = Mathf.Cos(SEARCH * Mathf.Deg2Rad);
            foreach (FcSpot s in FcLaser.Heard.Spots)
            {
                Vector3 to = s.position - eye;
                float d = to.magnitude;
                if (s.owner == ownId || s.code != FcLaser.LstCode || d > REACH || Vector3.Dot(to, way) < widest * d) continue;
                if (!FcWorld.GroundClear(eye, s.position + Vector3.up * 2f)) continue;
                spotFound = true;
                spot = s.owner;
                point = s.position;
                return;
            }
        }
    }
}
