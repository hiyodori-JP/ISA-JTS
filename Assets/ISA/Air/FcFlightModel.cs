// Ported from ISA Flight Core (ISA_FC_FlightModel.c). GPL-3.0-or-later.
// Six degrees of freedom: forces move the centre of gravity, the controls and the ground turn the aircraft.
// Nothing of the world is read here; the ground comes in through the environment.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    public class FcFlightModel
    {
        public const float STEP = 1f / 120f;

        readonly AircraftData data;
        readonly FcEngine engine;

        Vector3 force;
        float friction = 1f;
        float momentPitch, momentYaw, momentRoll;
        readonly List<bool> touching = new List<bool>();

        public AircraftData Data => data;

        public FcFlightModel(AircraftData data)
        {
            this.data = data;
            engine = FcEngine.Create(data.engine.type);
            for (int i = 0; i < data.gear.wheels.Count; i++) touching.Add(true);
        }

        public float Mass(FcState s) => Mathf.Max(100f, data.mass.emptyMass + data.mass.payload + s.storesMass + s.fuel);
        public Vector3 WheelOffset(int w) => data.gear.wheels[w].position - data.mass.centreOfGravity;
        public Vector3 PointOffset(int p) => data.structure.points[p] - data.mass.centreOfGravity;

        public void Step(FcState s, FcInputs inputs, FcEnvironment env, float dt)
        {
            float mass = Mass(s);
            StepSystems(s, inputs, dt);

            FcMath.SeaLevel = env.seaLevel;
            FcMath.Air(s.position.y - env.seaLevel, out float density, out float soundSpeed, out _, out float temperature);
            friction = FcMath.Friction(density, temperature);

            float speed = s.velocity.magnitude;
            float alpha = 0f, beta = 0f;
            if (speed > 2f)
            {
                float ahead = Vector3.Dot(s.velocity, s.forward);
                float above = Vector3.Dot(s.velocity, s.up);
                float aside = Vector3.Dot(s.velocity, s.right);
                alpha = Mathf.Atan2(-above, ahead);
                beta = Mathf.Asin(Mathf.Clamp(aside / speed, -1f, 1f));
            }
            float pressure = 0.5f * density * speed * speed;
            s.speed = speed;
            s.alpha = alpha;
            s.beta = beta;
            s.mach = speed / soundSpeed;
            s.indicated = speed * Mathf.Sqrt(density / FcMath.SEA_DENSITY);

            force = Vector3.zero;
            momentPitch = momentYaw = momentRoll = 0f;

            StepAir(s, env, pressure, alpha, beta);

            s.thrust = engine.Step(s, data.engine, inputs.throttle, density, s.mach, dt);
            EngineData e = data.engine;
            if (e.reverseThrust > 0f && s.onGround && inputs.airbrake && speed > 15f && s.engine == EngineState.Running)
                s.thrust = -e.reverseThrust * e.thrustMilitary * e.count;
            force += s.forward * s.thrust;

            StepGear(s, inputs, env, mass, dt);
            if (s.onGround) s.airTime = 0f; else s.airTime += dt;
            StepStructure(s, env, mass, dt);

            s.load = Vector3.Dot(force, s.up) / (mass * FcMath.GRAVITY);
            if (data.control.breakingG > 0f && !s.onGround && Mathf.Abs(s.load) > data.control.breakingG)
                Crash(s, $"the load factor broke her ({s.load:F1} g)");

            StepControls(s, inputs, mass, pressure, alpha, beta, out float pitchAccel, out float yawAccel, out float rollAccel);
            pitchAccel += momentPitch / Mathf.Max(1f, data.mass.inertiaPitch);
            yawAccel += momentYaw / Mathf.Max(1f, data.mass.inertiaYaw);
            rollAccel += momentRoll / Mathf.Max(1f, data.mass.inertiaRoll);

            Vector3 acceleration = force * (1f / mass);
            acceleration.y -= FcMath.GRAVITY;
            s.velocity += acceleration * dt;
            s.position += s.velocity * dt;

            s.pitchRate = Mathf.Clamp(s.pitchRate + pitchAccel * dt, -8f, 8f);
            s.yawRate = Mathf.Clamp(s.yawRate + yawAccel * dt, -8f, 8f);
            s.rollRate = Mathf.Clamp(s.rollRate + rollAccel * dt, -8f, 8f);
            s.Rotate(dt);

            if (s.onGround && inputs.parkingBrake && !s.crashed && s.velocity.magnitude < 0.3f
                && s.thrust < data.gear.brakeFriction * mass * FcMath.GRAVITY * 0.5f)
            {
                s.velocity.x = 0f;
                s.velocity.z = 0f;
                s.yawRate = 0f;
            }

            if (!s.crashed && env.overSea && s.position.y < env.seaLevel + 0.3f) Crash(s, "into the sea");
        }

        void Crash(FcState s, string why)
        {
            if (s.crashed) return;
            s.crashed = true;
            s.crashReason = why;
            float pitch = Mathf.Asin(Mathf.Clamp(s.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            Debug.Log($"[ISA_FC] crashed: {why}. {s.velocity.magnitude * 1.94384f:F0} kt, climbing {s.velocity.y:F1} m/s, nose {pitch:F0} deg, on the wheels {s.onGround}, gear {s.gear:F2}, {s.load:F1} g");
        }

        void StepSystems(FcState s, FcInputs inputs, float dt)
        {
            if (s.crashed) return;
            float gear = s.gear;
            if (inputs.gearDown || !data.gear.retractable) gear = 1f;
            else if (!s.onGround) gear = 0f;
            s.gear = FcMath.Approach(s.gear, gear, dt / Mathf.Max(0.1f, data.gear.retractTime));

            float hook = s.hook;
            if (inputs.hook) hook = 1f;
            else if (s.onGround && s.velocity.sqrMagnitude < 1f) hook = 0f;
            s.hook = FcMath.Approach(s.hook, hook, dt * 1.25f);

            float canopy = 0f;
            if (inputs.canopy && s.onGround && !s.crashed && s.velocity.sqrMagnitude < 15f * 15f) canopy = 1f;
            s.canopy = FcMath.Approach(s.canopy, canopy, dt * 0.2f);

            if (s.Hydraulics())
            {
                float flaps = Mathf.Clamp(inputs.flaps, 0, 2) * 0.5f;
                flaps = Mathf.Max(flaps, AutoFlaps(s));
                s.flaps = FcMath.Approach(s.flaps, flaps, dt * 0.35f);
                s.airbrakeOut = FcMath.Approach(s.airbrakeOut, inputs.airbrake ? 1f : 0f, dt * 1.2f);
            }

            AeroData aero = data.aero;
            float sweep = aero.variableSweep ? FcMath.Share(s.mach, aero.sweepStartMach, aero.sweepEndMach) : 0f;
            s.sweep = FcMath.Approach(s.sweep, sweep, aero.sweepRate * dt);
        }

        void StepAir(FcState s, FcEnvironment env, float pressure, float alpha, float beta)
        {
            if (s.speed < 2f) return;
            AeroData aero = data.aero;
            float mach = s.mach;

            float swept = Mathf.Lerp(1f, aero.sweptLift, s.sweep);
            float flapLift = aero.flapLift * s.flaps * swept;
            float slope = aero.liftSlope * swept * Mathf.Lerp(1f, aero.supersonicLiftFactor, FcMath.Share(mach, 1f, 1.8f));
            float lift = aero.liftZero + slope * alpha + flapLift;
            lift = Mathf.Clamp(lift, -aero.liftMaxNegative, aero.liftMax + flapLift);
            float past = FcMath.Share(Mathf.Abs(alpha) * Mathf.Rad2Deg, aero.stallAngle, aero.stallAngle + aero.stallWidth);
            if (past > 0f) lift = Mathf.Lerp(lift, aero.flatPlate * Mathf.Sin(2f * alpha), past);
            if (Mathf.Abs(alpha) > 90f * Mathf.Deg2Rad) lift *= 0.3f;

            float height = s.position.y - env.groundHeight;
            if (height < aero.wingSpan && height > 0f)
                lift *= 1f + aero.groundEffect * (1f - height / Mathf.Max(1f, aero.wingSpan));
            if (s.onGround) lift *= 1f - aero.spoilerLiftLoss * s.airbrakeOut;

            float wave = 0f;
            if (mach > aero.waveDragStart)
            {
                wave = aero.waveDrag * FcMath.Share(mach, aero.waveDragStart, aero.waveDragPeak);
                if (mach > aero.waveDragPeak)
                    wave = aero.waveDrag * Mathf.Lerp(1f, aero.waveDragSupersonic, FcMath.Share(mach, aero.waveDragPeak, aero.waveDragPeak + 0.8f));
            }

            float side = Mathf.Sin(alpha);
            float aslant = Mathf.Sin(beta);
            wave *= Mathf.Lerp(1f, aero.sweptWaveDrag, s.sweep);
            float induced = aero.inducedDrag * Mathf.Lerp(1f, aero.sweptInducedDrag, s.sweep);
            float parasite = (aero.dragZero + aero.dragStores + s.storesDrag) * (0.5f + 0.5f * friction);
            float drag = parasite + induced * lift * lift + wave
                + aero.dragSeparated * (past * side * side + aslant * aslant)
                + aero.dragGear * s.gear + aero.dragAirbrake * s.airbrakeOut + aero.flapDrag * s.flaps;

            Vector3 along = s.velocity * (1f / s.speed);
            float f = pressure * aero.wingArea;
            force -= along * (f * drag);

            Vector3 liftWay = Vector3.Cross(along, s.right);
            if (liftWay.sqrMagnitude > 0.01f)
            {
                liftWay.Normalize();
                force += liftWay * (f * lift);
            }
            force -= s.right * (f * aero.sideForce * Mathf.Clamp(beta, -0.5f, 0.5f));
        }

        void StepControls(FcState s, FcInputs inputs, float mass, float pressure, float alpha, float beta,
                          out float pitchAccel, out float yawAccel, out float rollAccel)
        {
            ControlData control = data.control;
            float ratio = pressure / Mathf.Max(1f, control.fullControlPressure);
            float authority = Mathf.Clamp01(ratio);
            if (s.crashed || !s.Hydraulics()) authority = 0f;
            float stability = Mathf.Min(ratio, 2f);

            float pitch = Mathf.Clamp(inputs.pitch, -1f, 1f);
            float roll = Mathf.Clamp(inputs.roll, -1f, 1f);
            float yaw = Mathf.Clamp(inputs.yaw, -1f, 1f);

            float speed = Mathf.Max(s.speed, 40f);
            float alphaDeg = alpha * Mathf.Rad2Deg;
            float stallPast = FcMath.Share(Mathf.Abs(alphaDeg), data.aero.stallAngle, data.aero.stallAngle + data.aero.stallWidth);
            if (s.onGround || s.speed < 20f) stallPast = 0f;

            float fast = Mathf.Lerp(1f, control.supersonicControl, FcMath.Share(s.mach, 1f, 1.5f));
            float pitchAccelMax = control.maxPitchAccel * Mathf.Deg2Rad * fast;
            float pitchRateMax = control.maxPitchRate * Mathf.Deg2Rad;
            bool heavy = control.flyByWire && inputs.cat3 && s.gear < 0.5f;
            float aoaMost = control.maxAoa;
            if (heavy) aoaMost = Mathf.Min(aoaMost, control.cat3Aoa);

            EngineData e = data.engine;
            float vectored = 0f;
            if (e.vectorAngle > 0f && !s.crashed)
                vectored = Mathf.Max(0f, s.thrust) * Mathf.Sin(e.vectorAngle * Mathf.Deg2Rad) * e.vectorArm;
            float pitchVector = vectored / Mathf.Max(1f, data.mass.inertiaPitch);
            float yawVector = e.vectorYaw ? vectored / Mathf.Max(1f, data.mass.inertiaYaw) : 0f;

            // pitch
            if (s.onGround)
            {
                float lifting = Mathf.Clamp01(authority * 1.7f);
                float want = pitch * 0.16f;
                float turn = Mathf.Clamp((want - s.pitchRate) / 0.08f, -pitchAccelMax, pitchAccelMax);
                pitchAccel = turn * lifting + pitch * pitchVector;
                float carry = Mathf.Max(pitch, 0f);
                if (pitch >= 0f && NoseOff()) carry = 1f;
                if (momentPitch < 0f) pitchAccel -= momentPitch / Mathf.Max(1f, data.mass.inertiaPitch) * lifting * carry;
            }
            else
            {
                float order;
                if (control.flyByWire)
                {
                    float level = s.up.y;
                    float load = pitch >= 0f ? level + pitch * (control.maxG - level) : level + pitch * (level - control.minG);
                    if (control.aoaGStart > 0f && alphaDeg > control.aoaGStart)
                    {
                        float most = alphaDeg < control.aoaGKnee
                            ? Mathf.Lerp(control.maxG, control.kneeG, FcMath.Share(alphaDeg, control.aoaGStart, control.aoaGKnee))
                            : Mathf.Lerp(control.kneeG, 1f, FcMath.Share(alphaDeg, control.aoaGKnee, control.maxAoa));
                        load = Mathf.Min(load, Mathf.Max(most, level));
                    }
                    order = FcMath.GRAVITY * ((load - level) + control.gFeedback * (load - s.load)) / speed;
                    order = Mathf.Min(order, (aoaMost - alphaDeg) * Mathf.Deg2Rad * control.aoaLimiterGain);
                    order = Mathf.Max(order, (control.minAoa - alphaDeg) * Mathf.Deg2Rad * control.aoaLimiterGain);
                }
                else
                {
                    float trim = control.trimAoa * Mathf.Deg2Rad;
                    if (control.autoTrim)
                    {
                        AeroData aero = data.aero;
                        float needed = mass * FcMath.GRAVITY * s.up.y / Mathf.Max(1f, pressure * aero.wingArea);
                        float swept = Mathf.Lerp(1f, aero.sweptLift, s.sweep);
                        trim = (needed - aero.liftZero - aero.flapLift * s.flaps * swept) / Mathf.Max(0.5f, aero.liftSlope * swept);
                        trim = Mathf.Clamp(trim, -5f * Mathf.Deg2Rad, (aero.stallAngle - 6f) * Mathf.Deg2Rad);
                    }
                    order = pitch * pitchRateMax + (trim - alpha) * control.pitchStability;
                }
                order = Mathf.Clamp(order, -pitchRateMax, pitchRateMax);
                if (control.flyByWire && s.gear > 0.5f)
                {
                    if (control.landingGains)
                        order = pitch * 0.2f - Mathf.Max(0f, alphaDeg - control.gearAoaKnee) * Mathf.Deg2Rad * 1.2f;
                    order = Mathf.Min(order, Mathf.Min(0.2f, (control.gearAoa - alphaDeg) * Mathf.Deg2Rad * control.aoaLimiterGain));
                }
                float reach = pitchAccelMax * authority + pitchVector;
                pitchAccel = Mathf.Clamp((order - s.pitchRate) / Mathf.Max(0.05f, control.pitchTime), -reach, reach)
                    - s.pitchRate * (1f - authority) * 0.3f;
                if (s.speed > 2f)
                    pitchAccel -= Mathf.Clamp(alpha, -1.5f, 1.5f) * control.pitchStability * stability * Mathf.Max(stallPast, 1f - authority);
                pitchAccel -= FcMath.Sign(alpha) * control.stallPitchDown * stallPast;
            }

            s.surfacePitch = !s.onGround && control.flyByWire
                ? Mathf.Clamp(pitchAccel / Mathf.Max(0.1f, pitchAccelMax * 0.35f) + s.pitchRate / Mathf.Max(0.1f, pitchRateMax) * 0.8f, -1f, 1f)
                : pitch;

            // roll
            float rollRateMax = control.maxRollRate * Mathf.Deg2Rad;
            if (heavy) rollRateMax *= control.cat3Roll;
            if (s.gear > 0.5f) rollRateMax *= control.gearRoll;
            float rollAccelMax = control.maxRollAccel * Mathf.Deg2Rad * fast;
            float rollOrder = roll * rollRateMax * Mathf.Lerp(1f, control.highAoaRoll, FcMath.Share(Mathf.Abs(alphaDeg), 12f, 28f));
            if (control.rollOnPath && !s.onGround && alphaDeg > 5f)
            {
                float limit = 0.55f / Mathf.Tan(Mathf.Min(alpha, 1.2f));
                rollOrder = Mathf.Clamp(rollOrder, -limit, limit);
            }
            rollAccel = Mathf.Clamp((rollOrder - s.rollRate) / Mathf.Max(0.05f, control.rollTime), -rollAccelMax, rollAccelMax) * authority
                - s.rollRate * (1f - authority) * 0.2f;
            rollAccel += FcMath.Sign(beta) * control.stallRollDrop * stallPast;
            s.surfaceRoll = !s.onGround && control.flyByWire
                ? Mathf.Clamp((rollOrder - s.rollRate) / Mathf.Max(0.1f, rollRateMax) * 1.5f + rollOrder / Mathf.Max(0.1f, rollRateMax) * 0.6f, -1f, 1f)
                : roll;
            s.surfaceYaw = yaw;
            s.surfaces = true;

            // yaw
            float yawRateMax = control.maxYawRate * Mathf.Deg2Rad;
            float yawAccelMax = control.maxYawAccel * Mathf.Deg2Rad;
            if (s.onGround)
            {
                yawAccel = (yaw * yawAccelMax - s.yawRate / Mathf.Max(0.05f, control.yawTime)) * authority * 0.5f;
            }
            else
            {
                float pedal = yaw;
                if (control.rudderFadeStart > 0f)
                    pedal *= 1f - FcMath.Share(Mathf.Abs(alphaDeg), control.rudderFadeStart, control.rudderFadeEnd);
                float yawOrder = pedal * yawRateMax - s.right.y * FcMath.GRAVITY / speed;
                float incidence = Mathf.Clamp(alpha, -0.3f, 0.5f);
                if (control.rollOnPath) yawOrder += s.rollRate * Mathf.Sin(incidence) / Mathf.Cos(incidence);
                if (control.flyByWire)
                    s.surfaceYaw = Mathf.Clamp(pedal + (yawOrder - s.yawRate) * 1.5f + rollOrder * incidence * 0.4f, -1f, 1f);
                float yawReach = yawAccelMax * authority + yawVector;
                yawAccel = Mathf.Clamp((yawOrder - s.yawRate) / Mathf.Max(0.05f, control.yawTime), -yawReach, yawReach)
                    - s.yawRate * (1f - authority) * 0.2f;
            }
            if (s.speed > 5f) yawAccel += Mathf.Clamp(beta, -1f, 1f) * control.yawStability * stability;
        }

        float EffectiveMass(FcState s, Vector3 offset, Vector3 way, float mass)
        {
            float x = Vector3.Dot(way, s.right), y = Vector3.Dot(way, s.up), z = Vector3.Dot(way, s.forward);
            float pitch = y * offset.z - z * offset.y;
            float yaw = x * offset.z - z * offset.x;
            float roll = x * offset.y - y * offset.x;
            float inverse = 1f / mass
                + pitch * pitch / Mathf.Max(1f, data.mass.inertiaPitch)
                + yaw * yaw / Mathf.Max(1f, data.mass.inertiaYaw)
                + roll * roll / Mathf.Max(1f, data.mass.inertiaRoll);
            return 1f / inverse;
        }

        void ApplyAt(FcState s, Vector3 offset, Vector3 f)
        {
            force += f;
            float x = Vector3.Dot(f, s.right), y = Vector3.Dot(f, s.up), z = Vector3.Dot(f, s.forward);
            momentPitch += y * offset.z - z * offset.y;
            momentYaw += x * offset.z - z * offset.x;
            momentRoll += x * offset.y - y * offset.x;
        }

        float LoadShare(int wheel)
        {
            float front = 0f, behind = 0f;
            int fronts = 0, behinds = 0;
            int count = data.gear.wheels.Count;
            for (int i = 0; i < count; i++)
            {
                float z = WheelOffset(i).z;
                if (z >= 0f) { front += z; fronts++; } else { behind -= z; behinds++; }
            }
            if (fronts == 0 || behinds == 0) return 1f / count;
            front /= fronts;
            behind /= behinds;
            float length = Mathf.Max(0.1f, front + behind);
            return WheelOffset(wheel).z >= 0f ? behind / length / fronts : front / length / behinds;
        }

        float AutoFlaps(FcState s)
        {
            AeroData aero = data.aero;
            if (!aero.autoFlaps || s.engine != EngineState.Running) return 0f;
            float knots = s.indicated * 1.944f;
            if (s.gear > 0.5f) return 1f - FcMath.Share(knots, aero.autoFlapGearFull, aero.autoFlapGearNone);
            if (s.onGround) return 0f;
            return 1f - FcMath.Share(knots, aero.autoFlapCleanFull, aero.autoFlapCleanNone);
        }

        bool NoseOff()
        {
            int count = data.gear.wheels.Count;
            if (count < 2 || touching.Count < count) return false;
            int nose = 0;
            for (int w = 1; w < count; w++) if (WheelOffset(w).z > WheelOffset(nose).z) nose = w;
            return !touching[nose];
        }

        void StepGear(FcState s, FcInputs inputs, FcEnvironment env, float mass, float dt)
        {
            GearData gear = data.gear;
            s.onGround = false;
            int count = gear.wheels.Count;
            if (s.gear < 0.95f || count == 0 || env.wheels.Count < count) return;

            float foremost = 0f, aftmost = 0f;
            for (int w = 0; w < count; w++)
            {
                foremost = Mathf.Max(foremost, WheelOffset(w).z);
                aftmost = Mathf.Min(aftmost, WheelOffset(w).z);
            }
            float tightest = Mathf.Atan2(gear.steerLoad * FcMath.GRAVITY * (foremost - aftmost), Mathf.Max(1f, s.speed * s.speed));
            float steered = 0f;
            bool holding = false;

            for (int i = 0; i < count; i++)
            {
                FcContact contact = env.wheels[i];
                Vector3 offset = WheelOffset(i);
                Vector3 place = s.position + s.Turned(offset);
                float depth = contact.valid ? contact.HeightAt(place) - place.y : 0f;
                if (depth <= 0f) { touching[i] = false; continue; }
                s.onGround = true;

                Vector3 velocity = s.PointVelocity(offset);
                Vector3 normal = contact.normal;
                float sink = -Vector3.Dot(velocity, normal);
                if (!touching[i] && sink > gear.maxSinkRate)
                    Crash(s, $"wheel {i} touched down at {sink:F1} m/s, more than maxSinkRate");
                touching[i] = true;

                float share = LoadShare(i);
                float stiffness = share * mass * FcMath.GRAVITY / Mathf.Max(0.02f, gear.staticCompression);
                float heavyMass = EffectiveMass(s, offset, normal, mass) / count;
                float damper = Mathf.Min(2f * gear.damping * Mathf.Sqrt(stiffness * share * mass), 0.5f * heavyMass / dt);
                float load = stiffness * Mathf.Min(depth, gear.travel) + damper * sink;
                float knee = gear.staticCompression * 1.25f;
                if (depth > knee) load += stiffness * 4f * (Mathf.Min(depth, gear.travel) - knee);
                if (depth > gear.travel) load += stiffness * 6f * (depth - gear.travel);
                if (load <= 0f) continue;
                load = Mathf.Min(load, mass * FcMath.GRAVITY * 8f);

                Vector3 ahead = s.forward - normal * Vector3.Dot(s.forward, normal);
                if (ahead.sqrMagnitude < 0.01f) { ApplyAt(s, offset, normal * load); continue; }
                ahead.Normalize();
                Vector3 aside = Vector3.Cross(normal, ahead);

                Wheel wheel = gear.wheels[i];
                if (wheel.steer != 0f && !s.crashed)
                {
                    float fade = Mathf.Lerp(1f, gear.steerAtSpeed, FcMath.Share(s.speed, 5f, gear.steerFadeSpeed));
                    float most = Mathf.Min(wheel.steer * fade * Mathf.Deg2Rad, tightest);
                    float angle = Mathf.Clamp(inputs.yaw, -1f, 1f) * most;
                    Vector3 turned = ahead * Mathf.Cos(angle) + aside * Mathf.Sin(angle);
                    aside = aside * Mathf.Cos(angle) - ahead * Mathf.Sin(angle);
                    ahead = turned;
                    holding = true;
                    steered = Vector3.Dot(velocity, s.forward) * Mathf.Tan(angle) / Mathf.Max(1f, foremost - aftmost);
                    if (offset.z < 0f) steered = -steered;
                }

                float brake = 0f;
                if (wheel.brake) brake = inputs.parkingBrake ? 1f : Mathf.Clamp01(inputs.brake);

                float slip = Vector3.Dot(velocity, aside);
                float roll = Vector3.Dot(velocity, ahead);
                float sideGrip = Mathf.Min(gear.gripStiffness * load, 0.4f * EffectiveMass(s, offset, aside, mass) / count / dt);
                float rollGrip = Mathf.Min(gear.gripStiffness * load * 4f, 0.4f * EffectiveMass(s, offset, ahead, mass) / count / dt);
                float sideLimit = gear.sideFriction * load;
                float rollLimit = (gear.rollingFriction + gear.brakeFriction * brake) * load;
                if (s.crashed) rollLimit = gear.sideFriction * load;

                ApplyAt(s, offset, normal * load + ahead * Mathf.Clamp(-roll * rollGrip, -rollLimit, rollLimit));
                Vector3 raised = offset;
                raised.y = offset.y * (1f - Mathf.Clamp01(gear.tipResistance));
                ApplyAt(s, raised, aside * Mathf.Clamp(-slip * sideGrip, -sideLimit, sideLimit));
            }

            if (holding && s.speed > 0.5f)
                momentYaw += (steered - s.yawRate) * gear.yawHold * data.mass.inertiaYaw;
        }

        void StepStructure(FcState s, FcEnvironment env, float mass, float dt)
        {
            StructureData st = data.structure;
            int count = st.points.Count;
            if (count == 0 || env.points.Count < count) return;

            bool gearDown = s.gear > 0.95f;
            float impact = st.crashImpactSpeed * (gearDown ? 2f : 1f);

            for (int i = 0; i < count; i++)
            {
                FcContact contact = env.points[i];
                if (!contact.valid) continue;
                Vector3 offset = PointOffset(i);
                Vector3 place = s.position + s.Turned(offset);
                float depth = contact.HeightAt(place) - place.y;
                if (depth <= 0f) continue;

                Vector3 velocity = s.PointVelocity(offset);
                Vector3 normal = contact.normal;
                float sink = -Vector3.Dot(velocity, normal);
                Vector3 sliding = velocity + normal * sink;
                float slide = sliding.magnitude;
                if (sink > impact || !gearDown && slide > st.crashSlideSpeed)
                    Crash(s, $"point {i} of the airframe {st.points[i]} hit the ground: {sink:F1} m/s into it, sliding {slide:F1} m/s");

                float heavyMass = EffectiveMass(s, offset, normal, mass) / count;
                float load = heavyMass * (300f * Mathf.Min(depth, 0.5f) + 25f * sink);
                if (load <= 0f) continue;
                Vector3 f = normal * load;
                if (slide > 0.01f)
                {
                    float grip = Mathf.Min(st.slideFriction * load, slide * 0.4f * mass / count / dt);
                    f -= sliding * (grip / slide);
                }
                ApplyAt(s, offset, f);
            }
        }
    }
}
