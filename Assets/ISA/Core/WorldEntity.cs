using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.Core
{
    public enum EntityCategory : byte { Infantry, GroundVehicle, Aircraft, Munition, Static }

    /// <summary>
    /// ワールド上の物。double のワールド座標を返す。
    /// クライアント: 浮動原点(WorldSpace.Origin)+ transform。サーバー: 所属ゾーンの原点 + transform(ZonePhysics が設定)。
    /// </summary>
    [DisallowMultipleComponent]
    public class WorldEntity : MonoBehaviour
    {
        public EntityCategory category = EntityCategory.Infantry;
        [Tooltip("プレイヤーが操作している(LOD・同期範囲の中心になる)")]
        public bool isPlayer;

        [Tooltip("陣営(0: なし)。同じ番号は味方")] public int faction;
        [Tooltip("撃破された")] public bool destroyed;

        /// <summary>この機械の中で一意の番号(ネットワークでは NetworkObject の番号で上書きする)</summary>
        public int Id { get; private set; }
        static int nextId = 1;
        static readonly Dictionary<int, WorldEntity> byId = new Dictionary<int, WorldEntity>();
        public static WorldEntity Find(int id) => id != 0 && byId.TryGetValue(id, out var e) ? e : null;
        public void SetId(int id)
        {
            if (Id != 0 && byId.TryGetValue(Id, out var me) && me == this) byId.Remove(Id);
            Id = id;
            if (id != 0) byId[id] = this;
        }

        [NonSerialized] public bool inZone;
        [NonSerialized] public double3 zoneOrigin;
        [NonSerialized] public int zoneIndex = -1;

        static readonly List<WorldEntity> all = new List<WorldEntity>();
        static readonly List<WorldEntity> players = new List<WorldEntity>();
        public static IReadOnlyList<WorldEntity> All => all;
        public static IReadOnlyList<WorldEntity> Players => players;

        public double3 WorldPosition
        {
            get
            {
                Vector3 p = transform.position;
                return inZone ? zoneOrigin + new double3(p.x, p.y, p.z) : WorldSpace.ToWorld(p);
            }
        }

        public void SetPlayer(bool value)
        {
            if (isPlayer == value) return;
            isPlayer = value;
            if (!isActiveAndEnabled) return;
            if (value) players.Add(this); else players.Remove(this);
        }

        void OnEnable()
        {
            all.Add(this);
            if (isPlayer) players.Add(this);
            if (Id == 0) SetId(nextId++);
        }

        void OnDisable() { all.Remove(this); players.Remove(this); }
        void OnDestroy() { if (byId.TryGetValue(Id, out var me) && me == this) byId.Remove(Id); }

        /// <summary>プレイヤー(無ければカメラ)までの最短の水平・垂直距離</summary>
        public static double DistanceToNearestPlayer(double3 world)
        {
            double best = double.MaxValue;
            for (int i = 0; i < players.Count; i++)
                best = math.min(best, math.distance(players[i].WorldPosition, world));
            if (players.Count == 0)
            {
                Camera cam = Camera.main;
                if (cam != null) best = math.distance(WorldSpace.ToWorld(cam.transform.position), world);
            }
            return best;
        }
    }
}
