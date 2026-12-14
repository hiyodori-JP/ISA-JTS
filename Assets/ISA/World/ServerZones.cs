using System.Collections.Generic;
using System.Threading.Tasks;
using ISA.Core;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ISA.World
{
    /// <summary>
    /// サーバーのゾーン別物理空間。地図を 10km 角のゾーンに分け、物がいるゾーンだけ、別々の物理シーン(PhysicsScene)を作る。
    /// 各ゾーンは自分の中心を原点にするので、200km の地図の端でも float の精度が落ちない。
    /// 物がゾーンの境界を hysteresis 以上越えたら、隣のゾーンへ移す(位置を付け替え、速度は保つ)。
    /// 地面: ゾーンとその周り 1 タイルぶんの地形の当たり判定(TerrainCollider)だけを読む。
    /// 物理は手動で進める(Physics.simulationMode = Script)。
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class ServerZones : MonoBehaviour
    {
        public string mapName = "Hokkaido";
        [Tooltip("境界をこれだけ越えたら、隣のゾーンへ移す(m)")]
        public float hysteresis = 500f;
        [Tooltip("物がいなくなってから、ゾーンを片付けるまでの時間(秒)")]
        public float unloadDelay = 30f;
        [Tooltip("ゾーンの判定の間隔(秒)")]
        public float transferCheckInterval = 0.25f;

        public static ServerZones Instance { get; private set; }
        public MapMeta Meta { get; private set; }
        public IReadOnlyDictionary<GridCoord, Zone> Zones => zones;

        public class Zone
        {
            public GridCoord coord;
            public double3 origin;
            public Scene scene;
            public PhysicsScene physics;
            public readonly List<WorldEntity> entities = new List<WorldEntity>();
            public readonly Dictionary<GridCoord, GameObject> tiles = new Dictionary<GridCoord, GameObject>();
            public readonly Dictionary<GridCoord, Task<float[,]>> loading = new Dictionary<GridCoord, Task<float[,]>>();
            public float emptySince = -1f;
            public bool TerrainReady => loading.Count == 0;
        }

        readonly Dictionary<GridCoord, Zone> zones = new Dictionary<GridCoord, Zone>();
        readonly List<WorldEntity> pending = new List<WorldEntity>();
        readonly List<GridCoord> toRemove = new List<GridCoord>();
        float checkTimer;
        SimulationMode previousMode;

        void Awake()
        {
            Instance = this;
            Meta = MapMeta.Load(mapName);
            if (Meta != null) WorldSpace.Configure(Meta.mapSize);
            previousMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Physics.simulationMode = previousMode;
            foreach (Zone z in zones.Values) if (z.scene.IsValid()) SceneManager.UnloadSceneAsync(z.scene);
            zones.Clear();
        }

        // ---------- 登録 ----------
        /// <summary>物をサーバーの物理空間に入れる(ワールド座標で置く)</summary>
        public void Add(WorldEntity e, double3 world)
        {
            Zone z = GetOrCreate(GridCoord.FromWorld(world, WorldSpace.ZoneSize));
            Place(e, z, world, Vector3.zero, Vector3.zero, false);
        }

        public void Remove(WorldEntity e)
        {
            if (e.zoneIndex < 0) return;
            foreach (Zone z in zones.Values) if (z.entities.Remove(e)) break;
            e.inZone = false;
            e.zoneIndex = -1;
        }

        public Zone ZoneOf(WorldEntity e)
        {
            if (!e.inZone) return null;
            zones.TryGetValue(GridCoord.FromWorld(e.zoneOrigin, WorldSpace.ZoneSize), out Zone z);
            return z;
        }

        /// <summary>ワールド座標の場所の物理空間(レイキャスト用)。無ければ false</summary>
        public bool TryGetPhysics(double3 world, out PhysicsScene physics, out double3 origin)
        {
            if (zones.TryGetValue(GridCoord.FromWorld(world, WorldSpace.ZoneSize), out Zone z))
            {
                physics = z.physics; origin = z.origin; return true;
            }
            physics = default; origin = default; return false;
        }

        public bool Raycast(double3 worldFrom, Vector3 dir, float distance, out RaycastHit hit, out double3 hitWorld, int mask = Physics.DefaultRaycastLayers)
        {
            hitWorld = default;
            if (!TryGetPhysics(worldFrom, out PhysicsScene ps, out double3 o)) { hit = default; return false; }
            bool ok = ps.Raycast((Vector3)(float3)(worldFrom - o), dir, out hit, distance, mask, QueryTriggerInteraction.Ignore);
            if (ok) hitWorld = o + (double3)(float3)hit.point;
            return ok;
        }

        // ---------- ゾーン ----------
        Zone GetOrCreate(GridCoord c)
        {
            if (zones.TryGetValue(c, out Zone z)) return z;
            z = new Zone { coord = c, origin = c.Center(WorldSpace.ZoneSize) * new double3(1, 0, 1) };
            z.scene = SceneManager.CreateScene($"Zone_{c.x:00}_{c.z:00}", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            z.physics = z.scene.GetPhysicsScene();
            zones.Add(c, z);
            RequestTerrain(z);
            return z;
        }

        void RequestTerrain(Zone z)
        {
            if (Meta == null) return;
            int perZone = Mathf.RoundToInt((float)(WorldSpace.ZoneSize / Meta.tileSize));
            int t0x = z.coord.x * perZone - 1, t0z = z.coord.z * perZone - 1;
            for (int tz = t0z; tz <= t0z + perZone + 1; tz++)
                for (int tx = t0x; tx <= t0x + perZone + 1; tx++)
                {
                    if (tx < 0 || tz < 0 || tx >= Meta.tilesPerSide || tz >= Meta.tilesPerSide) continue;
                    var tc = new GridCoord(tx, tz);
                    string path = Meta.NearTilePath(tx, tz);
                    int res = Meta.heightmapResolution;
                    z.loading[tc] = Task.Run(() => MapMeta.ReadR16(path, res));
                }
        }

        void FinishTerrain(Zone z)
        {
            if (z.loading.Count == 0) return;
            toRemove.Clear();
            foreach (var kv in z.loading)
            {
                if (!kv.Value.IsCompleted) continue;
                toRemove.Add(kv.Key);
                if (kv.Value.IsFaulted) { Debug.LogWarning($"[Zones] tile {kv.Key.x},{kv.Key.z}: {kv.Value.Exception?.GetBaseException().Message}"); continue; }
                var td = new TerrainData { heightmapResolution = Meta.heightmapResolution };
                td.size = new Vector3((float)Meta.tileSize, Meta.HeightRange, (float)Meta.tileSize);
                TerrainStamps.Apply(kv.Value.Result, new double2(kv.Key.x * Meta.tileSize - WorldSpace.MapHalf, kv.Key.z * Meta.tileSize - WorldSpace.MapHalf),
                    Meta.tileSize, Meta.heightMin, Meta.HeightRange);
                td.SetHeights(0, 0, kv.Value.Result);
                var go = new GameObject($"Ground_{kv.Key.x:000}_{kv.Key.z:000}");
                go.AddComponent<TerrainCollider>().terrainData = td;
                SceneManager.MoveGameObjectToScene(go, z.scene);
                double3 sw = new double3(kv.Key.x * Meta.tileSize - WorldSpace.MapHalf, Meta.heightMin, kv.Key.z * Meta.tileSize - WorldSpace.MapHalf);
                go.transform.position = (Vector3)(float3)(sw - z.origin);
                z.tiles[kv.Key] = go;
            }
            foreach (GridCoord c in toRemove) z.loading.Remove(c);
        }

        // ---------- 移動 ----------
        void Place(WorldEntity e, Zone z, double3 world, Vector3 velocity, Vector3 angular, bool keepVelocity)
        {
            Zone old = ZoneOf(e);
            old?.entities.Remove(e);
            GameObject root = e.transform.root.gameObject;
            if (root.scene != z.scene) SceneManager.MoveGameObjectToScene(root, z.scene);
            Vector3 local = (Vector3)(float3)(world - z.origin);
            Rigidbody rb = e.GetComponent<Rigidbody>();
            e.transform.position = local;
            if (rb != null)
            {
                rb.position = local;
                if (keepVelocity && !rb.isKinematic) { rb.linearVelocity = velocity; rb.angularVelocity = angular; }
            }
            e.zoneOrigin = z.origin;
            e.inZone = true;
            e.zoneIndex = z.coord.x * 10000 + z.coord.z;
            z.entities.Add(e);
            z.emptySince = -1f;
        }

        void CheckTransfers()
        {
            pending.Clear();
            double half = WorldSpace.ZoneSize * 0.5 + hysteresis;
            foreach (Zone z in zones.Values)
                foreach (WorldEntity e in z.entities)
                {
                    if (e == null) { pending.Add(null); continue; }
                    double3 l = e.WorldPosition - z.origin;
                    if (math.abs(l.x) > half || math.abs(l.z) > half) pending.Add(e);
                }
            foreach (WorldEntity e in pending)
            {
                if (e == null) { foreach (Zone z in zones.Values) z.entities.RemoveAll(x => x == null); continue; }
                double3 w = e.WorldPosition;
                Rigidbody rb = e.GetComponent<Rigidbody>();
                Vector3 v = rb != null ? rb.linearVelocity : Vector3.zero;
                Vector3 av = rb != null ? rb.angularVelocity : Vector3.zero;
                Place(e, GetOrCreate(GridCoord.FromWorld(w, WorldSpace.ZoneSize)), w, v, av, true);
            }
        }

        // ---------- 進める ----------
        void Update()
        {
            checkTimer -= Time.deltaTime;
            if (checkTimer <= 0f) { checkTimer = transferCheckInterval; CheckTransfers(); }

            toRemove.Clear();
            foreach (var kv in zones)
            {
                Zone z = kv.Value;
                FinishTerrain(z);
                if (z.entities.Count > 0) { z.emptySince = -1f; continue; }
                if (z.emptySince < 0f) z.emptySince = Time.time;
                else if (Time.time - z.emptySince > unloadDelay) toRemove.Add(kv.Key);
            }
            foreach (GridCoord c in toRemove)
            {
                Zone z = zones[c];
                foreach (GameObject t in z.tiles.Values)
                    if (t) { var td = t.GetComponent<TerrainCollider>().terrainData; Destroy(t); Destroy(td); }
                SceneManager.UnloadSceneAsync(z.scene);
                zones.Remove(c);
            }
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            Physics.Simulate(dt);   // 既定のシーン(ゾーンに入っていない物)
            foreach (Zone z in zones.Values)
                if (z.entities.Count > 0 && z.TerrainReady) z.physics.Simulate(dt);   // 地面ができるまで止めておく(落ちないように)
        }
    }
}
