// Ported from ISA Flight Core (ISA_FC_State.c). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    public enum EngineState : byte { Off, Starting, Running }

    /// <summary>What the pilot orders</summary>
    [System.Serializable]
    public class FcInputs
    {
        public float pitch;        // -1..1, + nose up
        public float roll;         // -1..1, + right wing down
        public float yaw;          // -1..1, + nose right
        public float throttle;     // 0..1
        public bool gearDown = true;
        public int flaps;          // 0 up, 1 half, 2 full
        public bool airbrake;
        public bool hook;
        public bool canopy;
        public float brake;        // 0..1
        public bool parkingBrake = true;
        public bool cat3;
        public int lights;

        public void Neutral() { pitch = 0; roll = 0; yaw = 0; brake = 0; }
    }

    /// <summary>The ground under one point</summary>
    public class FcContact
    {
        public bool valid;
        public Vector3 point;
        public Vector3 normal = Vector3.up;

        public float HeightAt(Vector3 position)
        {
            if (normal.y < 0.2f) return point.y;
            return point.y - (normal.x * (position.x - point.x) + normal.z * (position.z - point.z)) / normal.y;
        }
    }

    public class FcEnvironment
    {
        public readonly List<FcContact> wheels = new List<FcContact>();
        public readonly List<FcContact> points = new List<FcContact>();
        public float seaLevel;
        public bool overSea;
        public float groundHeight;
    }

    /// <summary>Motion of an aircraft. The position is that of the centre of gravity (local Unity space)</summary>
    [System.Serializable]
    public class FcState
    {
        public Vector3 position;
        public Vector3 velocity;
        public Vector3 right = Vector3.right;
        public Vector3 up = Vector3.up;
        public Vector3 forward = Vector3.forward;
        public float rollRate, pitchRate, yawRate;   // [rad/s]

        public EngineState engine;
        public float startTimer;
        public bool throttleIdle;
        public bool detent;
        public float rpm;
        public float afterburner;
        public float fuel;
        public float storesMass;
        public float storesDrag;
        public float gear = 1f;
        public float flaps;
        public float airbrakeOut;
        public float hook;
        public float canopy;
        public float sweep;
        public bool onGround;
        public float airTime;
        public bool crashed;
        public string crashReason;
        public float surfacePitch, surfaceRoll, surfaceYaw;
        public bool surfaces;
        public bool epu;

        public bool Hydraulics() => rpm > 0.3f || epu;

        public float alpha, beta;    // [rad]
        public float speed;          // [m/s]
        public float indicated;      // [m/s]
        public float mach;
        public float load = 1f;      // [g]
        public float thrust;         // [N]

        public Vector3 Turned(Vector3 o) => right * o.x + up * o.y + forward * o.z;

        public Vector3 PointVelocity(Vector3 o)
        {
            Vector3 rightDot = forward * -yawRate + up * -rollRate;
            Vector3 upDot = forward * -pitchRate + right * rollRate;
            Vector3 forwardDot = up * pitchRate + right * yawRate;
            return velocity + rightDot * o.x + upDot * o.y + forwardDot * o.z;
        }

        public void Rotate(float dt)
        {
            Vector3 f = forward + (up * pitchRate + right * yawRate) * dt;
            Vector3 u = up + (forward * -pitchRate + right * rollRate) * dt;
            Orient(f, u);
        }

        public void Orient(Vector3 f, Vector3 u)
        {
            f.Normalize();
            u -= f * Vector3.Dot(u, f);
            if (u.sqrMagnitude < 0.000001f) return;
            u.Normalize();
            forward = f;
            up = u;
            right = Vector3.Cross(u, f);
        }

        public Quaternion Rotation => Quaternion.LookRotation(forward, up);
    }
}
