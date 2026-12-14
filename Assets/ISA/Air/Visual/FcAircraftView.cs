// Ported from ISA Flight Core (ISA_FC_AircraftComponent.c: what every machine shows). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>可動部・効果・灯火・音。どの機体にも付く(AircraftController が作る)。描画しない機械では作らない</summary>
    public class FcAircraftView : MonoBehaviour
    {
        AircraftController plane;
        FcAirframe airframe;
        FcEffects effects;
        public FcAircraftLights Lamps { get; private set; }
        /// <summary>自分が操縦席にいる(FcPilot が入れる)</summary>
        [System.NonSerialized] public bool seated, aboard;
        readonly FcRwr rwr = new FcRwr();
        readonly List<FcThreat> heard = new List<FcThreat>();

        public void Init(AircraftController owner)
        {
            plane = owner;
            if (plane.data.parts != null && plane.data.parts.Count > 0)
                airframe = new FcAirframe(transform, plane.data.parts, plane.data.gear);
            effects = new FcEffects(transform, plane.data);
            Lamps = new FcAircraftLights(transform);
            plane.Audio = new FcAudio(transform);
        }

        void LateUpdate()
        {
            if (plane == null) return;
            float dt = Time.deltaTime;
            FcState state = plane.State;
            airframe?.Update(plane.data.gear, plane.Environment, state, plane.Inputs, FcEngine.Nozzle(state, plane.data.engine.idleRpm), dt);
            Camera cam = Camera.main;
            if (cam != null) effects.Update(state, plane.data, cam.transform.position, dt);
            Lamps.Update(state, plane.Inputs.lights);
            plane.Audio?.Update(state, plane.Inputs, plane.data, seated, aboard, dt);
            // 操縦している機体に照射しているレーダー(受信機)
            if (aboard && plane.Combat != null && rwr.Look(plane, dt, heard))
                foreach (FcThreat t in heard) FcThreats.Put(t.id, t.position, t.code, t.level);
        }

        void OnDestroy()
        {
            airframe?.Delete();
            effects?.Stop();
            Lamps?.Delete();
            plane?.Audio?.Stop();
        }
    }
}
