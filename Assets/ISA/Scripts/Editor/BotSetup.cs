using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// ボットの準備用のメニュー(Tools → FPS → Bot)。
///  - NavMesh を焼く: シーンに NavMeshSurface を作り(無ければ)、コライダーのある地形・建物から、歩ける場所を焼く
///  - テスト用のボットを置く: カプセルの体(胸・頭の当たり判定つき)のボットを、シーンビューの前に置く。アニメーション・モデルが無くても動く
///  - 選んだものをボットにする: 選んだオブジェクト(モデル + ラグドール)に、ボットに必要なコンポーネントを付ける
/// </summary>
[InitializeOnLoad]
public static class BotSetup
{
    private const string WeaponPath = "Assets/ISA/Data/WeaponsData/M4A1_Data.asset";
    private const string DataFolder = "Assets/ISA/Data";

    // エディタを開いたとき・スクリプトを読み直したときに、ボットの設定データ(BotData)と強さのデータ(BotSkillData)が無ければ作る
    static BotSetup()
    {
        EditorApplication.delayCall += () => CreateData(false);
    }

    [MenuItem("Tools/FPS/Bot/設定データを作る(BotData・BotSkillData)")]
    private static void CreateDataFromMenu() => CreateData(true);

    private static void CreateData(bool select)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || !AssetDatabase.IsValidFolder(DataFolder)) return;
        var skill = CreateIfMissing<BotSkillDef>("BotSkillData");
        var data = CreateIfMissing<BotDef>("BotData");
        if (data != null && AssetDatabase.GetAssetPath(data) == DataFolder + "/BotData.asset" && data.skillDef == null && skill != null)
        {
            data.skillDef = skill;
            data.weapon = AssetDatabase.LoadAssetAtPath<WeaponDef>(WeaponPath);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
        }
        if (select && data != null) { Selection.activeObject = data; EditorGUIUtility.PingObject(data); }
    }

    /// <summary>そのデータが、プロジェクトのどこにも無ければ、Data に作る。あれば、それを返す</summary>
    private static T CreateIfMissing<T>(string file) where T : ScriptableObject
    {
        string[] found = AssetDatabase.FindAssets("t:" + typeof(T).Name);
        if (found.Length > 0) return AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(found[0]));
        var asset = ScriptableObject.CreateInstance<T>();
        AssetDatabase.CreateAsset(asset, $"{DataFolder}/{file}.asset");
        AssetDatabase.SaveAssets();
        Debug.Log($"[BotSetup] データを作った: {DataFolder}/{file}.asset");
        return asset;
    }

    [MenuItem("Tools/FPS/Bot/NavMesh を焼く")]
    private static void BakeNavMesh()
    {
        var surface = Object.FindFirstObjectByType<NavMeshSurface>();
        if (surface == null)
        {
            var go = new GameObject("NavMesh");
            Undo.RegisterCreatedObjectUndo(go, "Create NavMesh");
            surface = go.AddComponent<NavMeshSurface>();
        }
        surface.collectObjects = CollectObjects.All;
        surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;   // 当たり判定のあるものだけ(地形・建物)。植生など、見た目だけのものは、歩ける場所に入れない
        surface.BuildNavMesh();
        EditorSceneManager.MarkSceneDirty(surface.gameObject.scene);
        Debug.Log("[Bot] NavMesh を焼きました。シーンを保存してください(NavMesh のデータは、シーンの隣に保存されます)。ボット・プレイヤーを置いたあとに焼き直すと、その体も含まれるので、ボットを置く前に焼いてください");
    }

    [MenuItem("Tools/FPS/Bot/テスト用のボットを置く(赤)")]
    private static void PlaceRed() => PlaceTestBot(TeamId.Red);

    [MenuItem("Tools/FPS/Bot/テスト用のボットを置く(青)")]
    private static void PlaceBlue() => PlaceTestBot(TeamId.Blue);

    private static void PlaceTestBot(TeamId teamId)
    {
        var root = new GameObject(teamId + " Bot");
        Undo.RegisterCreatedObjectUndo(root, "Place Bot");

        // シーンビューの前の、地面の上に置く
        Vector3 pos = Vector3.zero;
        var view = SceneView.lastActiveSceneView;
        if (view != null)
        {
            Transform cam = view.camera.transform;
            pos = cam.position + cam.forward * 8f;
            if (Physics.Raycast(pos + Vector3.up * 50f, Vector3.down, out RaycastHit hit, 200f)) pos = hit.point;
        }
        if (NavMesh.SamplePosition(pos, out NavMeshHit nav, 10f, NavMesh.AllAreas)) pos = nav.position;
        root.transform.position = pos;

        // 体: 胴のカプセル(胸の当たり判定)と、頭の球(頭の当たり判定。どの弾でも即死)
        Color color = teamId == TeamId.Red ? new Color(0.8f, 0.2f, 0.2f) : new Color(0.2f, 0.35f, 0.8f);
        var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        body.name = "Body";
        body.transform.SetParent(root.transform, false);
        body.transform.localPosition = new Vector3(0f, 0.75f, 0f);
        body.transform.localScale = new Vector3(0.5f, 0.75f, 0.5f);   // 高さ 1.5m
        var bodyZone = body.AddComponent<HitZone>();
        bodyZone.part = BodyPart.Chest;
        bodyZone.damageMultiplier = HitZone.DefaultMultiplier(BodyPart.Chest);
        Tint(body, color);

        var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        head.name = "Head";
        head.transform.SetParent(root.transform, false);
        head.transform.localPosition = new Vector3(0f, 1.62f, 0f);
        head.transform.localScale = Vector3.one * 0.26f;
        var headZone = head.AddComponent<HitZone>();
        headZone.part = BodyPart.Head;
        headZone.damageMultiplier = HitZone.DefaultMultiplier(BodyPart.Head);
        Tint(head, color * 0.8f);

        // 前を示す印(正面が分かるように)
        var nose = GameObject.CreatePrimitive(PrimitiveType.Cube);
        nose.name = "Front";
        Object.DestroyImmediate(nose.GetComponent<Collider>());
        nose.transform.SetParent(root.transform, false);
        nose.transform.localPosition = new Vector3(0f, 1.3f, 0.3f);
        nose.transform.localScale = new Vector3(0.1f, 0.1f, 0.3f);
        Tint(nose, Color.black);

        MakeBot(root, teamId);
        Selection.activeGameObject = root;
        EditorSceneManager.MarkSceneDirty(root.scene);
    }

    [MenuItem("Tools/FPS/Bot/選んだものをボットにする(赤)")]
    private static void MakeSelectedRed() => MakeSelected(TeamId.Red);

    [MenuItem("Tools/FPS/Bot/選んだものをボットにする(青)")]
    private static void MakeSelectedBlue() => MakeSelected(TeamId.Blue);

    private static void MakeSelected(TeamId teamId)
    {
        foreach (GameObject go in Selection.gameObjects) MakeBot(go, teamId);
    }

    /// <summary>ボットに必要なコンポーネントを付ける(すでにあるものは、そのまま)</summary>
    private static void MakeBot(GameObject go, TeamId teamId)
    {
        Undo.RegisterFullObjectHierarchyUndo(go, "Make Bot");

        var agent = Get<NavMeshAgent>(go);
        agent.radius = 0.35f;
        agent.height = 1.8f;
        agent.angularSpeed = 0f;       // 向きは、BotBrain が回す
        agent.acceleration = 12f;
        agent.stoppingDistance = 0f;

        var settings = Get<BotSettings>(go);   // 設定データ(BotData)を、ボットへ反映する
        if (settings.def == null) settings.def = CreateIfMissing<BotDef>("BotData");
        Get<Team>(go).id = teamId;
        Get<Health>(go);
        Get<BotPerception>(go);
        Get<Suppression>(go);   // 弾がかすめると、身を低くする(プレイヤーの画面効果は、プレイヤーにだけ出る)
        Get<BotFear>(go);       // 恐怖(狙い・射撃・移動に影響する)
        var weapon = Get<BotWeapon>(go);
        if (weapon.weapon == null) weapon.weapon = AssetDatabase.LoadAssetAtPath<WeaponDef>(WeaponPath);
        var brain = Get<BotBrain>(go);
        if (brain.playerDef == null) brain.playerDef = AssetDatabase.LoadAssetAtPath<PlayerDef>("Assets/ISA/Data/PlayerData.asset");
        if (go.GetComponentInChildren<Animator>() != null) Get<BotAnimation>(go);
        // 骨の Rigidbody(ラグドール)があるときだけ、ラグドールの切り替えを付ける
        if (go.GetComponentInChildren<Rigidbody>() != null) Get<RagdollSwitch>(go);
        EditorUtility.SetDirty(go);
    }

    private static T Get<T>(GameObject go) where T : Component
    {
        var c = go.GetComponent<T>();
        return c != null ? c : Undo.AddComponent<T>(go);
    }

    private static void Tint(GameObject go, Color color)
    {
        var r = go.GetComponent<Renderer>();
        if (r == null) return;
        var mat = new Material(r.sharedMaterial);
        mat.color = color;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        r.sharedMaterial = mat;   // シーンに埋め込まれる(アセットは作らない)
    }
}
