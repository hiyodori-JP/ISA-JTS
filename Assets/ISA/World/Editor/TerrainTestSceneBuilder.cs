using ISA.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ISA.World.Editor
{
    public static class TerrainTestSceneBuilder
    {
        const string ScenePath = "Assets/ISA/Scenes/TerrainTest.unity";

        [MenuItem("ISA/World/Create Terrain Test Scene")]
        public static void Create()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            Camera cam = Camera.main;
            cam.farClipPlane = 120000f;
            cam.nearClipPlane = 0.3f;
            // 帯広の西あたり(地図の中心付近)の上空 1500m、北西を向く
            cam.transform.SetPositionAndRotation(new Vector3(0, 1500, 0), Quaternion.Euler(15, -30, 0));
            cam.gameObject.AddComponent<FreeFlyCamera>();

            var world = new GameObject("World");
            var fo = world.AddComponent<FloatingOrigin>();
            fo.focus = cam.transform;
            var ts = world.AddComponent<TerrainStreamer>();
            ts.focus = cam.transform;
            ts.terrainLayers = DefaultLayers();
            var nav = world.AddComponent<TileNavMesh>();
            nav.focus = cam.transform;
            nav.streamer = ts;

            System.IO.Directory.CreateDirectory("Assets/ISA/Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[ISA] {ScenePath} を作成");
        }

        /// <summary>自動の塗り分けの既定のレイヤー(TerrainPainter の順: 草地 / 土 / 岩 / 高山 / 雪 / 砂)</summary>
        public static TerrainLayer[] DefaultLayers()
        {
            const string dir = "Assets/TerrainSampleAssets/TerrainLayers/";
            string[] names = { "Grass_A", "Grass_Soil", "Rock", "Heather", "Snow", "Sand" };
            var layers = new TerrainLayer[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                layers[i] = AssetDatabase.LoadAssetAtPath<TerrainLayer>($"{dir}{names[i]}_TerrainLayer.terrainlayer");
                if (layers[i] == null) { Debug.LogWarning($"[ISA] レイヤーが無い: {names[i]}"); return null; }
            }
            return layers;
        }

        /// <summary>バッチモード用: シーンを作って終了</summary>
        public static void CreateBatch()
        {
            Create();
            AssetDatabase.SaveAssets();
        }
    }
}
