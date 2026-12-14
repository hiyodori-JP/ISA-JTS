using System.IO;
using System.Reflection;
using ISA.Air;
using ISA.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ISA.World.Editor
{
    /// <summary>飛行場のシーンで離陸を自動で試し、ログと Captures/ の画像に残す(バッチモード用)</summary>
    public static class AirfieldTakeoffTest
    {
        [MenuItem("ISA/Air/Takeoff Test (RJCB)")]
        public static void Run()
        {
            AirfieldSceneBuilder.Create();
            EditorSceneManager.OpenScene(AirfieldSceneBuilder.ScenePath);
            var field = Object.FindFirstObjectByType<Airfield>();
            var spawn = Object.FindFirstObjectByType<FlightSpawn>();
            var ac = Object.FindFirstObjectByType<AircraftController>();
            var ts = Object.FindFirstObjectByType<TerrainStreamer>();
            Camera cam = Camera.main;
            WorldSpace.ResetOrigin();
            Call(field, "Awake");
            ts.nearRadius = 3;
            Call(spawn, "Awake");
            Physics.SyncTransforms();
            Debug.Log($"[ISA] RJCB centre world ({field.Center.x / 1000:F2} km E, {field.Center.z / 1000:F2} km N), elevation {field.Elevation:F1} m");

            Directory.CreateDirectory("Captures");
            var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            FcState s = ac.State;
            Shoot(cam, rt, tex, "10_rjcb_lineup", ac.transform.position - ac.transform.forward * 26f + Vector3.up * 7f, ac.transform.position + ac.transform.forward * 30f);
            Shoot(cam, rt, tex, "11_rjcb_overview", ac.transform.position + new Vector3(900, 450, 600), field.transform.position);

            ac.Inputs.throttle = 1f;
            ac.Inputs.parkingBrake = false;
            float t = 0f, liftoff = -1f;
            bool shotRoll = false, shotClimb = false;
            while (t < 60f && !s.crashed)
            {
                float kt = s.indicated * 1.944f;
                float noseUp = Mathf.Asin(Mathf.Clamp(s.forward.y, -1, 1)) * Mathf.Rad2Deg;
                ac.Inputs.pitch = kt > 150f ? Mathf.Clamp((12f - noseUp) * 0.08f, -0.4f, 0.8f) : 0f;
                ac.Simulate(0.25f);
                t += 0.25f;
                if (liftoff < 0f && !s.onGround && t > 2f) { liftoff = t; Debug.Log($"[ISA] liftoff at {t:F1}s, {kt:F0} kt"); }
                if (liftoff > 0f && t - liftoff > 3f) ac.Inputs.gearDown = false;
                if (Mathf.Abs(t % 5f) < 0.01f)
                    Debug.Log($"[ISA] t={t:F0}s IAS {kt:F0} kt, AGL {(s.position.y - field.transform.position.y):F0} m, nose {noseUp:F1}, onGround {s.onGround}, gear {s.gear:F2}, AB {s.afterburner:F2}");
                if (!shotRoll && kt > 120f)
                {
                    shotRoll = true;
                    Vector3 p = ac.transform.position;
                    Shoot(cam, rt, tex, "12_rjcb_takeoff_roll", p + ac.transform.right * 25f - ac.transform.forward * 10f + Vector3.up * 3f, p);
                }
                if (!shotClimb && liftoff > 0f && t - liftoff > 8f)
                {
                    shotClimb = true;
                    Vector3 p = ac.transform.position;
                    ts.LoadAroundSync(WorldSpace.ToWorld(p));
                    Shoot(cam, rt, tex, "13_rjcb_climbout", p - s.forward * 30f + Vector3.up * 8f - s.right * 8f, p + s.forward * 20f);
                }
                if (liftoff > 0f && t - liftoff > 12f) break;
            }
            Debug.Log($"[ISA] takeoff test end: t={t:F1}s, crashed {s.crashed} {s.crashReason}");
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
            EditorSceneManager.OpenScene(AirfieldSceneBuilder.ScenePath);   // 保存したシーンに戻す(テストで動かした物は捨てる)
        }

        static void Call(Object o, string method) =>
            o.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(o, null);

        static void Shoot(Camera cam, RenderTexture rt, Texture2D tex, string name, Vector3 from, Vector3 at)
        {
            cam.transform.SetPositionAndRotation(from, Quaternion.LookRotation(at - from));
            cam.targetTexture = rt;
            for (int i = 0; i < 12; i++) cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            File.WriteAllBytes(Path.Combine("Captures", name + ".png"), tex.EncodeToPNG());
            Debug.Log($"[ISA] capture {name}");
        }
    }
}
