using System.Collections.Generic;
using ISA.Core;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.AI;

namespace ISA.World
{
    /// <summary>
    /// 地形タイルのナビメッシュ。注目点のまわり(地形タイルにそろえた範囲)だけ、実行中にナビメッシュを作る(別スレッド)。
    /// 1 つの NavMeshData を、範囲を動かしながら更新する(中のタイルは、変わった所だけ作り直される)。
    /// 注目点が別のタイルに入った・地形タイルが読み終わった・建物を置いた、ときに更新する。
    /// 原点が動いたら(FloatingOrigin)、ナビメッシュを新しい位置に置き直し、エージェントを Warp して、行き先も付け直す。
    /// </summary>
    [DefaultExecutionOrder(10001)]   // FloatingOrigin(10000)の後
    public class TileNavMesh : MonoBehaviour
    {
        public Transform focus;
        public TerrainStreamer streamer;
        [Tooltip("注目点のタイルのまわり何タイルぶん作るか(1 = 3×3 タイル = 6km 角)")]
        [Range(0, 3)] public int tileRadius = 1;
        public LayerMask includeLayers = ~0;
        [Tooltip("エージェントの種類(0 = Humanoid)")]
        public int agentTypeID = 0;
        [Tooltip("ボクセルの大きさ(m)。広い地形では粗くする")]
        public float voxelSize = 0.4f;
        [Tooltip("ナビメッシュのタイルの一辺(ボクセル数)")]
        public int navTileSize = 256;
        [Tooltip("再チェックの間隔(秒)")]
        public float checkInterval = 1f;

        NavMeshData data;
        NavMeshDataInstance instance;
        AsyncOperation building;
        readonly List<NavMeshBuildSource> sources = new List<NavMeshBuildSource>();
        readonly List<NavMeshBuildMarkup> markups = new List<NavMeshBuildMarkup>();
        GridCoord builtTile = new GridCoord(int.MinValue, int.MinValue);
        int builtTerrainCount = -1;
        bool dirty;
        float timer;
        Vector3 pendingShift;
        bool shiftPending;

        public bool IsBuilding => building != null && !building.isDone;
        public void MarkDirty() => dirty = true;

        void OnEnable()
        {
            data = new NavMeshData(agentTypeID);
            instance = NavMesh.AddNavMeshData(data);
            WorldSpace.OriginShifted += OnOriginShifted;
        }

        void OnDisable()
        {
            WorldSpace.OriginShifted -= OnOriginShifted;
            instance.Remove();
            if (data) Destroy(data);
        }

        void OnOriginShifted(Vector3 d) { pendingShift += d; shiftPending = true; }

        void LateUpdate()
        {
            if (shiftPending) ApplyShift();
            if (focus == null || IsBuilding) return;
            timer -= Time.deltaTime;
            if (timer > 0f) return;
            timer = checkInterval;

            double tileSize = streamer != null && streamer.Meta != null ? streamer.Meta.tileSize : WorldSpace.TileSize;
            GridCoord tile = GridCoord.FromWorld(WorldSpace.ToWorld(focus.position), tileSize);
            int terrains = Terrain.activeTerrains.Length;
            if (!dirty && tile.Equals(builtTile) && terrains == builtTerrainCount) return;
            Build(tile, tileSize);
            builtTile = tile;
            builtTerrainCount = terrains;
            dirty = false;
        }

        /// <summary>今すぐ同期で作る(エディタのキャプチャ・テスト用)</summary>
        public void BuildNow()
        {
            if (focus == null) return;
            double tileSize = streamer != null && streamer.Meta != null ? streamer.Meta.tileSize : WorldSpace.TileSize;
            GridCoord tile = GridCoord.FromWorld(WorldSpace.ToWorld(focus.position), tileSize);
            if (data == null) OnEnable();
            Bounds b = TileBounds(tile, tileSize);
            Collect(b);
            NavMeshBuilder.UpdateNavMeshData(data, Settings(), sources, b);
            builtTile = tile;
        }

        Bounds TileBounds(GridCoord tile, double tileSize)
        {
            double3 c = tile.Center(tileSize);
            float size = (float)(tileSize * (tileRadius * 2 + 1));
            float hMin = streamer != null && streamer.Meta != null ? streamer.Meta.heightMin : -500f;
            float hMax = streamer != null && streamer.Meta != null ? streamer.Meta.heightMax : 3000f;
            Vector3 lc = WorldSpace.ToLocal(new double3(c.x, (hMin + hMax) * 0.5, c.z));
            return new Bounds(lc, new Vector3(size, hMax - hMin + 200f, size));
        }

        NavMeshBuildSettings Settings()
        {
            NavMeshBuildSettings s = NavMesh.GetSettingsByID(agentTypeID);
            s.overrideVoxelSize = true;
            s.voxelSize = voxelSize;
            s.overrideTileSize = true;
            s.tileSize = navTileSize;
            return s;
        }

        void Collect(Bounds b)
        {
            sources.Clear();
            NavMeshBuilder.CollectSources(b, includeLayers, NavMeshCollectGeometry.PhysicsColliders, 0, markups, sources);
            // 動く物(Rigidbody・エージェント)は入れない
            sources.RemoveAll(s => s.component != null && (s.component.GetComponentInParent<Rigidbody>() is Rigidbody rb && !rb.isKinematic
                                                          || s.component.GetComponentInParent<NavMeshAgent>() != null));
        }

        void Build(GridCoord tile, double tileSize)
        {
            Bounds b = TileBounds(tile, tileSize);
            Collect(b);
            building = NavMeshBuilder.UpdateNavMeshDataAsync(data, Settings(), sources, b);
        }

        void ApplyShift()
        {
            Vector3 d = pendingShift;
            pendingShift = Vector3.zero;
            shiftPending = false;
            if (data == null) return;
            // ナビメッシュを置き直す(中身は data の位置からの相対なので、作り直さなくてよい)
            if (IsBuilding) { dirty = true; }
            instance.Remove();
            data.position += d;
            instance = NavMesh.AddNavMeshData(data);

            foreach (NavMeshAgent a in FindObjectsByType<NavMeshAgent>(FindObjectsSortMode.None))
            {
                if (!a.isActiveAndEnabled) continue;
                bool had = a.isOnNavMesh && a.hasPath;
                Vector3 dest = a.destination + d;
                a.Warp(a.transform.position);   // transform は FloatingOrigin がもう動かした
                if (had && a.isOnNavMesh) a.SetDestination(dest);
            }
        }
    }
}
