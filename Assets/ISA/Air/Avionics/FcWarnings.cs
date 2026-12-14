// Ported from ISA Flight Core (ISA_FC_Warnings.c). GPL-3.0-or-later.
using System.Collections.Generic;
using ISA.Core;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>One radar that is being heard</summary>
    public class FcThreat
    {
        public const int SEARCH = 0, TRACK = 1, MISSILE = 2;
        public int id;
        public string symbol;
        public int code;
        public int level;
        public Vector3 position;
        public float time;
        public bool isNew = true;
        public bool changed;
    }

    /// <summary>Pilot's machine: what the server has told</summary>
    public static class FcThreats
    {
        public static readonly List<FcThreat> Threats = new List<FcThreat>();
        static readonly Dictionary<int, FcThreat> byId = new Dictionary<int, FcThreat>();
        public static bool On;
        public static bool LaunchSeen;
        const float KEPT = 2f;

        static readonly string[] Symbols = {
            "S", "N", "A", "M", "^16", "U", "2", "5", "8", "10", "P", "3", "6", "11", "15", "HK",
            "^21", "^23", "^25", "^29", "^31", "^F4", "^F5", "^14", "^15", "^18", "^M2" };

        static FcThreats() => WorldSpace.OriginShifted += d => { foreach (var t in Threats) t.position += d; };

        /// <summary>A mark ^ in front is an aircraft's</summary>
        public static string Symbol(int code) => code >= 0 && code < Symbols.Length && code != 4 ? Symbols[code] : "^16";

        public static void Put(int id, Vector3 position, int code, int level)
        {
            if (!byId.TryGetValue(id, out FcThreat t))
            {
                t = new FcThreat { id = id };
                Threats.Add(t);
                byId[id] = t;
            }
            if (level > t.level && !t.isNew) t.changed = true;
            t.position = position;
            t.code = code;
            t.symbol = Symbol(code);
            t.level = level;
            t.time = FcWorld.Now;
        }

        public static void Clear() { Threats.Clear(); byId.Clear(); }

        /// <summary>The one the diamond stands round after being handed down so many places, most dangerous first</summary>
        public static FcThreat Diamond(int down, int most, bool unknown)
        {
            int total = Mathf.Min(Shown(unknown), most);
            if (total <= 0) return null;
            int wanted = down % total, seen = 0;
            for (int level = FcThreat.MISSILE; level >= FcThreat.SEARCH; level--)
                foreach (var t in Threats)
                {
                    if (t.level != level || !unknown && t.symbol == "U") continue;
                    if (seen == wanted) return t;
                    seen++;
                }
            return null;
        }

        public static int Shown(bool unknown)
        {
            int count = 0;
            foreach (var t in Threats) if (unknown || t.symbol != "U") count++;
            return count;
        }

        public static void Prune()
        {
            float now = FcWorld.Now;
            for (int i = Threats.Count - 1; i >= 0; i--)
            {
                float age = now - Threats[i].time;
                if (age <= KEPT && age >= -1f) continue;
                byId.Remove(Threats[i].id);
                Threats.RemoveAt(i);
            }
        }
    }

    /// <summary>Server: what shines on one aircraft, from any side. Results are pooled: no garbage every half second</summary>
    public class FcRwr
    {
        const float PERIOD = 0.5f, GROUND_REACH = 80000f, AIR_REACH = 90000f, MISSILE_REACH = 30000f, ACQUIRE = 4f, LOWEST = 50f;
        float wait;
        readonly Dictionary<int, int> known = new Dictionary<int, int>();   // entity id → number for this aircraft's life
        readonly Dictionary<FcEmitter, float> seenSince = new Dictionary<FcEmitter, float>();
        readonly List<FcShot> coming = new List<FcShot>();
        readonly List<FcThreat> pool = new List<FcThreat>();
        int used;

        /// <summary>true when there is something new to hand on</summary>
        public bool Look(AircraftController own, float dt, List<FcThreat> found)
        {
            wait -= dt;
            if (wait > 0f) return false;
            wait = PERIOD;
            found.Clear();
            used = 0;
            FcState state = own.State;
            Vector3 here = state.position;
            int mine = FcWorld.IdOf(own);
            foreach (FcEmitter e in FcEmitter.All)
            {
                if (e == null || !e.IsRadiating()) continue;
                Vector3 at = e.Radar().position + new Vector3(0f, 6f, 0f);
                if ((at - here).sqrMagnitude > GROUND_REACH * GROUND_REACH || !FcWorld.GroundClear(here, at)) { seenSince.Remove(e); continue; }
                int code = e.RwrCode();
                if (code == 0 || code == 2 || code == 5) continue;
                Add(found, FcWorld.IdOf(e), at, code, Held(e, own, state, at));
            }
            foreach (AircraftController plane in AircraftController.All)
            {
                if (plane == null || plane == own || plane.Combat == null) continue;
                if (!plane.Combat.RadarOn() && plane.Combat.Jamming() == 0) continue;
                FcState theirs = plane.State;
                Vector3 way = here - theirs.position;
                float d = way.magnitude;
                if (d > AIR_REACH || Vector3.Dot(way, theirs.forward) < 0.5f * d) continue;
                if (!FcWorld.GroundClear(here, theirs.position)) continue;
                int level = mine != 0 && plane.Combat.radarLock == mine ? FcThreat.TRACK : FcThreat.SEARCH;
                Add(found, FcWorld.IdOf(plane), theirs.position, CodeOf(plane), level);
            }
            FcOrdnance.Homing(mine, coming);
            foreach (FcShot shot in coming)
            {
                if ((shot.position - here).sqrMagnitude > MISSILE_REACH * MISSILE_REACH) continue;
                FcThreat m = Next();
                m.id = 1000000 + shot.serial;
                m.position = shot.position;
                m.code = 11;
                m.symbol = "3";
                m.level = FcThreat.MISSILE;
                found.Add(m);
            }
            return true;
        }

        FcThreat Next()
        {
            if (used == pool.Count) pool.Add(new FcThreat());
            return pool[used++];
        }

        /// <summary>Whether a ground radar only searches or has gone over to tracking us. It does not track its own side</summary>
        int Held(FcEmitter e, AircraftController own, FcState state, Vector3 at)
        {
            bool jams = FcEcm.Jams(own, at);
            float reach = e.TrackRange();
            if (jams) reach *= FcEcm.BURN_THROUGH;
            bool inReach = !state.onGround && Vector3.Distance(at, state.position) <= reach
                && state.position.y - FcWorld.Surface(state.position) > LOWEST;
            int theirs = FcWorld.FactionOf(e), ours = FcWorld.FactionOf(own);
            if (inReach && theirs != 0 && theirs == ours) inReach = false;
            if (!inReach) { seenSince.Remove(e); return FcThreat.SEARCH; }
            float now = FcWorld.Now;
            if (!seenSince.TryGetValue(e, out float since)) { since = now; seenSince[e] = since; }
            float acquire = jams ? ACQUIRE * FcEcm.SLOWER_TRACK : ACQUIRE;
            return now - since < acquire ? FcThreat.SEARCH : FcThreat.TRACK;
        }

        static int CodeOf(AircraftController plane)
        {
            string name = plane.data.displayName ?? "";
            if (name.StartsWith("F-14")) return 5 + (int)RadarModel.F14;
            if (name.StartsWith("F-15")) return 5 + (int)RadarModel.F15;
            if (name.StartsWith("Su-")) return 5 + (int)RadarModel.MiG29;
            return 4;
        }

        void Add(List<FcThreat> found, int id, Vector3 at, int code, int level)
        {
            if (id == 0) return;
            if (!known.TryGetValue(id, out int number)) { number = known.Count; known[id] = number; }
            FcThreat t = Next();
            t.id = number;
            t.position = at;
            t.code = code;
            t.symbol = FcThreats.Symbol(code);
            t.level = level;
            found.Add(t);
        }
    }

    /// <summary>Pilot's machine: the sounds in the helmet, and the greying of the sight under load</summary>
    public class FcWarnings
    {
        const float FEET = 3.2808f;
        static readonly string[] VoiceSymbols = {
            "N", "^16", "2", "5", "8", "10", "P", "3", "6", "11", "15", "HK",
            "^21", "^23", "^25", "^29", "^31", "^F4", "^F5", "^14", "^15", "^18", "^M2" };

        readonly AircraftController plane;
        readonly List<string> say = new List<string>(4);
        float speakUntil;
        int testStep, voice = -1;
        string newVoice;
        float newFrom, newTill, launchAgain, dropped = -10f, altitudeNext, pullNext, warnNext;
        bool bingo;
        int decoys = -1;
        public float black, red;
        float shakeNext, burnerSeen, sink;
        bool groundSeen = true;

        /// <summary>The view shake asked for: (amplitude, time) — the camera reads and decays it</summary>
        public float shake;

        public FcWarnings(AircraftController plane)
        {
            this.plane = plane;
            FcThreats.Clear();
        }

        public void Delete()
        {
            FcAudio audio = plane.Audio;
            if (audio == null) return;
            for (int tone = (int)FcLoop.Growl; tone <= (int)FcLoop.RwrGround; tone++) audio.Ask(tone, 0f);
            audio.Ask(FcLoop.LowSpeed, 0f);
            audio.Ask(FcLoop.Seek, 0f);
            audio.Ask(FcLoop.RwrLock, 0f);
            Voice(audio, -1);
        }

        static int VoiceOf(string symbol, bool tracking)
        {
            int radar = System.Array.IndexOf(VoiceSymbols, symbol);
            if (radar < 0) return -1;
            return (int)FcLoop.Voice + radar * 2 + (tracking ? 1 : 0);
        }

        void Voice(FcAudio audio, int loop)
        {
            if (voice >= 0 && voice != loop) audio.Ask(voice, 0f);
            voice = loop;
            if (loop >= 0) audio.Ask(loop, 1f);
        }

        /// <summary>receiver: the warning receiver is switched on. seated: the camera is in the cockpit</summary>
        public void Update(FcFireControl weapons, FcAvionics avionics, bool receiver, bool seated, float dt)
        {
            FcAudio audio = plane.Audio;
            if (audio == null) return;
            FcState state = plane.State;
            FcInputs inputs = plane.Inputs;
            float now = FcWorld.Now;
            FcThreats.On = receiver;
            if (receiver && avionics != null && avionics.rwrTest) SelfTest(audio, now - avionics.rwrTestStart);
            else { testStep = 0; Receiver(audio, avionics, receiver, now); }

            float growl = 0f, seek = 0f, sing = 0f;
            if (weapons != null && weapons.seekerLive)
            {
                if (weapons.seeker == 0) growl = 1f;
                else if (!weapons.uncaged) seek = 1f;
                else sing = 1f;
            }
            audio.Ask(FcLoop.Seek, seek);
            audio.Ask(FcLoop.Growl, growl);
            audio.Ask(FcLoop.Lock, sing);

            float above = state.position.y - FcWorld.Surface(state.position);
            float sinkRate = -state.velocity.y;
            bool flying = !state.onGround && !state.crashed;
            bool gearUp = !inputs.gearDown;
            float nose = Mathf.Asin(Mathf.Clamp(state.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            bool slow = flying && (gearUp ? nose >= 45f && state.indicated < 87f : state.alpha * Mathf.Rad2Deg >= 15f);
            float height = FcMath.AboveSea(state.position.y);
            bool forgot = flying && gearUp && state.indicated < 98f && height < 3048f && sinkRate > 1.27f;
            float steady = 0f, broken = 0f;
            if (avionics != null && !slow && !forgot) avionics.hornOff = false;
            if (now >= speakUntil && (avionics == null || !avionics.hornOff))
            {
                if (slow) steady = 1f;
                else if (forgot) broken = 1f;
            }
            audio.Ask(FcLoop.LowSpeed, steady);
            audio.Ask(FcLoop.Horn, broken);
            if (flying && sinkRate > 15f && above < sinkRate * 6f && above < 600f)
            {
                if (now >= pullNext) { Say("pullup"); pullNext = now + 2.2f; }
            }
            else if (avionics != null && flying && gearUp && sinkRate > 2f && now >= altitudeNext
                && (avionics.radarAlt && above * FEET < avionics.caraLow || height * FEET < avionics.floor))
            {
                Say("altitude");
                altitudeNext = now + 4f;
            }
            if (flying && state.engine == EngineState.Off && now >= warnNext) { Say("warning"); warnNext = now + 6f; }
            if (avionics != null)
            {
                if (flying && avionics.fuelLow && !bingo) { bingo = true; Say("bingo"); }
                if (!avionics.fuelLow) bingo = false;
                if (avionics.TakeCounterCall()) Say("counter");
            }
            Decoys(now);
            Speak(audio, now);
            Vision(state, dt);
            Shake(state, seated, now);
        }

        void SelfTest(FcAudio audio, float since)
        {
            if (testStep == 0 && since >= 2f) { audio.Play("rwr_test"); testStep = 1; }
            else if (testStep == 1 && since >= 6.4f) { audio.Play("rwr_testlaunch"); testStep = 2; }
            else if (testStep == 2 && since >= 8.8f) { audio.Play("rwr_relaunch"); testStep = 3; }
            else if (testStep == 3 && since >= 10.8f) { audio.Play("rwr_new"); testStep = 4; }
            else if (testStep == 4 && since >= 12.42f) { audio.Play("rwr_newg"); testStep = 5; }
            Voice(audio, since >= 4f && since < 6.4f ? VoiceOf("N", true) : -1);
        }

        void Receiver(FcAudio audio, FcAvionics avionics, bool on, float now)
        {
            FcThreats.Prune();
            bool newAir = false, newGround = false, newUnknown = false, changed = false, launched = false, missile = false;
            string holder = null;
            foreach (FcThreat t in FcThreats.Threats)
            {
                if (!on) continue;
                bool airborne = t.symbol.StartsWith("^") || t.symbol == "M";
                if (t.changed)
                {
                    t.changed = false;
                    if (t.level == FcThreat.MISSILE) missile = true; else changed = true;
                }
                if (t.isNew)
                {
                    t.isNew = false;
                    if (t.level != FcThreat.MISSILE) { newVoice = t.symbol; newFrom = now + 1.7f; newTill = now + 4.7f; }
                    if (t.level == FcThreat.MISSILE) missile = true;
                    else if (t.symbol == "U") newUnknown = true;
                    else if (airborne) newAir = true;
                    else newGround = true;
                }
                if (t.level == FcThreat.MISSILE) launched = true;
                else if (t.level == FcThreat.TRACK) holder = t.symbol;
            }
            if (!launched || missile) FcThreats.LaunchSeen = false;
            if (missile) { audio.Play("rwr_launch"); launchAgain = now + 15f; }
            else if (launched && !FcThreats.LaunchSeen && now >= launchAgain) { audio.Play("rwr_relaunch"); launchAgain = now + 15f; }
            if (newAir) audio.Play("rwr_new");
            else if (newGround) audio.Play("rwr_newg");
            else if (newUnknown) audio.Play("rwr_newu");
            else if (changed) audio.Play("rwr_status");
            int v = -1;
            if (on && !launched)
            {
                if (holder != null) v = VoiceOf(holder, true);
                else if (avionics != null && now < avionics.handoffTill)
                {
                    FcThreat heard = FcThreats.Diamond(avionics.handoff, avionics.rwrPriority ? 5 : 16, avionics.rwrUnknown);
                    if (heard != null) v = VoiceOf(heard.symbol, heard.level == FcThreat.TRACK);
                }
                else if (now >= newFrom && now < newTill) v = VoiceOf(newVoice, false);
            }
            Voice(audio, v);
        }

        void Decoys(float now)
        {
            Loadout load = plane.Combat != null ? plane.Combat.Loadout : null;
            if (load == null) return;
            int left = load.flares + load.chaff;
            if (decoys >= 0 && left < decoys)
            {
                if (left == 0) Say("out");
                else if (left <= 20 && decoys > 20) Say("low");
                else if (now - dropped > 1.5f) Say("chaffflare");
                dropped = now;
            }
            decoys = left;
        }

        void Say(string words)
        {
            if (say.Contains(words)) return;
            if (words == "pullup") say.Insert(0, words);
            else if (say.Count < 4) say.Add(words);
        }

        void Speak(FcAudio audio, float now)
        {
            if (say.Count == 0 || now < speakUntil) return;
            string words = say[0];
            say.RemoveAt(0);
            audio.Play(words);
            float lasts = words == "altitude" ? 1.8f : words == "bingo" ? 1.5f : words == "counter" || words == "low" || words == "out" ? 0.7f : 1.2f;
            speakUntil = now + lasts;
        }

        /// <summary>Above five g the sight greys from its edges inward; pushing hard turns it red</summary>
        void Vision(FcState state, float dt)
        {
            float g = state.load;
            black += g > 5.2f ? (g - 5.2f) * 0.055f * dt : -0.3f * dt;
            red += g < -1.5f ? (-1.5f - g) * 0.2f * dt : -0.35f * dt;
            black = Mathf.Clamp(black, 0f, 0.85f);
            red = Mathf.Clamp(red, 0f, 0.6f);
        }

        static Texture2D tunnel;

        /// <summary>The whole view dims first; then the dark comes in from the edges. One cached radial texture, scaled</summary>
        public void DrawVision(bool seated)
        {
            float strength = Mathf.Max(black, red);
            if (!seated || strength <= 0.03f || Event.current.type != EventType.Repaint) return;
            if (tunnel == null) tunnel = MakeTunnel();
            Color tint = red > black ? new Color(0.44f, 0f, 0f) : Color.black;
            float veil = strength * strength * 0.5f;
            float edge = Mathf.Clamp01(strength * 1.35f);
            float inner = Mathf.Max(0.05f, 1.45f - strength * 1.6f);
            GUI.color = new Color(tint.r, tint.g, tint.b, veil);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            // the ring texture is clear inside radius 0.5 of its size and dark at 1: scaled so 0.5 sits at "inner"
            float w = Screen.width / inner, h = Screen.height / inner;
            GUI.color = new Color(tint.r, tint.g, tint.b, edge);
            GUI.DrawTexture(new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h), tunnel);
            // past the texture's own edge
            float bx = (Screen.width - w) * 0.5f, by = (Screen.height - h) * 0.5f;
            if (bx > 0f)
            {
                GUI.DrawTexture(new Rect(0, 0, bx, Screen.height), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(Screen.width - bx, 0, bx, Screen.height), Texture2D.whiteTexture);
            }
            if (by > 0f)
            {
                GUI.DrawTexture(new Rect(0, 0, Screen.width, by), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(0, Screen.height - by, Screen.width, by), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
        }

        static Texture2D MakeTunnel()
        {
            const int N = 128;
            var t = new Texture2D(N, N, TextureFormat.Alpha8, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float part = Mathf.Clamp01((r - 0.5f) / 0.5f);
                    px[y * N + x] = new Color32(255, 255, 255, (byte)(255 * part * part * (3f - 2f * part)));
                }
            t.SetPixels32(px);
            t.Apply();
            return t;
        }

        /// <summary>The view shakes with the buffet, the wheels and the afterburner lighting</summary>
        void Shake(FcState state, bool seated, float now)
        {
            bool lit = burnerSeen <= 0.05f && state.afterburner > 0.05f;
            bool touched = !groundSeen && state.onGround && state.speed > 30f;
            float hit = sink;
            burnerSeen = state.afterburner;
            groundSeen = state.onGround;
            sink = Mathf.Max(0f, -state.velocity.y);
            if (!seated) { shake = 0f; return; }
            if (lit) shake = Mathf.Max(shake, 0.25f);
            if (touched) shake = Mathf.Max(shake, Mathf.Clamp(0.2f + hit * 0.15f, 0.2f, 0.9f));
            if (now < shakeNext) return;
            shakeNext = now + 0.11f;
            float s = state.onGround ? FcMath.Share(state.speed, 5f, 80f) * 0.07f : FcAudio.Buffet(state) * 0.16f;
            if (s > 0.008f) shake = Mathf.Max(shake, s);
        }
    }
}
