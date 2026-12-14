using System.IO;
using ISA.Air;
using ISA.Core;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace ISA.World.Editor
{
    /// <summary>実地形の確認用スクリーンショット(Captures/ に PNG)。バッチモード可(-nographics なし)</summary>
    public static class TerrainCapture
    {
        struct View
        {
            public string name; public double3 pos; public Vector3 euler;
            public View(string n, double e, double alt, double nKm, float pitch, float yaw)
            { name = n; pos = new double3(e * 1000, alt, nKm * 1000); euler = new Vector3(pitch, yaw, 0); }
        }

        // 東 km, 高度 m, 北 km, ピッチ, 方位
        static readonly View[] Views =
        {
            new View("01_tokachi_to_daisetsu", 16, 1500, -20, 6, -25),
            new View("02_hidaka_lowlevel", -22, 1400, -40, 4, -100),
            new View("03_daisetsu", -12, 2600, 45, 8, 0),
            new View("04_high_overview", 0, 9000, -85, 22, 0),
            new View("05_ground_painting", -24, -120, 28, 10, 40),   // 高度が負 = 地面からの高さ
            new View("08_plain_closeup", 12, -25, -30, 6, 10),
            new View("09_hidaka_slopes", -38, -300, -45, 8, -60),
        };

        // F-16(東 km, 高度 m, 北 km, 方位)
        static readonly double3 JetPos = new double3(12000, 1400, -26000);
        const float JetHeading = -35f;

        [MenuItem("ISA/World/Capture Terrain Screenshots")]
        public static void Capture()
        {
            Directory.CreateDirectory("Captures");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            Camera cam = Camera.main;
            cam.farClipPlane = 150000f;
            cam.nearClipPlane = 1f;
            cam.fieldOfView = 60f;
            Light sun = Object.FindFirstObjectByType<Light>();
            if (sun) { sun.transform.rotation = Quaternion.Euler(35, 140, 0); sun.intensity = 100000f; }

            // 露出を固定(自動露出だと空が暗く写る)
            var volGo = new GameObject("Exposure");
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 100;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var exp = profile.Add<Exposure>(true);
            exp.mode.Override(ExposureMode.Fixed);
            exp.fixedExposure.Override(13.5f);
            vol.sharedProfile = profile;

            var world = new GameObject("World");
            var ts = world.AddComponent<TerrainStreamer>();
            ts.nearRadius = 4;
            ts.terrainLayers = TerrainTestSceneBuilder.DefaultLayers();
            WorldSpace.ResetOrigin();
            var fo = world.AddComponent<FloatingOrigin>();

            var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
            var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            foreach (View v in Views)
            {
                fo.Shift(new double3(v.pos.x, 0, v.pos.z));
                ts.LoadAroundSync(v.pos);
                double3 p = v.pos;
                if (p.y < 0) p.y = ts.SampleHeight(p) - p.y;
                cam.transform.SetPositionAndRotation(WorldSpace.ToLocal(p), Quaternion.Euler(v.euler));
                cam.targetTexture = rt;
                for (int i = 0; i < 12; i++) cam.Render();   // 露出・空が落ち着くまで
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                cam.targetTexture = null;
                string path = Path.Combine("Captures", v.name + ".png");
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Debug.Log($"[ISA] capture {path}");
            }
            // ---- F-16(ISA Flight Core の飛行モデル)----
            fo.Shift(new double3(JetPos.x, 0, JetPos.z));
            ts.LoadAroundSync(JetPos);
            var jet = new GameObject("F-16C");
            jet.transform.SetPositionAndRotation(WorldSpace.ToLocal(JetPos), Quaternion.Euler(0, JetHeading, 0));
            var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ISA/Air/Models/F16C/F16C.fbx");
            if (model != null)
            {
                var m = (GameObject)PrefabUtility.InstantiatePrefab(model);
                m.transform.SetParent(jet.transform, false);
                FcModels.FaceForward(m.transform);
            }
            var ac = jet.AddComponent<AircraftController>();
            ac.playerInput = false;
            ac.ResetState();
            ac.Inputs.roll = 0f;
            ac.Simulate(8f);                       // 水平飛行(フライ・バイ・ワイヤが 1G を保つ)
            ac.Inputs.roll = 0.5f; ac.Simulate(0.6f);
            ac.Inputs.roll = 0f; ac.Inputs.pitch = 0.45f; ac.Simulate(2.5f);   // 旋回
            FcState s = ac.State;
            Debug.Log($"[ISA] F-16 after 11.1s: IAS {s.indicated * 1.944f:F0} kt, M{s.mach:F2}, alt {WorldSpace.ToWorld(jet.transform.position).y:F0} m, " +
                      $"AoA {s.alpha * Mathf.Rad2Deg:F1}, G {s.load:F2}, bank {Vector3.SignedAngle(Vector3.up, s.up, s.forward):F0}, crashed {s.crashed}");
            Vector3 jp = jet.transform.position;
            Shoot(cam, rt, tex, "06_f16_chase", jp - s.forward * 28f + s.up * 6f - s.right * 10f, jp + s.forward * 10f);
            Shoot(cam, rt, tex, "07_f16_side", jp + s.right * 22f + s.forward * 8f + s.up * 2f, jp);

            // ---- 地形タイルのナビメッシュ ----
            var nav = world.AddComponent<TileNavMesh>();
            nav.focus = cam.transform;
            nav.streamer = ts;
            cam.transform.position = jp;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            nav.BuildNow();
            var tri = NavMesh.CalculateTriangulation();
            Debug.Log($"[ISA] navmesh: {tri.vertices.Length} verts, {tri.indices.Length / 3} tris, {sw.ElapsedMilliseconds} ms");

            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
        }

        static void Shoot(Camera cam, RenderTexture rt, Texture2D tex, string name, Vector3 from, Vector3 at)
        {
            cam.transform.SetPositionAndRotation(from, Quaternion.LookRotation(at - from));
            cam.nearClipPlane = 0.3f;
            cam.targetTexture = rt;
            for (int i = 0; i < 12; i++) cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            string path = Path.Combine("Captures", name + ".png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Debug.Log($"[ISA] capture {path}");
        }
    }
}
