using System.Collections.Generic;
using System.IO;
using ISA.Air;
using ISA.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ISA.World.Editor
{
    /// <summary>
    /// 飛行場シーンを実際にプレイして、操縦席と機外を撮る(Captures/)。
    /// バッチモード: -executeMethod ISA.World.Editor.FcPlayTest.Run (-quit は付けない)
    /// </summary>
    [InitializeOnLoad]
    public static class FcPlayTest
    {
        const string KEY = "ISA.FcPlayTest";
        const int WIDE = 2560, HIGH = 1440;
        static int frame, errors;
        static float began;
        static RenderTexture rt;

        static FcPlayTest()
        {
            if (!SessionState.GetBool(KEY, false)) return;
            Application.logMessageReceived += Count;
            EditorApplication.update += Tick;
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene(AirfieldSceneBuilder.ScenePath);
            SessionState.SetBool(KEY, true);
            EditorApplication.EnterPlaymode();
        }

        static void Count(string message, string stack, LogType type)
        {
            if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert) return;
            if (++errors <= 20) Debug.LogWarning($"[PLAYTEST] error: {message}\n{stack}");
        }

        static void Done(string why)
        {
            Debug.LogWarning($"[PLAYTEST] {why}, errors {errors}");
            SessionState.SetBool(KEY, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(errors == 0 ? 0 : 3);
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            var jet = Object.FindFirstObjectByType<AircraftController>();
            var chase = Object.FindFirstObjectByType<ChaseCamera>();
            var spawn = Object.FindFirstObjectByType<FlightSpawn>();
            var pilot = jet != null ? jet.GetComponent<FcPilot>() : null;
            Camera cam = Camera.main;
            if (jet == null || pilot == null || chase == null || cam == null)
            {
                if (++frame > 600) Done("aircraft not found");
                return;
            }
            if (began == 0f) { began = Time.realtimeSinceStartup; rt = new RenderTexture(WIDE, HIGH, 24, RenderTextureFormat.ARGB32); }
            if (Time.realtimeSinceStartup - began > 600f) { Done("timeout"); return; }
            frame++;
            FcState s = jet.State;
            // 1) 滑走路の上
            if (frame == 5) jet.Inputs.lights = FcAircraftLights.NAV | FcAircraftLights.LANDING;
            if (Time.time > 3f && step == 0) { Outside(cam, chase, pilot, "10_ground_outside", new Vector3(-13f, 3f, 11f)); step = 1; }
            else if (step == 1) { Cockpit(cam, chase, pilot, "11_ground_cockpit", 0f, 12f); step = 2; }
            else if (step == 2) { Cockpit(cam, chase, pilot, "12_ground_panel", 0f, 38f); step = 3; }
            // 2) 空中
            else if (step == 3)
            {
                Boarding(jet);
                spawn.airStart = true;
                spawn.Spawn();
                jet.Inputs.throttle = 1f;
                chase.cockpit = true; chase.yaw = 0f; chase.pitch = 0f;
                mark = Time.time;
                step = 4;
            }
            else if (step == 4 && Time.time > mark + 4f) { Cockpit(cam, chase, pilot, "13_air_cockpit_hud", 0f, 6f); step = 5; }
            else if (step == 5)
            {
                Cockpit(cam, chase, pilot, "14_air_panel", 0f, 36f);
                // FlightGear の計器の寄り: 予備 ADI、VSI と AOA、油圧計
                Close(cam, pilot, jet.transform, "16_air_stdby_adi", new Vector3(0.144f, 2.61f, 5.05f), 9f);
                Close(cam, pilot, jet.transform, "17_air_vsi_aoa", new Vector3(0f, 2.40f, 4.95f), 22f);
                Close(cam, pilot, jet.transform, "18_air_engine", new Vector3(0.19f, 2.30f, 4.85f), 24f);
                step = 6;
            }
            else if (step == 6)
            {
                // RWR の色を見るための見本の脅威: 捜索・追尾・ミサイル
                Vector3 at = jet.transform.position;
                FcThreats.Put(-1, at + jet.transform.forward * 20000f + jet.transform.right * 9000f, 7, FcThreat.SEARCH);
                FcThreats.Put(-2, at - jet.transform.right * 15000f, 20, FcThreat.TRACK);
                FcThreats.Put(-3, at - jet.transform.forward * 8000f + jet.transform.right * 6000f, 9, FcThreat.MISSILE);
                Outside(cam, chase, pilot, "15_air_outside", new Vector3(9f, 3f, -20f));
                FcThreats.Clear();
                // 照準ポッドを暖機済みにして、映像が描かれるまで少し待つ
                var pod = pilot.Weapons?.pod;
                if (pod != null)
                {
                    pod.aboard = true; pod.powered = pod.startTime; pod.overrideStandby = false;
                    // 映像の細かさが分かるよう飛行場に向ける
                    var field = Object.FindFirstObjectByType<Airfield>();
                    if (field != null) { pod.track = PodTrack.INR; pod.point = field.transform.position; }
                }
                mark = Time.time;
                step = 7;
            }
            else if (step == 7 && Time.time > mark + 1.5f)
            {
                Outside(cam, chase, pilot, "19_pod_outside", new Vector3(9f, 3f, -20f));
                // 夕方(太陽の高さ 4°)、少し雲のある晴れ
                var sky = FcSky.Instance;
                if (sky != null)
                {
                    FcWeather.Cloud = 0.25f;
                    FcWeather.StartSeconds = (float)(sky.TimeOfSunAltitude(4f, true) - Time.time);
                    sky.Refresh();
                    Debug.LogWarning($"[PLAYTEST] sky: clock {FcWeather.Clock / 3600}:{FcWeather.Clock / 60 % 60:00}, sun alt {sky.SunAltitude:F1}, dir {sky.SunDirection}");
                }
                else { Debug.LogWarning("[PLAYTEST] no FcSky"); errors++; }
                mark = Time.time;
                step = 8;
            }
            else if (step == 8 && Time.time > mark + 4f)
            {
                Cockpit(cam, chase, pilot, "20_evening_cockpit", 0f, 0f);
                step = 9; mark = Time.time; weather = -1;
            }
            // 天気のプリセットを順に: 昼 14 時、機体の後ろから前を見る
            else if (step == 9 && Time.time > mark + 2f)
            {
                var sky = FcSky.Instance;
                if (weather >= 0 && sky != null)
                    Ahead(cam, chase, pilot, jet.transform, $"2{weather + 1}_clouds_{(FcWeatherPreset)weather}", sky);
                weather++;
                if (weather > (int)FcWeatherPreset.Mixed || sky == null) { step = 10; view = 0; }
                else
                {
                    FcWeather.Preset = weather;
                    FcWeather.StartSeconds = 14f * 3600f - Time.time;
                    sky.Refresh();
                }
                mark = Time.time;
            }
            // 雲の下・中・上、夕日、夜
            else if (step == 10 && Time.time > mark + 2f)
            {
                var sky = FcSky.Instance;
                if (view > 0 && sky != null) Look(cam, chase, pilot, jet.transform, sky, Views[view - 1]);
                if (view >= Views.Length || sky == null) { FcWeather.Preset = -1; step = 11; }
                else
                {
                    var v = Views[view];
                    FcWeather.Preset = (int)v.preset;
                    FcWeather.StartSeconds = (float)(v.sun > 90f ? 14f * 3600f : sky.TimeOfSunAltitude(v.sun, true)) - Time.time;
                    sky.Refresh();
                }
                view++;
                mark = Time.time;
            }
            else if (step == 11)
            {
                Debug.LogWarning($"[PLAYTEST] IAS {s.indicated * 1.944f:F0} kt, alt {jet.transform.position.y:F0}, G {s.load:F2}, crashed {s.crashed} {s.crashReason}, frames {frame}");
                Done("finished");
            }
        }

        /// <summary>乗り降りの確認: 仮の歩兵を機体の脇に置いて、乗って、降りる</summary>
        static void Boarding(AircraftController jet)
        {
            var who = new GameObject("Walker");
            who.transform.position = jet.transform.TransformPoint(new Vector3(-3f, 0f, 4f));
            jet.playerInput = false;
            bool can = FcBoarding.CanEnter(jet, who.transform.position);
            FcBoarding.Enter(jet, who);
            bool entered = jet.occupant == who && jet.playerInput && !who.activeSelf;
            bool busy = FcBoarding.CanLeave(jet);
            float rpm = jet.State.rpm;
            jet.State.rpm = 0f;
            bool still = FcBoarding.CanLeave(jet);
            FcBoarding.Leave(jet);
            bool left = jet.occupant == null && !jet.playerInput && who.activeSelf;
            Debug.LogWarning($"[PLAYTEST] boarding: can {can}, entered {entered}, leave while running {busy}, leave stopped {still}, left {left}, at {jet.transform.InverseTransformPoint(who.transform.position)}");
            if (!can || !entered || busy || !still || !left) errors++;
            jet.State.rpm = rpm;
            jet.playerInput = true;
            Object.FindFirstObjectByType<ChaseCamera>(FindObjectsInactive.Include).gameObject.SetActive(true);
            Object.Destroy(who);
        }

        static int step, weather, view;

        struct View { public string name; public FcWeatherPreset preset; public float sun, alt, pitch; public bool toSun, search; }
        static readonly View[] Views =
        {
            new View { name = "27_view_below", preset = FcWeatherPreset.Cloudy, sun = 99f, alt = 600f, pitch = -18f },
            new View { name = "28_view_inside", preset = FcWeatherPreset.Overcast, sun = 99f, alt = 1250f, pitch = 0f },
            new View { name = "29_view_above", preset = FcWeatherPreset.Overcast, sun = 99f, alt = 6000f, pitch = 6f },
            new View { name = "30_view_sunset", preset = FcWeatherPreset.Cloudy, sun = 3f, alt = 2600f, pitch = 1f, toSun = true, search = true },
            new View { name = "31_view_night", preset = FcWeatherPreset.Cloudy, sun = -14f, alt = 2600f, pitch = 2f, search = true },
        };

        static void Look(Camera cam, ChaseCamera chase, FcPilot pilot, Transform jet, FcSky sky, View v)
        {
            chase.cockpit = false;
            chase.Place();
            Vector3 fwd = v.toSun ? sky.SunDirection : jet.forward;
            fwd = Vector3.ProjectOnPlane(fwd, Vector3.up).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, fwd);
            Vector3 at = jet.position - fwd * 25f;
            at.y = v.alt - (float)WorldSpace.Origin.y;
            var probe = new Vector3[9];
            for (int i = 0; v.search && i < 150; i++)
            {
                for (int j = 0; j < 9; j++) probe[j] = at + fwd * (j * 250f) + side * ((j % 3 - 1) * 300f);
                if (Mathf.Max(sky.CloudAt(probe)) < 0.0005f) break;
                at -= fwd * 600f + side * 200f;
            }
            cam.transform.position = at;
            cam.transform.rotation = Quaternion.LookRotation(Quaternion.AngleAxis(v.pitch, side) * fwd, Vector3.up);
            sky.SnapInCloud();
            Shoot(cam, pilot, v.name, false);
            Debug.LogWarning($"[PLAYTEST] view {v.name}: in cloud {sky.InCloud:F2}, sun alt {sky.SunAltitude:F1}, camera alt {at.y + WorldSpace.Origin.y:F0}");
            chase.cockpit = true;
        }
        static float mark;

        static void Ahead(Camera cam, ChaseCamera chase, FcPilot pilot, Transform jet, string name, FcSky sky)
        {
            chase.cockpit = false;
            chase.Place();
            Vector3 fwd = Vector3.ProjectOnPlane(jet.forward, Vector3.up).normalized;
            // 雲を見る高さと見下ろす角度(プリセットごと)
            float[] alt = { 3000f, 2600f, 2000f, 2600f, 2200f, 3200f };
            float[] down = { 10f, 2f, 3f, 1f, 2f, 4f };
            int k = Mathf.Clamp(weather, 0, alt.Length - 1);
            Vector3 at = jet.position - fwd * 25f;
            at.y = alt[k] - (float)WorldSpace.Origin.y;
            cam.transform.position = at;
            // 雲の中や雲のすぐ前を避けて、晴れた所まで後ろへずらす
            Vector3 side = Vector3.Cross(Vector3.up, fwd);
            var probe = new Vector3[9];
            for (int i = 0; i < 150; i++)
            {
                for (int j = 0; j < 9; j++) probe[j] = at + fwd * (j * 250f) + side * ((j % 3 - 1) * 300f);
                float near = Mathf.Max(sky.CloudAt(probe));
                if (near < 0.0005f) break;
                at -= fwd * 600f + side * 200f;
            }
            cam.transform.position = at;
            cam.transform.rotation = Quaternion.LookRotation(Quaternion.AngleAxis(down[k], Vector3.Cross(Vector3.up, fwd)) * fwd, Vector3.up);
            sky.SnapInCloud();
            Shoot(cam, pilot, name, false);
            Debug.LogWarning($"[PLAYTEST] clouds {name}: in cloud {sky.InCloud:F2}, camera alt {at.y + WorldSpace.Origin.y:F0}");
            chase.cockpit = true;
        }

        static void Cockpit(Camera cam, ChaseCamera chase, FcPilot pilot, string name, float yaw, float pitch)
        {
            chase.cockpit = true;
            chase.yaw = yaw;
            chase.pitch = pitch;
            chase.Place();
            Shoot(cam, pilot, name, true);
        }

        static void Close(Camera cam, FcPilot pilot, Transform jet, string name, Vector3 at, float fov)
        {
            float was = cam.fieldOfView;
            Vector3 target = jet.TransformPoint(at);
            cam.transform.rotation = Quaternion.LookRotation(target - cam.transform.position, jet.up);
            cam.fieldOfView = fov;
            Shoot(cam, pilot, name, true);
            cam.fieldOfView = was;
        }

        static void Outside(Camera cam, ChaseCamera chase, FcPilot pilot, string name, Vector3 from)
        {
            chase.cockpit = false;
            chase.Place();
            Transform t = chase.target;
            cam.transform.position = t.TransformPoint(from);
            cam.transform.rotation = Quaternion.LookRotation(t.TransformPoint(new Vector3(0, 2f, 0)) - cam.transform.position, Vector3.up);
            Shoot(cam, pilot, name, true);
            chase.cockpit = true;
        }

        static void Shoot(Camera cam, FcPilot pilot, string name, bool overlay)
        {
            Directory.CreateDirectory("Captures");
            FcCanvas.SizeOverride = new Vector2Int(WIDE, HIGH);
            cam.targetTexture = rt;
            pilot.Draw(cam);
            // バッチモードではカメラが自動で描かれない: ポッドの映像カメラを先に描いてから画面を組み直す
            bool feeds = false;
            foreach (Camera c in Camera.allCameras)
                if (c.name == "FcFeed" && c.targetTexture != null) { for (int i = 0; i < 4; i++) c.Render(); feeds = true; }
            if (feeds) pilot.Draw(cam);
            // 雲は時間方向に積み重ねて細かくなる: 何枚か描いてから撮る
            for (int i = 0; i < 48; i++) cam.Render();
            if (overlay)
                foreach (FcCanvas canvas in pilot.Overlays()) canvas.DrawOnto(rt);
            RenderTexture.active = rt;
            var tex = new Texture2D(WIDE, HIGH, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, WIDE, HIGH), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            FcCanvas.SizeOverride = default;
            File.WriteAllBytes(Path.Combine("Captures", name + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Debug.LogWarning($"[PLAYTEST] capture {name}");
        }
    }
}
