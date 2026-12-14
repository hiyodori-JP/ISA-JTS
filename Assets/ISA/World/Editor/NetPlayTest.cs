using System.IO;
using FishNet.Object;
using ISA.Air;
using ISA.Core;
using ISA.Net;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ISA.World.Editor
{
    /// <summary>
    /// マルチプレイのシーンをホストで遊ぶ: 青チーム → RJEC のエプロンに出る → 撮る → 乗る → 撃墜 → 死亡 → リスポーン。
    /// バッチ: -executeMethod ISA.World.Editor.NetPlayTest.Run(-quit は付けない)
    /// </summary>
    [InitializeOnLoad]
    public static class NetPlayTest
    {
        const string KEY = "ISA.NetPlayTest";
        const int WIDE = 1920, HIGH = 1080;
        static int step, errors, spawns, deaths;
        static float began, at;
        static AircraftController plane;
        static GameObject body;
        static RenderTexture rt;

        static NetPlayTest()
        {
            if (!SessionState.GetBool(KEY, false)) return;
            Application.logMessageReceived += Count;
            EditorApplication.update += Tick;
            NetGame.Spawned += (p, b) => { plane = p; body = b; spawns++; Debug.LogWarning($"[NETTEST] spawned {spawns}: {p.name} at {WorldSpace.ToWorld(p.transform.position)}"); };
            NetGame.Died += why => { deaths++; Debug.LogWarning($"[NETTEST] died: {why}"); };
            NetGame.Refused += why => Debug.LogWarning($"[NETTEST] refused: {why}");
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene(NetSceneBuilder.ScenePath);
            SessionState.SetBool(KEY, true);
            EditorApplication.EnterPlaymode();
        }

        static void Count(string message, string stack, LogType type)
        {
            if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert) return;
            if (++errors <= 20) Debug.LogWarning($"[NETTEST] error: {message}\n{stack}");
        }

        static void Done(string why)
        {
            Debug.LogWarning($"[NETTEST] {why}, spawns {spawns}, deaths {deaths}, errors {errors}");
            SessionState.SetBool(KEY, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(errors == 0 ? 0 : 3);
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            if (began == 0f) { began = Time.realtimeSinceStartup; rt = new RenderTexture(WIDE, HIGH, 24, RenderTextureFormat.ARGB32); }
            if (Time.realtimeSinceStartup - began > 400f) { Done("timeout at step " + step); return; }
            float now = Time.time;
            var launcher = NetLauncher.Instance;
            switch (step)
            {
                case 0:
                    if (launcher == null || now < 1f) return;
                    launcher.AutoHost("blue", "RJEC");
                    step = 1; at = now;
                    break;
                case 1:
                    if (plane == null || body == null) { if (now - at > 60f) Done("no spawn"); return; }
                    at = now; step = 2;
                    break;
                case 2:
                    if (now - at < 4f) return;
                    Report();
                    Shoot(Own(body), "40_net_infantry");
                    Outside(plane, "41_net_apron", new Vector3(-30f, 9f, 30f));
                    if (FcMap.Instance != null && FcMap.Instance.BakeNow(Path.GetFullPath("Captures/42_map.png"))) Debug.LogWarning("[NETTEST] capture 42_map");
                    FcBoarding.Enter(plane, body);
                    at = now; step = 3;
                    break;
                case 3:
                    if (now - at < 2f) return;
                    var chase = Object.FindFirstObjectByType<ChaseCamera>();
                    if (chase != null) { chase.Place(); Shoot(chase.GetComponent<Camera>(), "43_net_cockpit"); }
                    Debug.LogWarning($"[NETTEST] aboard {(plane.occupant == body)}, playerInput {plane.playerInput}, simulate {plane.simulate}, engine {plane.State.engine}");
                    plane.Combat.ShotDown();
                    at = now; step = 4;
                    break;
                case 4:
                    if (deaths == 0) { if (now - at > 30f) Done("no death"); return; }
                    Debug.LogWarning($"[NETTEST] impacted {plane != null && plane.Combat.Impacted}, engine {(plane != null ? plane.State.engine.ToString() : "-")}");
                    at = now; step = 5;
                    break;
                case 5:
                    if (now - at < 6f) return;
                    Debug.LogWarning($"[NETTEST] wreck removed {plane == null}");
                    launcher.AutoSpawn("RJEC");
                    at = now; step = 6;
                    break;
                case 6:
                    if (spawns < 2) { if (now - at > 30f) Done("no respawn"); return; }
                    at = now; step = 7;
                    break;
                case 7:
                    if (now - at < 3f) return;
                    Report();
                    launcher.AutoSpawn("RJCB");   // 青チームでも帯広から出られる
                    at = now; step = 8;
                    break;
                case 8:
                    if (spawns < 3) { if (now - at > 30f) Done("no spawn at RJCB"); return; }
                    at = now; step = 9;
                    break;
                case 9:
                    if (now - at < 3f) return;
                    Report();
                    // 無線: サーバーから自分に返して、送受信の流れを確かめる
                    voice = LoadWav(Arg("-radioVoice"));
                    RadioMic.TestSource = Voice;
                    NetRadio.ServerEcho = true;
                    NetRadio.TestPtt = 0;
                    at = now; step = 10;
                    break;
                case 10:
                    if (now - at < 3f) return;
                    NetRadio.TestPtt = -1;
                    at = now; step = 11;
                    break;
                case 11:
                    if (now - at < 1.5f) return;
                    var radio = NetRadio.Instance;
                    Debug.LogWarning($"[NETTEST] radio heard {NetRadio.HeardFrames} frames, kind {radio.Kind}, f1 {RadioBand.Format(radio.Frequency(0))}, f2 {RadioBand.Format(radio.Frequency(1))}");
                    NetRadio.ServerEcho = false;
                    RadioMic.TestSource = null;
                    Links();
                    Wavs();
                    Done("finished");
                    break;
            }
        }

        static float[] voice;
        static int voicePos;

        static string Arg(string name)
        {
            string[] args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        /// <summary>16 ビット・モノラル・8kHz の WAV。無ければ母音の合成音</summary>
        static float[] LoadWav(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                byte[] b = File.ReadAllBytes(path);
                for (int i = 12; i + 8 < b.Length;)
                {
                    int size = System.BitConverter.ToInt32(b, i + 4);
                    if (b[i] == 'd' && b[i + 1] == 'a' && b[i + 2] == 't' && b[i + 3] == 'a')
                    {
                        int n = Mathf.Min(size, b.Length - i - 8) / 2;
                        var o = new float[n];
                        for (int k = 0; k < n; k++) o[k] = System.BitConverter.ToInt16(b, i + 8 + k * 2) / 32768f;
                        return o;
                    }
                    i += 8 + size + (size & 1);
                }
            }
            var s = new float[RadioMic.RATE * 3];
            float y1 = 0, y2 = 0, z1 = 0, z2 = 0;
            for (int i = 0; i < s.Length; i++)
            {
                float t = i / (float)RadioMic.RATE;
                float env = Mathf.Max(0f, Mathf.Sin(t * Mathf.PI * 4f));
                float pulse = (i % 57) == 0 ? 1f : 0f;
                float f1 = 700f + 300f * Mathf.Sin(t * 5f), f2 = 1200f + 600f * Mathf.Sin(t * 3f);
                float r = 0.97f, c1 = 2 * r * Mathf.Cos(2 * Mathf.PI * f1 / RadioMic.RATE), c2 = 2 * r * Mathf.Cos(2 * Mathf.PI * f2 / RadioMic.RATE);
                float a = pulse + c1 * y1 - r * r * y2; y2 = y1; y1 = a;
                float b2 = pulse + c2 * z1 - r * r * z2; z2 = z1; z1 = b2;
                s[i] = (a * 0.02f + b2 * 0.015f) * env;
            }
            return s;
        }

        static float[] Voice(int n)
        {
            var o = new float[n];
            for (int i = 0; i < n; i++) { o[i] = voice[voicePos]; voicePos = (voicePos + 1) % voice.Length; }
            return o;
        }

        /// <summary>電波が届くかの例</summary>
        static void Links()
        {
            TerrainProfile.Load();
            var rjec = new Unity.Mathematics.double3(-44220, 210, 63518);
            var rjcb = new Unity.Mathematics.double3(18145, 148, -40838);
            void Case(string name, Unity.Mathematics.double3 a, RadioKind ka, Unity.Mathematics.double3 b, RadioKind kb)
            {
                var r = RadioLink.Quality(a, ka, b, kb, RadioBand.Uhf(1));
                Debug.LogWarning($"[NETTEST] link {name}: quality {r.quality:0.00}, distance {r.distance / 1000:0.0} km, horizon {r.horizon / 1000:0} km, clearance {(r.clearance == float.MaxValue ? "-" : r.clearance.ToString("0"))} m");
            }
            Unity.Mathematics.double3 Up(Unity.Mathematics.double3 p, double h) => new Unity.Mathematics.double3(p.x, TerrainProfile.Height(p.x, p.z) + h, p.z);
            Case("RJEC ground - RJCB ground (handheld)", rjec, RadioKind.Handheld, rjcb, RadioKind.Handheld);
            Case("RJEC jet on apron - RJCB jet on apron", rjec, RadioKind.Aircraft, rjcb, RadioKind.Aircraft);
            Case("RJEC jet 6000 m - RJCB jet on apron", Up(rjec, 6000), RadioKind.Aircraft, rjcb, RadioKind.Aircraft);
            Case("RJEC handheld - handheld 2 km", rjec, RadioKind.Handheld, Up(rjec + new Unity.Mathematics.double3(2000, 0, 0), 0), RadioKind.Handheld);
            Case("RJEC handheld - handheld 8 km", rjec, RadioKind.Handheld, Up(rjec + new Unity.Mathematics.double3(0, 0, -8000), 0), RadioKind.Handheld);
            Case("RJEC handheld - jet 3000 m 60 km SE", rjec, RadioKind.Handheld, Up(rjec + new Unity.Mathematics.double3(42000, 0, -42000), 3000), RadioKind.Aircraft);
            Case("RJEC jet 300 m AGL - jet 300 m AGL 70 km E", Up(rjec, 300), RadioKind.Aircraft, Up(rjec + new Unity.Mathematics.double3(70000, 0, 0), 300), RadioKind.Aircraft);
            Case("RJEC jet 9000 m - jet 9000 m 400 km", Up(rjec, 9000), RadioKind.Aircraft, rjec + new Unity.Mathematics.double3(400000, 9000, 0), RadioKind.Aircraft);
        }

        /// <summary>受信の良さごとの音を WAV に書く(聞いて確かめる用)</summary>
        static void Wavs()
        {
            if (voice == null) return;
            foreach (float q in new[] { 1f, 0.5f, 0.2f })
            {
                var go = new GameObject("Radio Offline");
                var sp = go.AddComponent<RadioSpeaker>();
                sp.Offline();
                var mic = new RadioMic();
                mic.Pending.AddRange(voice);
                var outp = new System.Collections.Generic.List<float>();
                var block = new float[RadioMic.FRAME];
                ushort n = 1;
                byte[] f;
                int pushed = 0;
                while ((f = mic.NextFrame(true)) != null)
                {
                    sp.Push(0, 1, n++, mic.Pending.Count == 0, q, f);
                    if (++pushed >= 3) { sp.Render(block, 1); outp.AddRange(block); }
                }
                for (int i = 0; i < 20; i++) { sp.Render(block, 1); outp.AddRange(block); }
                Object.DestroyImmediate(go);
                string path = Path.GetFullPath($"Captures/radio_q{q * 100:000}.wav");
                WriteWav(path, outp);
                Debug.LogWarning($"[NETTEST] wrote {path} ({outp.Count / (float)RadioMic.RATE:0.0} s)");
            }
        }

        static void WriteWav(string path, System.Collections.Generic.List<float> s)
        {
            using var w = new BinaryWriter(File.Create(path));
            int rate = RadioMic.RATE, bytes = s.Count * 2;
            w.Write("RIFF".ToCharArray()); w.Write(36 + bytes); w.Write("WAVE".ToCharArray());
            w.Write("fmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(bytes);
            foreach (float v in s) w.Write((short)Mathf.Clamp(v * 32767f, -32768f, 32767f));
        }

        static void Report()
        {
            var g = NetGame.Instance;
            if (g != null) foreach (var p in g.Players) Debug.LogWarning($"[NETTEST] player {p.id} {p.name} team {p.team} {p.airfield} alive {p.alive} deaths {p.deaths}");
            Debug.LogWarning($"[NETTEST] body at {WorldSpace.ToWorld(body.transform.position)}, plane at {WorldSpace.ToWorld(plane.transform.position)}, gap {Vector3.Distance(body.transform.position, plane.transform.position):0.0} m, plane grounded {plane.State.onGround}, engine {plane.State.engine}");
        }

        static Camera Own(GameObject who)
        {
            foreach (Camera c in who.GetComponentsInChildren<Camera>()) if (c.enabled && c.name != "ScopeCamera") return c;
            return Camera.main;
        }

        static void Outside(AircraftController jet, string name, Vector3 offset)
        {
            var go = new GameObject("Test Camera", typeof(Camera));
            var cam = go.GetComponent<Camera>();
            cam.farClipPlane = 150000f;
            cam.nearClipPlane = 0.3f;
            cam.fieldOfView = 55f;
            go.transform.position = jet.transform.TransformPoint(offset);
            go.transform.LookAt(jet.transform.position + Vector3.up * 1.5f);
            Shoot(cam, name);
            Object.DestroyImmediate(go);
        }

        static void Shoot(Camera cam, string name)
        {
            if (cam == null) { Debug.LogWarning($"[NETTEST] no camera for {name}"); return; }
            Directory.CreateDirectory("Captures");
            var keep = cam.targetTexture;
            cam.targetTexture = rt;
            for (int i = 0; i < 32; i++) cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(WIDE, HIGH, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, WIDE, HIGH), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = keep;
            File.WriteAllBytes(Path.Combine("Captures", name + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Debug.LogWarning($"[NETTEST] capture {name}");
        }
    }
}
