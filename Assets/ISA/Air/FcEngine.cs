// Ported from ISA Flight Core (ISA_FC_Engine.c). GPL-3.0-or-later.
using UnityEngine;

namespace ISA.Air
{
    public abstract class FcEngine
    {
        /// <summary>One step of all engines. Returns the thrust along the nose [N]</summary>
        public abstract float Step(FcState state, EngineData data, float throttle, float density, float mach, float dt);

        public static FcEngine Create(EngineType type) => new JetEngine();

        /// <summary>How far the nozzle stands open, 0 shut .. 1 wide</summary>
        public static float Nozzle(FcState s, float idle)
        {
            if (s.afterburner > 0.02f) return 0.2f + 0.8f * Mathf.Clamp01(s.afterburner);
            float power = Mathf.Clamp01((s.rpm - idle) / Mathf.Max(0.05f, 1f - idle));
            return Mathf.Min(1f, 1.1f - 1.02f * power);
        }

        public static void Toggle(FcState s)
        {
            if (s.engine == EngineState.Off)
            {
                if (s.crashed || s.fuel <= 0f) return;
                s.engine = EngineState.Starting;
                s.startTimer = 0f;
                return;
            }
            s.engine = EngineState.Off;
            s.throttleIdle = false;
        }

        public static float Lever(FcState s, float throttle)
        {
            if (s.detent && s.engine != EngineState.Running && !s.throttleIdle) return -0.15f;
            return throttle;
        }
    }

    public class JetEngine : FcEngine
    {
        const float TROPOPAUSE_DENSITY = 0.3639f;

        public override float Step(FcState s, EngineData d, float throttle, float density, float mach, float dt)
        {
            if (s.crashed || s.fuel <= 0f) s.engine = EngineState.Off;

            if (s.engine == EngineState.Off)
            {
                s.rpm = FcMath.Lag(s.rpm, 0f, d.shutdownTime, dt);
                s.afterburner = 0f;
                return 0f;
            }

            if (s.engine == EngineState.Starting)
            {
                s.startTimer += dt;
                float crank = s.startTimer - d.jfsTime;
                if (crank > 0f)
                {
                    float share = Mathf.Clamp01(crank / Mathf.Max(d.startTime - d.jfsTime, 0.1f));
                    if (share > 0.35f && s.detent && !s.throttleIdle)
                    {
                        share = 0.35f;
                        s.startTimer = d.jfsTime + share * (d.startTime - d.jfsTime);
                    }
                    float turned = 0.2f * share / 0.35f;
                    if (share >= 0.35f) turned = 0.2f + (d.idleRpm - 0.2f) * (share - 0.35f) / 0.65f;
                    s.rpm = Mathf.Max(s.rpm, turned);
                }
                if (s.startTimer >= d.startTime) s.engine = EngineState.Running;
                return 0f;
            }

            float detent = Mathf.Clamp(d.afterburnerDetent, 0.1f, 1f);
            if (d.thrustAfterburner <= 0f) detent = 1f;
            float order = Mathf.Clamp01(throttle / detent);
            float target = d.idleRpm + (1f - d.idleRpm) * order;
            float time = target < s.rpm ? d.spoolDownTime : d.spoolUpTime;
            s.rpm = FcMath.Lag(s.rpm, target, time, dt);

            float burner = 0f;
            if (detent < 1f && throttle > detent + 0.005f && s.rpm > 0.95f)
                burner = d.afterburnerLeast + (1f - d.afterburnerLeast) * FcMath.Share(throttle, detent, 1f);
            s.afterburner = FcMath.Lag(s.afterburner, burner, d.afterburnerTime, dt);

            float power = FcMath.Share(s.rpm, d.idleRpm, 1f);
            float thin = Mathf.Pow(density / FcMath.SEA_DENSITY, d.densityPower);
            if (density < TROPOPAUSE_DENSITY)
                thin = Mathf.Pow(TROPOPAUSE_DENSITY / FcMath.SEA_DENSITY, d.densityPower) * density / TROPOPAUSE_DENSITY;
            float fade = 1f - FcMath.Share(mach, d.thrustMachLimit - 0.2f, d.thrustMachLimit);

            float military = d.thrustMilitary * Mathf.Lerp(d.idleThrust, 1f, power)
                * Mathf.Max(0f, 1f + d.ramMilitaryA * mach + d.ramMilitaryB * mach * mach);
            float full = d.thrustAfterburner * Mathf.Max(0f, 1f + d.ramAfterburnerA * mach + d.ramAfterburnerB * mach * mach);
            float thrust = military;
            if (s.afterburner > 0.001f) thrust = military + Mathf.Max(0f, full - military) * s.afterburner;

            float flow = Mathf.Lerp(d.fuelIdle, d.fuelMilitary, power) + (d.fuelAfterburner - d.fuelMilitary) * s.afterburner;
            flow *= Mathf.Max(thin, 0.05f);
            s.fuel = Mathf.Max(0f, s.fuel - flow * d.count * d.fuelScale * dt);

            return thrust * thin * fade * d.count;
        }
    }
}
