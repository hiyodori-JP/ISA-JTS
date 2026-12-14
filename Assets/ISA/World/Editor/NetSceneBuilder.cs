using System.Collections.Generic;
using FishNet.Managing;
using FishNet.Managing.Object;
using FishNet.Managing.Transporting;
using FishNet.Object;
using FishNet.Transporting.Tugboat;
using ISA.Air;
using ISA.Core;
using ISA.Net;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ISA.World.Editor
{
    /// <summary>マルチプレイのシーン(北海道、空港 2 つ)とプレハブ(機体・歩兵・NetGame)を作る</summary>
    public static class NetSceneBuilder
    {
        public const string ScenePath = "Assets/ISA/Scenes/Multiplayer_Hokkaido.unity";
        const string Folder = "Assets/ISA/Net/Prefabs";
        const string JetPath = Folder + "/NetF16C.prefab";
        const string BodyPath = Folder + "/NetInfantry.prefab";
        const string GamePath = Folder + "/NetGame.prefab";

        // 他の人の歩兵でも動かしたままにする部品
        static readonly HashSet<string> Shared = new HashSet<string>
        {
            "Animator", "Team", "Health", "HitZone", "RagdollSwitch", "HitReaction", "NetworkObject", "FcNetInfantry", "LODGroup",
        };

        [MenuItem("ISA/Net/Create Multiplayer Scene")]
        public static void Create()
        {
            System.IO.Directory.CreateDirectory(Folder);
            NetworkObject jet = Jet();
            NetworkObject body = Body();
            NetworkObject game = Game(jet, body);
            Register(jet, body, game);
            Scene(game.GetComponent<NetGame>());
        }

        public static void CreateBatch() { Create(); AssetDatabase.SaveAssets(); }

        static NetworkObject Jet()
        {
            var root = new GameObject("NetF16C");
            var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ISA/Air/Models/F16C/F16C.fbx");
            if (model != null)
            {
                var m = ((GameObject)PrefabUtility.InstantiatePrefab(model)).transform;
                m.SetParent(root.transform, false);
                FcModels.FaceForward(m);
            }
            var we = root.AddComponent<WorldEntity>();
            we.category = EntityCategory.Aircraft;
            var ac = root.AddComponent<AircraftController>();
            ac.airStart = false;
            ac.simulate = false;
            ac.playerInput = false;
            root.AddComponent<NetworkObject>();
            root.AddComponent<FcNetAircraft>();
            root.AddComponent<AircraftNetOwner>();
            root.AddComponent<NetSendThrottle>();
            var p = PrefabUtility.SaveAsPrefabAsset(root, JetPath);
            Object.DestroyImmediate(root);
            return p.GetComponent<NetworkObject>();
        }

        /// <summary>SampleScene の歩兵をもとに作る</summary>
        static NetworkObject Body()
        {
            var keep = EditorSceneManager.GetActiveScene().path;
            var sample = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Single);
            FpsPlayer player = Object.FindFirstObjectByType<FpsPlayer>(FindObjectsInactive.Include);
            if (player == null) throw new System.Exception("SampleScene に FpsPlayer が無い");
            GameObject copy = Object.Instantiate(player.gameObject);
            copy.name = "NetInfantry";
            copy.transform.SetParent(null);
            copy.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (Transform t in copy.GetComponentsInChildren<Transform>(true)) GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
            if (copy.GetComponent<FcBoarder>() == null) copy.AddComponent<FcBoarder>();
            copy.AddComponent<NetworkObject>();
            var net = copy.AddComponent<FcNetInfantry>();
            var owner = new List<Behaviour>();
            foreach (Behaviour b in copy.GetComponentsInChildren<Behaviour>(true))
            {
                if (b == null || Shared.Contains(b.GetType().Name) || b is NetworkBehaviour) continue;
                owner.Add(b);
                b.enabled = false;
            }
            net.ownerOnly = owner.ToArray();
            var p = PrefabUtility.SaveAsPrefabAsset(copy, BodyPath);
            Object.DestroyImmediate(copy);
            Debug.Log($"[ISA] infantry prefab: {owner.Count} owner-only parts");
            return p.GetComponent<NetworkObject>();
        }

        static NetworkObject Game(NetworkObject jet, NetworkObject body)
        {
            var root = new GameObject("NetGame");
            root.AddComponent<NetworkObject>();
            var g = root.AddComponent<NetGame>();
            root.AddComponent<NetRadio>();
            g.aircraftPrefab = jet;
            g.infantryPrefab = body;
            var p = PrefabUtility.SaveAsPrefabAsset(root, GamePath);
            Object.DestroyImmediate(root);
            return p.GetComponent<NetworkObject>();
        }

        static void Register(params NetworkObject[] list)
        {
            var dpo = AssetDatabase.LoadAssetAtPath<DefaultPrefabObjects>("Assets/DefaultPrefabObjects.asset");
            if (dpo == null) { Debug.LogError("[ISA] DefaultPrefabObjects.asset が無い"); return; }
            foreach (var n in list) dpo.AddObject(n, true, false);
            // 中身を入れ替えたプレハブは、Fish-Net の識別番号(パスのハッシュ)を付け直す
            typeof(DefaultPrefabObjects).GetMethod("SetAssetPathHashes", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(dpo, new object[] { 0 });
            foreach (var n in list) { EditorUtility.SetDirty(n); PrefabUtility.SavePrefabAsset(n.gameObject); }
            EditorUtility.SetDirty(dpo);
            AssetDatabase.SaveAssets();
        }

        static void Scene(NetGame game)
        {
            AirfieldSceneBuilder.CreateBare("Assets/ISA/Scenes/Multiplayer_Hokkaido_Sky.asset", out var scene, out Camera cam, out FloatingOrigin fo, out TerrainStreamer ts);

            // 対角線上の空港: 北西 = 旭川、南東 = 帯広(どちらのチームも出られる)
            var blue = new GameObject("Airfield RJEC").AddComponent<Airfield>();
            blue.icao = "RJEC"; blue.displayName = "Asahikawa";
            blue.latitude = 43.6708; blue.longitude = 142.4475; blue.headingTrue = 337f; blue.length = 2500f; blue.width = 60f; blue.team = 0;
            var red = new GameObject("Airfield RJCB").AddComponent<Airfield>();
            red.team = 0;

            // 待っている間のカメラ(2 つの空港の中ほど、上空)
            cam.name = "Lobby Camera";
            cam.transform.SetPositionAndRotation(new Vector3(-13000f, 9000f, -28000f), Quaternion.Euler(25f, -30f, 0f));
            fo.focus = cam.transform;
            ts.focus = cam.transform;

            var net = new GameObject("Network");
            var nm = net.AddComponent<NetworkManager>();
            var tm = net.AddComponent<TransportManager>();
            var tug = net.AddComponent<Tugboat>();
            tm.Transport = tug;
            nm.SpawnablePrefabs = AssetDatabase.LoadAssetAtPath<DefaultPrefabObjects>("Assets/DefaultPrefabObjects.asset");
            net.AddComponent<NetBootstrap>();
            var launcher = net.AddComponent<NetLauncher>();
            launcher.network = nm;
            launcher.gamePrefab = game;
            launcher.lobbyCamera = cam;
            net.AddComponent<FcMap>();

            EditorSceneManager.SaveScene(scene, ScenePath);
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            list.RemoveAll(s => s.path == ScenePath);
            list.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
            Debug.Log($"[ISA] {ScenePath} を作成");
        }
    }
}
