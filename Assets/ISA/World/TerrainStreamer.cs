using System.Collections.Generic;
using System.Threading.Tasks;
using ISA.Core;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.World
{
    /// <summary>
    /// 実地形のストリーミング(クライアント)。
    /// ・遠景: farTileSize ごとの低解像度 Terrain を全部置く(当たり判定なし)
    /// ・近景: 注目点のまわり nearRadius タイルぶんの 2km Terrain を読み込む。近景のある所は遠景に穴を開ける
    /// 座標は WorldSpace(地図の中心が原点)。Terrain はこの GameObject の子なので FloatingOrigin と一緒に動く。
    /// 遠景の穴には HDRP アセットの「Terrain Hole」を有効にしておくこと。
    /// </summary>
    public class TerrainStreamer : MonoBehaviour
    {
        [Tooltip("StreamingAssets/Maps の下のフォルダ名")]
        public string mapName = "Hokkaido";
        [Tooltip("注目点。空なら Camera.main")]
        public Transform focus;
        [Tooltip("近景を読み込む半径(タイル数)。2 なら 5x5 = 10km 四方")]
        [Range(1, 6)] public int nearRadius = 3;
        [Tooltip("読み込み済みの近景を捨てるまでの余裕(タイル数)")]
        [Range(0, 3)] public int unloadMargin = 1;
        [Tooltip("1 フレームに作る近景タイルの最大数")]
        [Range(1, 8)] public int buildsPerFrame = 2;
        public Material terrainMaterial;
        [Tooltip("自動の塗り分けのレイヤー: 草地 / 土 / 岩 / 高山 / 雪 / 砂(TerrainPainter の順)")]
        public TerrainLayer[] terrainLayers;
        public TerrainPainter painter = new TerrainPainter();
        [Tooltip("近景 1 タイル(2km)あたりの塗り分けの解像度")]
        public int nearAlphaResolution = 128;
        [Tooltip("遠景 1 タイル(16km)あたりの塗り分けの解像度")]
        public int farAlphaResolution = 256;
        public float nearPixelError = 4f;
        public float farPixelError = 12f;
        [Tooltip("遠景を少し下げる(m)。穴が使えない環境での重なり対策")]
        public float farSink = 2f;

        public MapMeta Meta { get; private set; }

        class Tile { public Terrain terrain; public Task<float[,]> load; }

        readonly Dictionary<GridCoord, Tile> near = new Dictionary<GridCoord, Tile>();
        readonly Stack<TerrainData> dataPool = new Stack<TerrainData>();
        Terrain[,] far;
        bool[][,] farHoles;
        readonly HashSet<GridCoord> dirtyFar = new HashSet<GridCoord>();
        readonly List<GridCoord> scratch = new List<GridCoord>();
        int nearPerFar;

        void Start() => Init();

        public bool Init()
        {
            if (Meta != null) return true;
            Meta = MapMeta.Load(mapName);
            if (Meta == null) { enabled = false; return false; }
            WorldSpace.Configure(Meta.mapSize);
            nearPerFar = Mathf.RoundToInt((float)(Meta.farTileSize / Meta.tileSize));
            BuildFar();
            return true;
        }

        /// <summary>注目点のまわりの近景を、その場で全部作る(エディタのキャプチャ・スポーン直後用)</summary>
        public void LoadAroundSync(double3 world)
        {
            if (!Init()) return;
            GridCoord center = GridCoord.FromWorld(world, Meta.tileSize);
            for (int dz = -nearRadius; dz <= nearRadius; dz++)
                for (int dx = -nearRadius; dx <= nearRadius; dx++)
                {
                    var c = new GridCoord(center.x + dx, center.z + dz);
                    if (c.x < 0 || c.z < 0 || c.x >= Meta.tilesPerSide || c.z >= Meta.tilesPerSide) continue;
                    if (near.TryGetValue(c, out Tile old) && old.terrain) continue;
                    var heights = MapMeta.ReadR16(Meta.NearTilePath(c.x, c.z), Meta.heightmapResolution);
                    near[c] = new Tile { terrain = BuildNear(c, heights) };
                    MarkFar(c);
                }
            ConnectNeighbors();
            ApplyFarHoles();
        }

        // ---------- 遠景 ----------
        void BuildFar()
        {
            int n = Meta.farTilesPerSide, res = Meta.farResolution;
            far = new Terrain[n, n];
            farHoles = new bool[n * n][,];
            var parent = new GameObject("FarTerrain").transform;
            parent.SetParent(transform, false);
            for (int fz = 0; fz < n; fz++)
                for (int fx = 0; fx < n; fx++)
                {
                    var td = new TerrainData { heightmapResolution = res };
                    td.size = new Vector3((float)Meta.farTileSize, Meta.HeightRange, (float)Meta.farTileSize);
                    float[,] fh = MapMeta.ReadR16(Meta.FarTilePath(fx, fz), res);
                    td.SetHeights(0, 0, fh);
                    Paint(td, fh, (float)Meta.farTileSize, fx * Meta.farTileSize, fz * Meta.farTileSize, farAlphaResolution);
                    var holes = new bool[res - 1, res - 1];
                    for (int z = 0; z < res - 1; z++) for (int x = 0; x < res - 1; x++) holes[z, x] = true;
                    farHoles[fz * n + fx] = holes;
                    Terrain t = CreateTerrain(td, $"Far_{fx:00}_{fz:00}", parent, farPixelError, collider: false);
                    t.transform.position = Corner(fx * Meta.farTileSize, fz * Meta.farTileSize) + Vector3.down * farSink;
                    t.drawTreesAndFoliage = false;
                    t.castShadows = false;
                    far[fx, fz] = t;
                }
        }

        void ApplyFarHoles()
        {
            if (dirtyFar.Count == 0) return;
            int cellsPerNear = (Meta.farResolution - 1) / nearPerFar;
            foreach (GridCoord f in dirtyFar)
            {
                bool[,] holes = farHoles[f.z * Meta.farTilesPerSide + f.x];
                for (int nz = 0; nz < nearPerFar; nz++)
                    for (int nx = 0; nx < nearPerFar; nx++)
                    {
                        var c = new GridCoord(f.x * nearPerFar + nx, f.z * nearPerFar + nz);
                        bool surface = !(near.TryGetValue(c, out Tile t) && t.terrain);
                        for (int z = 0; z < cellsPerNear; z++)
                            for (int x = 0; x < cellsPerNear; x++)
                                holes[nz * cellsPerNear + z, nx * cellsPerNear + x] = surface;
                    }
                far[f.x, f.z].terrainData.SetHoles(0, 0, holes);
            }
            dirtyFar.Clear();
        }

        // ---------- 近景 ----------
        void Update()
        {
            if (Meta == null) return;
            Transform f = focus ? focus : (Camera.main ? Camera.main.transform : null);
            if (!f) return;
            GridCoord center = GridCoord.FromWorld(WorldSpace.ToWorld(f.position), Meta.tileSize);

            // 捨てる
            scratch.Clear();
            foreach (var kv in near)
                if (kv.Key.ChebyshevDistance(center) > nearRadius + unloadMargin) scratch.Add(kv.Key);
            foreach (GridCoord c in scratch) Unload(c);

            // 読み込みを始める(近い順)
            for (int r = 0; r <= nearRadius; r++)
                for (int dz = -r; dz <= r; dz++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (math.max(math.abs(dx), math.abs(dz)) != r) continue;
                        var c = new GridCoord(center.x + dx, center.z + dz);
                        if (c.x < 0 || c.z < 0 || c.x >= Meta.tilesPerSide || c.z >= Meta.tilesPerSide) continue;
                        if (near.ContainsKey(c)) continue;
                        string path = Meta.NearTilePath(c.x, c.z);
                        int res = Meta.heightmapResolution;
                        near[c] = new Tile { load = Task.Run(() => MapMeta.ReadR16(path, res)) };
                    }

            // 読み終わった物から Terrain を作る
            int built = 0;
            foreach (var kv in near)
            {
                if (built >= buildsPerFrame) break;
                Tile t = kv.Value;
                if (t.terrain || t.load == null || !t.load.IsCompleted) continue;
                if (t.load.IsFaulted) { Debug.LogError(t.load.Exception); t.load = null; continue; }
                t.terrain = BuildNear(kv.Key, t.load.Result);
                t.load = null;
                MarkFar(kv.Key);
                built++;
            }
            if (built > 0) ConnectNeighbors();
            ApplyFarHoles();
        }

        Terrain BuildNear(GridCoord c, float[,] heights)
        {
            TerrainData td = dataPool.Count > 0 ? dataPool.Pop() : new TerrainData();
            td.heightmapResolution = Meta.heightmapResolution;
            td.size = new Vector3((float)Meta.tileSize, Meta.HeightRange, (float)Meta.tileSize);
            TerrainStamps.Apply(heights, new double2(c.x * Meta.tileSize - WorldSpace.MapHalf, c.z * Meta.tileSize - WorldSpace.MapHalf),
                Meta.tileSize, Meta.heightMin, Meta.HeightRange);
            td.SetHeights(0, 0, heights);
            Paint(td, heights, (float)Meta.tileSize, c.x * Meta.tileSize, c.z * Meta.tileSize, nearAlphaResolution);
            Terrain t = CreateTerrain(td, $"Tile_{c.x:000}_{c.z:000}", transform, nearPixelError, collider: true);
            t.transform.position = Corner(c.x * Meta.tileSize, c.z * Meta.tileSize);
            return t;
        }

        void Unload(GridCoord c)
        {
            Tile t = near[c];
            near.Remove(c);
            if (t.terrain)
            {
                dataPool.Push(t.terrain.terrainData);
                Destroy(t.terrain.gameObject);
                MarkFar(c);
            }
        }

        void MarkFar(GridCoord c) => dirtyFar.Add(new GridCoord(c.x / nearPerFar, c.z / nearPerFar));

        void ConnectNeighbors()
        {
            foreach (var kv in near)
            {
                if (!kv.Value.terrain) continue;
                GridCoord c = kv.Key;
                kv.Value.terrain.SetNeighbors(Get(c.x - 1, c.z), Get(c.x, c.z + 1), Get(c.x + 1, c.z), Get(c.x, c.z - 1));
            }
        }

        Terrain Get(int x, int z) => near.TryGetValue(new GridCoord(x, z), out Tile t) ? t.terrain : null;

        // ---------- 共通 ----------
        /// <summary>自動の塗り分け(レイヤーが TerrainPainter.LayerCount 枚あるときだけ)</summary>
        void Paint(TerrainData td, float[,] heights, float size, double sx, double sz, int alphaRes)
        {
            if (painter == null || terrainLayers == null || terrainLayers.Length < TerrainPainter.LayerCount) return;
            td.terrainLayers = terrainLayers;
            td.alphamapResolution = alphaRes;
            td.SetAlphamaps(0, 0, painter.Compute(heights, size, Meta.heightMin, Meta.HeightRange,
                sx - WorldSpace.MapHalf, sz - WorldSpace.MapHalf, td.alphamapResolution));
        }

        /// <summary>地図の南西の角から (ex, ez) m の所の、Unity 座標(高さは heightMin)</summary>
        Vector3 Corner(double ex, double ez) =>
            WorldSpace.ToLocal(new double3(ex - WorldSpace.MapHalf, Meta.heightMin, ez - WorldSpace.MapHalf));

        Terrain CreateTerrain(TerrainData td, string name, Transform parent, float pixelError, bool collider)
        {
            if (terrainLayers != null && terrainLayers.Length > 0) td.terrainLayers = terrainLayers;
            GameObject go = Terrain.CreateTerrainGameObject(td);   // 既定のマテリアルも付く
            if (!collider)
            {
                var col = go.GetComponent<TerrainCollider>();
                if (col) { if (Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
            }
            go.name = name;
            go.transform.SetParent(parent, true);
            Terrain t = go.GetComponent<Terrain>();
            t.allowAutoConnect = false;
            t.drawInstanced = true;
            t.heightmapPixelError = pixelError;
            t.basemapDistance = 3000f;
            if (terrainMaterial) t.materialTemplate = terrainMaterial;
            return t;
        }

        /// <summary>ワールド座標の地面の高さ(読み込み済みの近景のみ。無ければ NaN)</summary>
        public float SampleHeight(double3 world)
        {
            if (Meta == null) return float.NaN;
            GridCoord c = GridCoord.FromWorld(world, Meta.tileSize);
            Terrain t = Get(c.x, c.z);
            if (!t) return float.NaN;
            Vector3 local = WorldSpace.ToLocal(world);
            return t.SampleHeight(local) + t.transform.position.y + (float)WorldSpace.Origin.y;
        }
    }
}
