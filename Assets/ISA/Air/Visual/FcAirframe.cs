// Ported from ISA Flight Core (ISA_FC_Airframe.c). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>
    /// 機体の可動部(舵面・脚・扉・車輪・ノズル・ファン)。部品ごとのモデルは原点がヒンジにある。
    /// 最適化: 見た目が変わった部品だけ動かす。親子は同じ親の下で姿勢を合成する(FBX の拡大率を引き継がない)。
    /// </summary>
    public class FcAirframe
    {
        const float STEP = 0.1f, DOORS = 0.2f, CLOSED = 0.9f;

        struct Part
        {
            public GameObject model;
            public float angle, lift, roll, rate, placed;
            public bool shown, moved;
            public Vector3 position;
            public Quaternion pose;
            public int wheel;
        }

        readonly List<PartData> data;
        readonly Transform owner;
        readonly Transform root;
        readonly Part[] parts;
        float stickPitch, stickRoll, stickYaw, wind, nozzleAt;

        public FcAirframe(Transform owner, List<PartData> list, GearData gear)
        {
            this.owner = owner;
            data = list;
            root = new GameObject("Airframe").transform;
            root.SetParent(owner, false);
            parts = new Part[data.Count];
            for (int i = 0; i < data.Count; i++)
            {
                PartData d = data[i];
                parts[i].model = FcModels.Spawn(d.model, root, d.hinge, Quaternion.identity);
                parts[i].angle = 1000f;
                parts[i].shown = true;
                parts[i].position = d.hinge;
                parts[i].pose = Quaternion.identity;
                parts[i].wheel = Nearest(gear, d.hinge);
            }
        }

        static int Nearest(GearData gear, Vector3 hinge)
        {
            int found = -1;
            float nearest = float.MaxValue;
            for (int i = 0; i < gear.wheels.Count; i++)
            {
                Vector3 apart = gear.wheels[i].position - hinge;
                float d = apart.x * apart.x + apart.z * apart.z;
                if (d < nearest) { nearest = d; found = i; }
            }
            return found;
        }

        static float Eased(float share)
        {
            share = Mathf.Clamp01(share);
            return share * share * (3f - 2f * share);
        }

        public void Update(GearData gear, FcEnvironment environment, FcState state, FcInputs inputs, float nozzle, float dt)
        {
            if (state.Hydraulics())
            {
                float pitch = inputs.pitch, roll = inputs.roll, yaw = inputs.yaw;
                if (state.surfaces) { pitch = state.surfacePitch; roll = state.surfaceRoll; yaw = state.surfaceYaw; }
                stickPitch = FcMath.Approach(stickPitch, pitch, dt * 6f);
                stickRoll = FcMath.Approach(stickRoll, roll, dt * 6f);
                stickYaw = FcMath.Approach(stickYaw, yaw, dt * 6f);
                wind = state.alpha * Mathf.Rad2Deg;
            }
            nozzleAt = FcMath.Approach(nozzleAt, nozzle, dt * 0.8f);
            float up = 1f - Eased((state.gear - DOORS) / (1f - DOORS));
            float opened = Eased(state.gear / DOORS);
            float cycled = opened * (1f - Eased((state.gear - CLOSED) / (1f - CLOSED)));
            float lever = FcEngine.Lever(state, inputs.throttle);
            for (int i = 0; i < parts.Length; i++)
            {
                ref Part p = ref parts[i];
                if (p.model == null) continue;
                PartData d = data[i];
                bool shown = !d.gear || state.gear > DOORS + 0.1f;
                if (d.stowed) shown = state.gear < 0.02f;
                if (shown != p.shown)
                {
                    p.shown = shown;
                    p.model.SetActive(shown);
                    p.angle = 1000f;
                }
                float angle = d.offset + d.pitch * stickPitch + d.roll * stickRoll + d.yaw * stickYaw + d.throttle * lever
                    + d.flaps * state.flaps + d.airbrake * state.airbrakeOut + d.aoa * wind;
                angle = Mathf.Clamp(angle, d.min, d.max) + d.retract * up + d.door * opened + d.cycle * cycled;
                angle += d.nozzle * nozzleAt + d.hook * state.hook + d.canopy * state.canopy;
                if (d.turns != 0f)
                {
                    p.roll = Mathf.Repeat(p.roll + d.turns * state.rpm * dt, 360f);
                    angle += p.roll;
                }
                if (state.onGround) angle += d.steer * inputs.yaw;
                float lift = 0f;
                if (d.gear && d.retract != 0f && d.parent < 0 && state.gear > 0.95f) lift = Given(gear, environment, p.wheel);
                if (d.spin > 0f)
                {
                    p.rate = state.onGround ? Vector3.Dot(state.velocity, state.forward) / d.spin * Mathf.Rad2Deg : FcMath.Approach(p.rate, 0f, 4000f * dt);
                    p.roll = Mathf.Repeat(p.roll + Mathf.Clamp(p.rate * dt, -50f, 50f), 360f);
                }
                bool carried = d.parent >= 0 && d.parent < i && parts[d.parent].moved;
                p.moved = carried || Mathf.Abs(angle - p.angle) >= (d.nozzle != 0f ? 0.05f : STEP) || Mathf.Abs(lift - p.lift) >= 0.005f
                    || d.spin > 0f && Mathf.Abs(p.roll - p.placed) >= 1f;
                if (!p.moved) continue;
                p.angle = angle;
                p.lift = lift;
                p.placed = p.roll;
                Place(ref p, i, d, angle, lift);
            }
        }

        float Given(GearData gear, FcEnvironment environment, int wheel)
        {
            if (wheel < 0) return 0f;
            Vector3 place = owner.TransformPoint(gear.wheels[wheel].position);
            float ground;
            if (environment != null && wheel < environment.wheels.Count && environment.wheels[wheel].valid) ground = environment.wheels[wheel].HeightAt(place);
            else ground = FcWorld.TerrainHeight(place);
            return Mathf.Clamp(ground - place.y - gear.staticCompression, 0f, Mathf.Max(0f, gear.travel - gear.staticCompression));
        }

        void Place(ref Part p, int i, PartData d, float angle, float lift)
        {
            Quaternion rotation = Quaternion.AngleAxis(d.around, Vector3.forward) * Quaternion.AngleAxis(angle, d.axis.normalized);
            if (d.spin > 0f) rotation *= Quaternion.AngleAxis(p.roll, Vector3.right);
            Vector3 position = d.hinge + new Vector3(0f, lift, 0f);
            if (d.parent >= 0 && d.parent < i)
            {
                Part above = parts[d.parent];
                position = above.position + above.pose * (d.hinge - data[d.parent].hinge);
                rotation = above.pose * rotation;
            }
            p.position = position;
            p.pose = rotation;
            p.model.transform.SetLocalPositionAndRotation(position, rotation);
        }

        public void Delete()
        {
            foreach (Part p in parts) if (p.model != null) FcModels.Release(p.model);
            if (root != null) Object.Destroy(root.gameObject);
        }
    }
}
