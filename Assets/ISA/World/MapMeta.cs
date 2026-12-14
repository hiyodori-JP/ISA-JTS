using System;
using System.IO;
using UnityEngine;

namespace ISA.World
{
    /// <summary>StreamingAssets/Maps/&lt;name&gt;/meta.json(GIS/tools/build_heightmap.py が書き出す)</summary>
    [Serializable]
    public class MapMeta
    {
        public string name;
        public double mapSize;
        public double tileSize;
        public int tilesPerSide;
        public int heightmapResolution;
        public float heightMin;
        public float heightMax;
        public double farTileSize;
        public int farTilesPerSide;
        public int farResolution;
        public string attribution;

        [NonSerialized] public string folder;

        public static MapMeta Load(string mapName)
        {
            string folder = Path.Combine(Application.streamingAssetsPath, "Maps", mapName);
            string path = Path.Combine(folder, "meta.json");
            if (!File.Exists(path)) { Debug.LogError($"[Map] {path} が無い。GIS/tools/build_heightmap.py で作る"); return null; }
            MapMeta m = JsonUtility.FromJson<MapMeta>(File.ReadAllText(path));
            m.folder = folder;
            return m;
        }

        public string NearTilePath(int tx, int tz) => Path.Combine(folder, "tiles", $"h_{tx:000}_{tz:000}.r16");
        public string FarTilePath(int fx, int fz) => Path.Combine(folder, "far", $"f_{fx:00}_{fz:00}.r16");
        public float HeightRange => heightMax - heightMin;

        /// <summary>uint16 LE(行 0 = 南)を TerrainData.SetHeights 用の [z, x](0〜1)に</summary>
        public static float[,] ReadR16(string path, int res)
        {
            byte[] b = File.ReadAllBytes(path);
            if (b.Length != res * res * 2) throw new IOException($"{path}: size {b.Length} != {res}x{res}x2");
            var h = new float[res, res];
            const float k = 1f / 65535f;
            int i = 0;
            for (int z = 0; z < res; z++)
                for (int x = 0; x < res; x++, i += 2)
                    h[z, x] = (b[i] | (b[i + 1] << 8)) * k;
            return h;
        }
    }
}
