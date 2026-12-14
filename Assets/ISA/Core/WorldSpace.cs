using System;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.Core
{
    /// <summary>
    /// 地図全体の座標系。ワールド座標は double(m)、原点は地図の中心、+X 東・+Y 上・+Z 北。
    /// Unity の Transform 座標(float)は「ワールド座標 − 現在の原点」。原点は FloatingOrigin が動かす。
    /// </summary>
    public static class WorldSpace
    {
        /// <summary>地図の一辺(m)。マップごとに Configure で決める(仮の初期値 200km)</summary>
        public static double MapSize { get; private set; } = 200_000.0;
        public static double MapHalf => MapSize * 0.5;

        /// <summary>マップを読み込むときに呼ぶ。一辺はゾーンの倍数に切り上げる</summary>
        public static void Configure(double mapSize)
        {
            MapSize = math.max(1.0, math.ceil(mapSize / ZoneSize)) * ZoneSize;
        }
        /// <summary>サーバー物理・同期範囲の区画の一辺(m)</summary>
        public const double ZoneSize = 10_000.0;
        /// <summary>地形タイルの一辺(m)</summary>
        public const double TileSize = 2_000.0;

        public static int ZonesPerSide => (int)(MapSize / ZoneSize);
        public static int TilesPerSide => (int)(MapSize / TileSize);

        /// <summary>今の Unity 座標の原点が、ワールド座標でどこか</summary>
        public static double3 Origin { get; private set; }

        /// <summary>原点が動いた。引数は Unity 座標で足す量(= 旧原点 − 新原点)</summary>
        public static event Action<Vector3> OriginShifted;

        public static Vector3 ToLocal(double3 world) => (float3)(world - Origin);
        public static double3 ToWorld(Vector3 local) => Origin + (double3)(float3)local;

        public static bool InsideMap(double3 world) =>
            math.abs(world.x) <= MapHalf && math.abs(world.z) <= MapHalf;

        /// <summary>原点を動かす(FloatingOrigin 専用)。シーンの物を動かす処理は呼び出し側が行う</summary>
        internal static Vector3 SetOrigin(double3 newOrigin)
        {
            Vector3 delta = (float3)(Origin - newOrigin);
            Origin = newOrigin;
            OriginShifted?.Invoke(delta);
            return delta;
        }

        /// <summary>テスト・シーン切り替え用</summary>
        public static void ResetOrigin() => Origin = double3.zero;
    }

    /// <summary>区画(ゾーン)・タイルの番号。左下(南西)が 0</summary>
    [Serializable]
    public struct GridCoord : IEquatable<GridCoord>
    {
        public int x, z;
        public GridCoord(int x, int z) { this.x = x; this.z = z; }

        public static GridCoord FromWorld(double3 world, double cellSize) => new GridCoord(
            (int)math.floor((world.x + WorldSpace.MapHalf) / cellSize),
            (int)math.floor((world.z + WorldSpace.MapHalf) / cellSize));

        /// <summary>このマスの中心のワールド座標(高さ 0)</summary>
        public double3 Center(double cellSize) => new double3(
            (x + 0.5) * cellSize - WorldSpace.MapHalf, 0,
            (z + 0.5) * cellSize - WorldSpace.MapHalf);

        public int ChebyshevDistance(GridCoord o) => math.max(math.abs(x - o.x), math.abs(z - o.z));

        public bool Equals(GridCoord o) => x == o.x && z == o.z;
        public override bool Equals(object obj) => obj is GridCoord o && Equals(o);
        public override int GetHashCode() => (x * 73856093) ^ (z * 19349663);
        public override string ToString() => $"({x},{z})";
        public static bool operator ==(GridCoord a, GridCoord b) => a.Equals(b);
        public static bool operator !=(GridCoord a, GridCoord b) => !a.Equals(b);
    }
}
