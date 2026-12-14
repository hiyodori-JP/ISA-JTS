// Ported from ISA Flight Core (ISA_FC_Audio.c). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>In the order of the original's loops; from VOICE on every radar's search sound, then its track sound</summary>
    public enum FcLoop
    {
        Whine, Roar, Burner, Far, Jfs, Cabin, Air, Buffet, Gun, Growl, Lock, Horn, RwrTrack, RwrGround, Roll, LowSpeed, Seek, RwrLock, Voice
    }

    /// <summary>
    /// 1 機の音。ループは鳴っている間だけ AudioSource を持ち(静かになって 0.4 秒で返す)、単発音は共有の 1 つから PlayOneShot。
    /// 最適化: 遠い(20 km 超)機体は何もしない。AudioClip は全機で共有。
    /// </summary>
    public class FcAudio
    {
        const float BOOM_NEAREST = 60f, EARSHOT = 20000f, QUIET = 0.4f;
        static readonly string[] LoopNames = {
            "whine", "roar", "burner", "far", "jfs", "cabin", "air", "buffet", "gun", "growl", "lock",
            "horn", "rwr_track", "rwr_ground", "roll", "lowspeed", "seek", "rwr_lock" };
        static readonly string[] Radars = {
            "sam", "fighter", "sa2", "sa5", "sa8", "sa10", "patriot", "sa3", "sa6", "sa11", "sa15", "hawk",
            "mig21", "mig23", "mig25", "mig29", "mig31", "f4", "f5", "f14", "f15", "f18", "mirage" };
        public static readonly int LOOPS = LoopNames.Length + Radars.Length * 2;

        static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        static string[] loopClip;

        readonly Transform owner;
        readonly AudioSource[] sources;
        readonly float[] quiet, asked;
        readonly AudioSource oneShot;

        bool seen;
        EngineState engine;
        float rpm, burner, starting, gunUntil;
        bool gear, ground, boomed = true, firing;

        public static AudioClip Clip(string name)
        {
            if (clips.TryGetValue(name, out AudioClip c)) return c;
            c = Resources.Load<AudioClip>("Sounds/ISA_FC_" + name);
            clips[name] = c;
            return c;
        }

        public FcAudio(Transform owner)
        {
            this.owner = owner;
            if (loopClip == null)
            {
                loopClip = new string[LOOPS];
                for (int i = 0; i < LoopNames.Length; i++) loopClip[i] = LoopNames[i];
                for (int r = 0; r < Radars.Length; r++)
                {
                    loopClip[LoopNames.Length + r * 2] = "v_" + Radars[r] + "_s";
                    loopClip[LoopNames.Length + r * 2 + 1] = "v_" + Radars[r] + "_t";
                }
            }
            sources = new AudioSource[LOOPS];
            quiet = new float[LOOPS];
            asked = new float[LOOPS];
            oneShot = owner.gameObject.AddComponent<AudioSource>();
            Setup(oneShot, false);
        }

        static void Setup(AudioSource a, bool loop)
        {
            a.playOnAwake = false;
            a.loop = loop;
            a.spatialBlend = 1f;
            a.rolloffMode = AudioRolloffMode.Logarithmic;
            a.minDistance = 25f;
            a.maxDistance = EARSHOT;
            a.dopplerLevel = 0f;   // the pitch shift is worked out here
        }

        /// <summary>A sound that happens once: "boom", "gear", "click" ...</summary>
        public void Play(string name)
        {
            AudioClip c = Clip(name);
            if (c != null && oneShot != null) oneShot.PlayOneShot(c, ISA.Core.SoundVolume.Get("Aircraft"));
        }

        /// <summary>For the tones in the pilot's helmet</summary>
        public void Ask(FcLoop loop, float gain) => asked[(int)loop] = gain;
        public void Ask(int loop, float gain) => asked[loop] = gain;
        public static int RadarLoop(int rwrCode, bool track) => (int)FcLoop.Voice + Mathf.Clamp(rwrCode - 3, 0, Radars.Length - 1) * 2 + (track ? 1 : 0);

        public void Gun(float seconds) => gunUntil = FcWorld.Now + seconds;

        public void Stop()
        {
            for (int i = 0; i < LOOPS; i++) End(i);
        }

        /// <summary>seated: the camera is in this aircraft's own cockpit. aboard: the listener flies it</summary>
        public void Update(FcState state, FcInputs inputs, AircraftData data, bool seated, bool aboard, float dt)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 toEar = cam.transform.position - state.position;
            float away = toEar.magnitude;
            if (!seated && away > EARSHOT) { Stop(); seen = false; return; }
            toEar /= Mathf.Max(0.001f, away);

            EngineData e = data.engine;
            float idle = Mathf.Max(0.1f, e.idleRpm);
            float spool = Mathf.Clamp01(state.rpm / idle);
            float power = FcMath.Share(state.rpm, idle, 1f);
            float ab = state.afterburner;
            Events(state, inputs, dt);

            float whine = Mathf.Pow(spool, 1.3f) * (0.6f + 0.25f * power);
            float whinePitch = state.rpm < idle ? 0.3f + 0.7f * spool : 1f + 0.35f * power;
            float roar = spool * spool * (0.2f + 0.8f * Mathf.Pow(power, 1.5f)) * 0.8f;
            float roarPitch = 0.8f + 0.2f * spool + 0.2f * power;
            float burnerGain = ab;
            float burnerPitch = 0.92f + 0.1f * ab;
            float distant = FcMath.Share(away, 250f, 1500f) * (0.25f * spool + 0.75f * power + ab) * 0.8f;
            float jfs = 0f, jfsPitch = 1f;
            if (state.engine == EngineState.Starting)
            {
                float up = FcMath.Share(starting, 0f, Mathf.Max(0.5f, e.jfsTime));
                jfs = 0.8f * up * (1f - FcMath.Share(state.rpm, 0.55f, 0.62f));
                jfsPitch = 0.3f + 0.7f * up;
            }
            float gun = FcWorld.Now < gunUntil ? 1f : 0f;
            if (firing && gun == 0f && away < 600f) Play("gunstop");
            firing = gun > 0f;

            if (seated)
            {
                whine *= 0.07f; roar *= 0.10f; burnerGain *= 0.18f; jfs *= 0.25f; gun *= 0.7f; distant = 0f;
            }
            else
            {
                float ahead = Vector3.Dot(state.forward, toEar);
                whine *= 0.55f + 0.45f * Mathf.Max(0f, ahead);
                roar *= 0.7f + 0.5f * Mathf.Max(0f, -ahead);
                burnerGain *= 0.45f + 0.8f * Mathf.Max(0f, -ahead);
                distant *= 0.75f + 0.25f * Mathf.Max(0f, -ahead);
                float shift = 1f, heard = 1f;
                if (aboard) boomed = true;
                else
                {
                    shift = Mathf.Clamp(340f / Mathf.Max(60f, 340f - Vector3.Dot(state.velocity, toEar)), 0.55f, 1.8f);
                    heard = Boom(state, toEar, away);
                }
                whine *= heard; roar *= heard; burnerGain *= heard; distant *= heard; gun *= heard;
                whinePitch *= shift; roarPitch *= shift; burnerPitch *= shift;
            }

            Loop((int)FcLoop.Whine, whine, whinePitch, dt);
            Loop((int)FcLoop.Roar, roar, roarPitch, dt);
            Loop((int)FcLoop.Burner, burnerGain, burnerPitch, dt);
            Loop((int)FcLoop.Far, distant, 1f, dt);
            Loop((int)FcLoop.Jfs, jfs, jfsPitch, dt);
            Loop((int)FcLoop.Gun, gun, 1f, dt);

            float cabin = 0f, air = 0f, buffet = 0f, roll = 0f;
            float cabinPitch = 1f + 0.18f * power;
            float ias = state.indicated;
            if (seated)
            {
                cabin = spool * (0.55f + 0.25f * power + 0.3f * ab);
                if (state.rpm < idle) cabinPitch = 0.35f + 0.65f * spool;
                float rush = FcMath.Share(ias, 40f, 300f);
                air = 0.22f * spool + 0.85f * rush * Mathf.Sqrt(rush) + 0.3f * state.gear * FcMath.Share(ias, 60f, 150f);
                buffet = Buffet(state);
                if (state.onGround) roll = Mathf.Pow(FcMath.Share(state.speed, 0.5f, 60f), 0.7f);
            }
            Loop((int)FcLoop.Cabin, cabin, cabinPitch, dt);
            Loop((int)FcLoop.Air, air, 0.8f + 0.45f * FcMath.Share(ias, 0f, 320f), dt);
            Loop((int)FcLoop.Buffet, buffet, 1f, dt);
            Loop((int)FcLoop.Roll, roll, 0.7f + 0.6f * FcMath.Share(state.speed, 0f, 80f), dt);

            for (int tone = (int)FcLoop.Growl; tone < LOOPS; tone++)
            {
                if (tone == (int)FcLoop.Roll) continue;
                Loop(tone, seated ? asked[tone] : 0f, 1f, dt);
            }
        }

        /// <summary>How hard the airframe shakes, 0..1: also used for the view</summary>
        public static float Buffet(FcState s)
        {
            if (s.onGround) return 0f;
            float ias = s.indicated;
            float alpha = Mathf.Abs(s.alpha) * Mathf.Rad2Deg;
            float stalls = FcMath.Share(alpha, 14f, 26f) * FcMath.Share(ias, 60f, 120f);
            float boards = s.airbrakeOut * FcMath.Share(ias, 80f, 220f) * 0.6f;
            float transonic = FcMath.Share(s.mach, 0.9f, 0.98f) * (1f - FcMath.Share(s.mach, 1.03f, 1.15f)) * 0.35f;
            return Mathf.Max(stalls, Mathf.Max(boards, transonic));
        }

        /// <summary>Ahead of a supersonic aircraft there is silence; when its shock reaches the ear, the boom</summary>
        float Boom(FcState s, Vector3 toEar, float away)
        {
            if (s.mach < 1.01f || s.speed < 1f) { boomed = true; return 1f; }
            float behind = -Vector3.Dot(s.velocity, toEar) / s.speed;
            float inside = Mathf.Sqrt(1f - 1f / (s.mach * s.mach));
            if (behind < inside) { boomed = false; return 0f; }
            if (!boomed && away < EARSHOT && away > BOOM_NEAREST)
            {
                // the boom is the air at the ear: played close by, on the side it comes from
                Vector3 ear = s.position + toEar * away;
                float near = Mathf.Clamp(3000f * Mathf.Pow(away / 1500f, 0.75f), 10f, 18000f) * 0.2f;
                AudioClip c = Clip("boom");
                if (c != null) AudioSource.PlayClipAtPoint(c, ear - toEar * Mathf.Min(near, 30f), Mathf.Clamp01(1500f / Mathf.Max(1500f, away)) * ISA.Core.SoundVolume.Get("Aircraft"));
            }
            boomed = true;
            return 1f;
        }

        void Events(FcState s, FcInputs inputs, float dt)
        {
            starting = s.engine == EngineState.Starting ? starting + dt : 0f;
            if (seen)
            {
                if (s.engine == EngineState.Starting && rpm < 0.2f && s.rpm >= 0.2f) Play("lightoff");
                if (s.engine == EngineState.Off && engine != EngineState.Off && s.rpm > 0.2f) Play("shutdown");
                if (burner <= 0.05f && s.afterburner > 0.05f) Play("abstart");
                if (gear != inputs.gearDown) Play("gear");
                if (!ground && s.onGround && s.speed > 30f) Play("touchdown");
            }
            seen = true;
            engine = s.engine; rpm = s.rpm; burner = s.afterburner; gear = inputs.gearDown; ground = s.onGround;
        }

        void Loop(int loop, float gain, float pitch, float dt)
        {
            AudioSource a = sources[loop];
            if (gain < 0.003f)
            {
                if (a == null || !a.enabled) return;
                quiet[loop] += dt;
                a.volume = 0f;
                if (quiet[loop] > QUIET) End(loop);
                return;
            }
            quiet[loop] = 0f;
            if (a == null)
            {
                AudioClip c = Clip(loopClip[loop]);
                if (c == null) return;
                a = sources[loop] = owner.gameObject.AddComponent<AudioSource>();
                Setup(a, true);
                if (loop == (int)FcLoop.Far) a.minDistance = 400f;
                a.clip = c;
                a.Play();
            }
            else if (!a.enabled) { a.enabled = true; a.Play(); }
            a.volume = Mathf.Min(1f, gain) * ISA.Core.SoundVolume.Get("Aircraft");
            a.pitch = pitch;
        }

        void End(int loop)
        {
            // 消さずに止めて使い回す(AddComponent を繰り返さない)
            if (sources[loop] != null && sources[loop].enabled) { sources[loop].Stop(); sources[loop].enabled = false; }
        }
    }
}
