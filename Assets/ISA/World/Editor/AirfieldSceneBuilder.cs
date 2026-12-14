using ISA.Air;
using ISA.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace ISA.World.Editor
{
    /// <summary>とかち帯広空港の F-16 シーン。プレイを押すと、このシーンから始まる(PlayFromAirfield)</summary>
    public static class AirfieldSceneBuilder
    {
        public const string ScenePath = "Assets/ISA/Scenes/Airfield_RJCB.unity";
        const string ProfilePath = "Assets/ISA/Scenes/Airfield_RJCB_Sky.asset";

        [MenuItem("ISA/Air/Create Airfield Scene (RJCB)")]
        public static void Create()
        {
            CreateBare(ProfilePath, out var scene, out Camera cam, out FloatingOrigin fo, out TerrainStreamer ts);
            var world = fo.gameObject;

            var field = new GameObject("Airfield RJCB").AddComponent<Airfield>();

            var jet = new GameObject("F-16C");
            var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ISA/Air/Models/F16C/F16C.fbx");
            if (model != null)
            {
                var body = ((GameObject)PrefabUtility.InstantiatePrefab(model)).transform;
                body.SetParent(jet.transform, false);
                FcModels.FaceForward(body);
            }
            var we = jet.AddComponent<WorldEntity>();
            we.category = EntityCategory.Aircraft;
            we.isPlayer = true;
            var ac = jet.AddComponent<AircraftController>();
            ac.airStart = false;

            var chase = cam.gameObject.AddComponent<ChaseCamera>();
            chase.target = jet.transform;

            fo.focus = jet.transform;
            ts.focus = jet.transform;

            var spawn = world.AddComponent<FlightSpawn>();
            spawn.airfield = field;
            spawn.aircraft = ac;
            spawn.streamer = ts;
            spawn.floatingOrigin = fo;

            System.IO.Directory.CreateDirectory("Assets/ISA/Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
            var list = new System.Collections.Generic.List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            list.RemoveAll(s => s.path == ScenePath);
            list.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
            PlayFromAirfield.Apply();
            Debug.Log($"[ISA] {ScenePath} を作成");
        }

        /// <summary>空・光・地形だけのシーン(マルチプレイのシーンでも使う)</summary>
        public static void CreateBare(string profilePath, out UnityEngine.SceneManagement.Scene scene, out Camera cam, out FloatingOrigin fo, out TerrainStreamer ts)
        {
            scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            cam = Camera.main;
            cam.farClipPlane = 150000f;
            cam.nearClipPlane = 0.3f;
            cam.fieldOfView = 65f;
            Light sun = Object.FindFirstObjectByType<Light>();
            if (sun)
            {
                sun.transform.rotation = Quaternion.Euler(40, 150, 0);
                var hd = sun.GetComponent<HDAdditionalLightData>();
                sun.intensity = 100000f;
                if (hd) hd.SetIntensity(100000f, LightUnit.Lux);
            }
            CreateVolume(profilePath);

            var world = new GameObject("World");
            fo = world.AddComponent<FloatingOrigin>();
            ts = world.AddComponent<TerrainStreamer>();
            ts.terrainLayers = TerrainTestSceneBuilder.DefaultLayers();

        }

        /// <summary>空・露出・霧(アセットとして保存。シーンに残すため)</summary>
        static void CreateVolume(string ProfilePath)
        {
            AssetDatabase.DeleteAsset(ProfilePath);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, ProfilePath);
            var env = profile.Add<VisualEnvironment>(true);
            env.skyType.Override((int)SkyType.PhysicallyBased);
            env.skyAmbientMode.Override(SkyAmbientMode.Dynamic);
            profile.Add<PhysicallyBasedSky>(true);
            var exp = profile.Add<Exposure>(true);
            exp.mode.Override(ExposureMode.Fixed);
            exp.fixedExposure.Override(13.5f);
            var blur = profile.Add<MotionBlur>(true);   // 計器と HUD がぶれるので切る
            blur.intensity.Override(0f);
            var fog = profile.Add<Fog>(true);
            fog.enabled.Override(true);
            fog.meanFreePath.Override(60000f);
            fog.maximumHeight.Override(3000f);
            foreach (var c in profile.components) { c.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy; AssetDatabase.AddObjectToAsset(c, profile); }
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            var go = new GameObject("Sky and Fog Volume");
            var vol = go.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 10;
            vol.sharedProfile = profile;
        }

        public static void CreateBatch() { Create(); AssetDatabase.SaveAssets(); }
    }

    /// <summary>プレイを押したら、飛行場のシーンから始める(メニューで切り替え)</summary>
    [InitializeOnLoad]
    public static class PlayFromAirfield
    {
        const string Key = "ISA.PlayFromAirfield.Off";
        const string Menu = "ISA/Air/Play From Airfield";

        static PlayFromAirfield() => EditorApplication.delayCall += Apply;

        public static void Apply()
        {
            bool on = !EditorPrefs.GetBool(Key, false);
            var asset = AssetDatabase.LoadAssetAtPath<SceneAsset>(AirfieldSceneBuilder.ScenePath);
            EditorSceneManager.playModeStartScene = on ? asset : null;
        }

        [MenuItem(Menu)]
        static void Toggle() { EditorPrefs.SetBool(Key, !EditorPrefs.GetBool(Key, false)); Apply(); }

        [MenuItem(Menu, true)]
        static bool ToggleValidate() { Menu.ToString(); UnityEditor.Menu.SetChecked(Menu, !EditorPrefs.GetBool(Key, false)); return true; }
    }
}
