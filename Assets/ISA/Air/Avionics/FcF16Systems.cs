// Ported from ISA Flight Core (ISA_FC_F16Systems.c). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>The F-16's power, start and engine systems after the start-up checklist (JFS, hot start, EPU, ENG FEED, OBOGS...)</summary>
    public class FcF16Systems
    {
        const float GENERATOR_RPM = 0.55f, LIGHT_OFF_RPM = 0.20f, BLEED_RPM = 0.80f, HYDRAZINE_TIME = 600f, EPU_SPOOL = 2f,
            HOT_START_TIME = 4f, FEED_HEIGHT = 5000f, FEED_TIME = 10f, CABIN_HEIGHT = 7600f, EQUIP_TIME = 180f;

        public bool epuRunning;
        public float hydrazine = 1f;
        public bool sec, engineFault, oxygenLow;
        bool hotStart;
        float hotTimer, epuSpool, feedOff, noCooling;
        bool wasMainOnline;

        public static bool Fits(AircraftController plane) =>
            plane != null && plane.data != null && (plane.data.displayName.StartsWith("F-16") || plane.aircraftName.StartsWith("F16"));

        public void Before(AircraftController plane, FcSwitches sw, float dt)
        {
            FcState s = plane.State;
            int main = sw.State("MAIN_PWR", 2);
            bool airborne = !s.onGround;
            sec = sw.State("ENG_CONT", 0) == 1;
            int epu = sw.State("EPU", 1);
            bool wanted = main > 0 && (epu == 2 || epu == 1 && airborne && s.rpm < GENERATOR_RPM);
            if (hydrazine <= 0f && s.rpm < BLEED_RPM) wanted = false;
            epuSpool = wanted ? epuSpool + dt : 0f;
            bool was = epuRunning;
            epuRunning = wanted && epuSpool >= EPU_SPOOL;
            if (epuRunning && s.rpm < BLEED_RPM) hydrazine = Mathf.Max(0f, hydrazine - dt / HYDRAZINE_TIME);
            s.epu = epuRunning;
            if (epuRunning != was) Debug.Log($"[ISA_FC] EPU RUN {epuRunning}, hydrazine {Mathf.Round(hydrazine * 100)} percent");
            if (hotStart)
            {
                hotTimer += dt;
                if (s.engine != EngineState.Starting) hotStart = false;
                else if (hotTimer >= HOT_START_TIME)
                {
                    hotStart = false;
                    engineFault = true;
                    plane.ToggleEngine();
                    Debug.Log("[ISA_FC] hot start: start broken off, ENGINE FAULT");
                }
            }
            if (engineFault && s.engine == EngineState.Off && !s.throttleIdle) engineFault = false;
            bool running = s.engine == EngineState.Running;
            feedOff = running && sw.State("ENG_FEED", 1) == 0 && FcMath.AboveSea(s.position.y) > FEED_HEIGHT ? feedOff + dt : 0f;
            if (feedOff >= FEED_TIME)
            {
                feedOff = 0f;
                plane.ToggleEngine();
                Debug.Log("[ISA_FC] flame out: ENG FEED OFF above 5000 m");
            }
            oxygenLow = sw.State("SUPPLY", 0) == 0 && FcMath.AboveSea(s.position.y) > 3000f;
            int source = sw.State("SOURCE", 1);
            noCooling = running && s.onGround && (source == 0 || source == 3) ? noCooling + dt : 0f;
        }

        public void After(FcAvionics avionics, AircraftController plane, FcSwitches sw)
        {
            bool online = avionics.main;
            if (epuRunning && sw.State("MAIN_PWR", 2) > 0 && !online)
            {
                avionics.main = true;
                avionics.hudPower = sw.State("MMC", 1) > 0;
                avionics.mfdPower = sw.State("MFD", 1) > 0;
                avionics.dedPower = sw.State("UFC", 1) > 0;
            }
            wasMainOnline = online;
        }

        public void Cautions(AircraftController plane, FcSwitches sw, List<string> now)
        {
            FcState s = plane.State;
            if (sw.State("MAIN_PWR", 2) < 2) return;
            void Lit(string f) { if (!now.Contains(f)) now.Add(f); }
            if (s.rpm <= GENERATOR_RPM) Lit("ELEC SYS");
            if (sec || s.rpm < GENERATOR_RPM) Lit("SEC");
            if (engineFault) Lit("ENGINE|FAULT");
            if (!s.onGround && sw.State("PROBE_HEAT", 1) != 2) Lit("PROBE HEAT");
            int source = sw.State("SOURCE", 1);
            if (noCooling >= EQUIP_TIME) Lit("EQUIP|HOT");
            if (source != 1 && FcMath.AboveSea(s.position.y) > CABIN_HEIGHT) Lit("CABIN|PRESS");
            if (s.engine == EngineState.Running && sw.State("SUPPLY", 0) == 0) Lit("OBOGS");
        }

        /// <summary>A switch is worked. false where the aircraft will not have it (the switch goes back)</summary>
        public bool Allow(AircraftController plane, FcSwitches sw, string id, int state)
        {
            FcState s = plane.State;
            if (id == "JFS" && state != 1 && s.engine == EngineState.Off)
            {
                string missing = null;
                if (sw.State("MASTER", 1) == 0) missing = "FUEL MASTER is OFF";
                else if (sw.State("ENG_FEED", 1) == 0) missing = "ENG FEED is OFF";
                else if (s.throttleIdle) missing = "the throttle is not at OFF";
                if (missing != null) { Debug.Log("[ISA_FC] JFS does not start: " + missing); return false; }
            }
            if (id == "THR_IDLE" && s.engine == EngineState.Starting && !s.throttleIdle && s.rpm < LIGHT_OFF_RPM)
            {
                hotStart = true;
                hotTimer = 0f;
            }
            return true;
        }

        /// <summary>On SEC the afterburner does not light</summary>
        public void AfterInputs(AircraftController plane)
        {
            if (!sec) return;
            float detent = plane.data.engine.afterburnerDetent;
            if (plane.Inputs.throttle > detent) plane.Inputs.throttle = detent;
        }
    }
}
