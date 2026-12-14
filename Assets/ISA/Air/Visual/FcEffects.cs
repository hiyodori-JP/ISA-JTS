// Ported from ISA Flight Core (ISA_FC_Effects.c). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>
    /// エンジンの炎・煙・飛行機雲・翼端の渦・衝撃波の雲・水しぶき・タイヤの煙。見た目だけで、各機械が自分で作る。
    /// 最適化: 遠い機体は飛行機雲だけ。強さが変わらないときは何もしない(FcFx.Show)。
    /// </summary>
    public class FcEffects
    {
        const float SPRAY_HIGH = 25f, SEEN = 7000f, SEEN_CONTRAIL = 40000f;

        class Nozzle { public ParticleSystem flame, diamonds, glow, smoke, contrail; public Vector3 at; }

        readonly Transform owner;
        readonly FxData fx;
        readonly List<Nozzle> nozzles = new List<Nozzle>();
        readonly List<ParticleSystem> close = new List<ParticleSystem>();
        readonly List<Vector3> tyres = new List<Vector3>();
        readonly ParticleSystem tipLeft, tipRight, strakeLeft, strakeRight, cone;
        bool seen, ground;
        float rpm, spray;

        public FcEffects(Transform owner, AircraftData data)
        {
            this.owner = owner;
            fx = data.fx;
            foreach (Vector3 at in fx.nozzles)
            {
                var n = new Nozzle { at = at };
                n.flame = Make(FxKind.Flame, at);
                n.diamonds = Make(FxKind.Nozzle, at - new Vector3(0, 0, 2.2f));
                n.glow = Make(FxKind.Nozzle, at);
                n.smoke = Make(FxKind.Smoke, at - new Vector3(0, 0, 1.5f));
                n.contrail = FcFx.Attach(owner, FxKind.Contrail, at - new Vector3(0, 0, 9f));
                nozzles.Add(n);
            }
            tipRight = Make(FxKind.Vortex, fx.wingtip);
            tipLeft = Make(FxKind.Vortex, Mirrored(fx.wingtip));
            if (fx.strakes)
            {
                strakeRight = Make(FxKind.Vortex, fx.strake);
                strakeLeft = Make(FxKind.Vortex, Mirrored(fx.strake));
            }
            cone = Make(FxKind.Cone, fx.body);
            foreach (Wheel wheel in data.gear.wheels) if (wheel.brake) tyres.Add(wheel.position);
        }

        static Vector3 Mirrored(Vector3 v) => new Vector3(-v.x, v.y, v.z);

        ParticleSystem Make(FxKind kind, Vector3 at)
        {
            ParticleSystem made = FcFx.Attach(owner, kind, at);
            close.Add(made);
            return made;
        }

        public void Stop()
        {
            foreach (ParticleSystem ps in close) FcFx.Show(ps, 0f, 0f);
            foreach (Nozzle n in nozzles) FcFx.Show(n.contrail, 0f, 0f);
            seen = false;
        }

        public void Update(FcState state, AircraftData data, Vector3 camera, float dt)
        {
            float away = Vector3.Distance(camera, state.position);
            float height = state.position.y - FcWorld.SeaLevel;
            float contrail = 0f;
            if (away < SEEN_CONTRAIL && !state.crashed && state.engine == EngineState.Running)
                contrail = FcMath.Share(height, fx.contrailHeight, fx.contrailHeight + 400f);
            foreach (Nozzle n in nozzles) FcFx.Show(n.contrail, contrail, 0.4f);
            if (away > SEEN || state.crashed)
            {
                foreach (ParticleSystem ps in close) FcFx.Show(ps, 0f, 0f);
                seen = false;
                return;
            }
            Spray(state, dt);
            float idle = data.engine.idleRpm;
            float power = FcMath.Share(state.rpm, idle, 1f);
            float burner = state.afterburner;
            float flame = burner > 0.02f ? 0.4f + 0.6f * burner : 0f;
            float diamonds = FcMath.Share(burner, 0.35f, 0.8f);
            float glow = Mathf.Min(1f, power * 0.7f + burner);
            float smoke = burner < 0.02f ? FcMath.Share(power, 0.55f, 1f) : 0f;
            foreach (Nozzle n in nozzles)
            {
                FcFx.Show(n.flame, flame, 160f, 0.65f + 0.35f * burner);
                FcFx.Show(n.diamonds, diamonds, 60f, 0.4f);
                FcFx.Show(n.glow, glow, 40f, 0.6f);
                FcFx.Show(n.smoke, smoke, 30f, 0.6f);
            }
            float wet = 1f + 0.5f * FcWeather.Rain;
            wet *= 1f - FcMath.Share(height, 2500f, 7000f);
            float alpha = state.alpha * Mathf.Rad2Deg;
            float tips = 0f, strakes = 0f, vapour = 0f;
            if (!state.onGround && state.speed > 80f)
            {
                tips = Mathf.Max(FcMath.Share(state.load * wet, 3.8f, 6.5f), FcMath.Share(alpha * wet, 13f, 22f));
                strakes = FcMath.Share(state.load * wet, 4.8f, 8f) * FcMath.Share(alpha, 8f, 15f);
                vapour = FcMath.Share(state.mach, 0.92f, 0.95f) * (1f - FcMath.Share(state.mach, 0.99f, 1.03f)) * FcMath.Share(wet, 0.55f, 1f);
            }
            FcFx.Show(tipLeft, tips, 1.2f, 0.6f + 0.4f * tips);
            FcFx.Show(tipRight, tips, 1.2f, 0.6f + 0.4f * tips);
            if (strakeLeft != null)
            {
                FcFx.Show(strakeLeft, strakes, 1.2f, 0.5f + 0.5f * strakes);
                FcFx.Show(strakeRight, strakes, 1.2f, 0.5f + 0.5f * strakes);
            }
            FcFx.Show(cone, vapour, 60f, 0.7f + 0.3f * vapour);
            if (seen)
            {
                if (state.engine == EngineState.Starting && rpm < 0.2f && state.rpm >= 0.2f)
                    foreach (Nozzle n in nozzles) FcFx.Burst(FxKind.StartPuff, owner.TransformPoint(n.at), 20);
                if (!ground && state.onGround && state.speed > 30f)
                    foreach (Vector3 tyre in tyres) FcFx.Burst(FxKind.Tyre, owner.TransformPoint(tyre), 12, 0.6f);
            }
            seen = true;
            ground = state.onGround;
            rpm = state.rpm;
        }

        /// <summary>海面すれすれで巻き上げる水しぶき</summary>
        void Spray(FcState state, float dt)
        {
            if (state.onGround) return;
            float height = state.position.y - FcWorld.SeaLevel;
            if (height >= SPRAY_HIGH || !FcWorld.IsWater(state.position)) return;
            float strength = (1f - FcMath.Share(height, 4f, SPRAY_HIGH)) * FcMath.Share(state.speed, 50f, 140f);
            spray += strength * 40f * dt;
            if (spray < 1f) return;
            Vector3 flat = new Vector3(state.velocity.x, 0, state.velocity.z).normalized;
            Vector3 at = new Vector3(state.position.x, FcWorld.SeaLevel + 0.3f, state.position.z) - flat * 4f;
            FcFx.Burst(FxKind.Spray, at, (int)spray, 0.6f + 0.6f * strength);
            spray -= (int)spray;
        }
    }
}
