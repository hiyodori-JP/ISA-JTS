using System.Collections.Generic;
using ISA.Core;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.World
{
    /// <summary>
    /// 実在の飛行場(既定: とかち帯広空港 RJCB、滑走路 17/35、2500m × 45m)。
    /// 緯度経度から地図上の位置を出し、地形を平らにして(TerrainStamps)、滑走路・誘導路・エプロンを置く。
    /// 標高は DEM の中心線の中央値。向きは真方位(磁方位 + 偏差)。
    /// </summary>
    [DefaultExecutionOrder(-300)]
    public class Airfield : MonoBehaviour
    {
        public string mapName = "Hokkaido";
        public string icao = "RJCB";
        public string displayName = "Tokachi-Obihiro";
        [Tooltip("滑走路の中心")] public double latitude = 42.7328;
        public double longitude = 143.2175;
        [Tooltip("滑走路 35 の真方位(度)")] public float headingTrue = 341f;
        public float length = 2500f;
        public float width = 45f;
        [Tooltip("NaN なら DEM から")] public float elevation = float.NaN;
        [Header("誘導路・エプロン(滑走路の右 = 東側)")]
        public float taxiwayOffset = 180f;
        public float taxiwayWidth = 23f;
        public float apronLength = 420f;
        public float apronWidth = 150f;
        [Header("対戦")]
        [Tooltip("持っている陣営(0 なし、1 青、2 赤)。その陣営の人だけがここから出られる")]
        public int team;
        [Tooltip("エプロンの駐機場所の間隔(m)")]
        public float parkingSpacing = 32f;

        public double3 Center { get; private set; }
        public float Elevation { get; private set; }
        public Vector3 Along { get; private set; }   // 35 の向き(北向き)
        public bool Ready { get; private set; }

        public static readonly List<Airfield> All = new List<Airfield>();

        void Awake()
        {
            MapMeta meta = MapMeta.Load(mapName);
            if (meta == null) return;
            WorldSpace.Configure(meta.mapSize);
            if (All.Count == 0) TerrainStamps.Clear();   // 前のプレイの分
            Center = GeoProjection.ToWorld(latitude, longitude, 0, 43.1, 143.0);
            float h = math.radians(headingTrue);
            Along = new Vector3(math.sin(h), 0, math.cos(h));
            Elevation = float.IsNaN(elevation) ? DemCentreline(meta) : elevation;
            Center = new double3(Center.x, Elevation, Center.z);

            Vector3 right = new Vector3(Along.z, 0, -Along.x);
            AddStamp(Vector3.zero, length * 0.5f + 60f, width * 0.5f + 30f, 120f);
            AddStamp(right * taxiwayOffset, length * 0.5f, taxiwayWidth * 0.5f + 10f, 80f);
            AddStamp(right * (taxiwayOffset + apronWidth * 0.5f + taxiwayWidth), apronLength * 0.5f, apronWidth * 0.5f + 10f, 80f);
            for (int k = -1; k <= 1; k += 2)   // 滑走路と誘導路をつなぐ所
                AddStamp(Along * (k * (length * 0.5f - 60f)) + right * (taxiwayOffset * 0.5f), 15f, taxiwayOffset * 0.5f, 60f, right);
            AddStamp(right * (taxiwayOffset * 0.5f), 15f, taxiwayOffset * 0.5f, 60f, right);

            transform.SetPositionAndRotation(WorldSpace.ToLocal(Center), Quaternion.LookRotation(Along));
            Build();
            All.Add(this);
            Ready = true;
        }

        // シーン読み込み中の Awake で原点が移ると、このルートは移動の対象にならないので置き直す
        void Start() { if (Ready) transform.position = WorldSpace.ToLocal(Center); }

        void OnDestroy() => All.Remove(this);

        void AddStamp(Vector3 offset, float halfLength, float halfWidth, float margin, Vector3? along = null)
        {
            Vector3 a = along ?? Along;
            TerrainStamps.Add(new TerrainStamps.Stamp
            {
                center = new double2(Center.x + offset.x, Center.z + offset.z),
                along = new double2(a.x, a.z),
                halfLength = halfLength, halfWidth = halfWidth, margin = margin,
                height = Elevation - 0.08f,
            });
        }

        /// <summary>滑走路の端(threshold35 = true: 南端で北を向く)。ワールド座標と向き</summary>
        public void Threshold(bool rwy35, out double3 world, out Quaternion rotation)
        {
            Vector3 a = rwy35 ? Along : -Along;
            Vector3 p = -a * (length * 0.5f - 120f);
            world = Center + new double3(p.x, 0, p.z);
            rotation = Quaternion.LookRotation(a);
        }

        /// <summary>エプロンの駐機場所の数</summary>
        public int ParkingCount => Mathf.Max(1, (int)((apronLength - 40f) / parkingSpacing));

        /// <summary>エプロンの駐機場所(機首は誘導路の方を向く)。ワールド座標と向き</summary>
        public void Parking(int index, out double3 world, out Quaternion rotation)
        {
            int n = ParkingCount;
            index = ((index % n) + n) % n;
            float z = -apronLength * 0.5f + 20f + parkingSpacing * (index + 0.5f);
            float x = taxiwayOffset + apronWidth * 0.5f + taxiwayWidth + 15f;
            Quaternion frame = Quaternion.LookRotation(Along);
            Vector3 p = frame * new Vector3(x, 0f, z);
            world = Center + new double3(p.x, 0, p.z);
            rotation = frame * Quaternion.LookRotation(Vector3.left);
        }

        public static Airfield Find(string icao)
        {
            foreach (Airfield a in All) if (a.icao == icao) return a;
            return null;
        }

        float DemCentreline(MapMeta meta)
        {
            var cache = new Dictionary<int2, float[,]>();
            var samples = new List<float>();
            for (int i = 0; i <= 20; i++)
            {
                double t = (i / 20.0 - 0.5) * length;
                double x = Center.x + Along.x * t, z = Center.z + Along.z * t;
                double ex = x + WorldSpace.MapHalf, ez = z + WorldSpace.MapHalf;
                var tc = new int2((int)(ex / meta.tileSize), (int)(ez / meta.tileSize));
                if (!cache.TryGetValue(tc, out float[,] hm))
                {
                    try { hm = MapMeta.ReadR16(meta.NearTilePath(tc.x, tc.y), meta.heightmapResolution); }
                    catch { continue; }
                    cache[tc] = hm;
                }
                int res = meta.heightmapResolution;
                double cell = meta.tileSize / (res - 1);
                int px = math.clamp((int)math.round((ex - tc.x * meta.tileSize) / cell), 0, res - 1);
                int pz = math.clamp((int)math.round((ez - tc.y * meta.tileSize) / cell), 0, res - 1);
                samples.Add(meta.heightMin + hm[pz, px] * meta.HeightRange);
            }
            if (samples.Count == 0) return 150f;
            samples.Sort();
            return samples[samples.Count / 2];
        }

        // ---------- 見た目 ----------
        void Build()
        {
            Material asphalt = Mat(new Color(0.16f, 0.16f, 0.17f), 0.25f);
            Material concrete = Mat(new Color(0.42f, 0.42f, 0.40f), 0.2f);
            Material paint = Mat(new Color(0.92f, 0.92f, 0.90f), 0.3f);
            Vector3 right = Vector3.right;   // ローカル(z = 35 の向き)

            Slab("Runway", Vector3.zero, new Vector3(width, 0.3f, length), asphalt, true);
            Slab("Taxiway", right * taxiwayOffset, new Vector3(taxiwayWidth, 0.3f, length - 120f), asphalt, true);
            Slab("Apron", right * (taxiwayOffset + apronWidth * 0.5f + taxiwayWidth), new Vector3(apronWidth, 0.3f, apronLength), concrete, true);
            for (int k = -1; k <= 1; k++)
            {
                float z = k * (length * 0.5f - 60f);
                Slab($"Link{k}", new Vector3(taxiwayOffset * 0.5f, 0, z), new Vector3(taxiwayOffset, 0.3f, taxiwayWidth), asphalt, true);
            }
            // 中心線の破線(30m・間 20m)
            for (float z = -length * 0.5f + 200f; z < length * 0.5f - 200f; z += 50f)
                Slab("CL", new Vector3(0, 0.005f, z + 15f), new Vector3(0.9f, 0.3f, 30f), paint, false);
            // 縁の線
            for (int s = -1; s <= 1; s += 2)
                Slab("Edge", new Vector3(s * (width * 0.5f - 1f), 0.005f, 0), new Vector3(0.9f, 0.3f, length), paint, false);
            // 進入端の縞(両端に 8 本ずつ)と接地帯
            for (int end = -1; end <= 1; end += 2)
            {
                float zt = end * (length * 0.5f - 30f);
                for (int i = 0; i < 8; i++)
                {
                    float x = (i < 4 ? -1 : 1) * (3f + (i % 4) * 4.5f);
                    Slab("Threshold", new Vector3(x, 0.005f, zt), new Vector3(1.8f, 0.3f, 30f), paint, false);
                }
                float za = end * (length * 0.5f - 400f);
                for (int s = -1; s <= 1; s += 2)
                    Slab("Aim", new Vector3(s * 9f, 0.005f, za), new Vector3(6f, 0.3f, 45f), paint, false);
            }
            // 格納庫(エプロンの奥)
            Material hangar = Mat(new Color(0.55f, 0.58f, 0.6f), 0.4f);
            float hx = taxiwayOffset + apronWidth + taxiwayWidth + 30f;
            for (int i = 0; i < 4; i++)
                Slab("Hangar", new Vector3(hx, 6f, (i - 1.5f) * 70f), new Vector3(40f, 12f, 50f), hangar, true, raise: 0f);
            Slab("Tower", new Vector3(hx, 15f, 210f), new Vector3(8f, 30f, 8f), hangar, true, raise: 0f);
        }

        void Slab(string name, Vector3 local, Vector3 size, Material m, bool collider, float raise = -0.12f)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            if (!collider) DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            // 上の面が滑走路の高さ(raise = 0 なら建物: 下の面が地面)
            float y = raise < 0f ? local.y + raise + 0.12f - size.y * 0.5f + 0.02f : local.y;
            go.transform.localPosition = new Vector3(local.x, y, local.z);
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = m;
        }

        static Material Mat(Color c, float smooth)
        {
            Shader sh = Shader.Find("HDRP/Lit") ?? Shader.Find("Standard");
            var m = new Material(sh);
            m.SetColor("_BaseColor", c);
            m.SetColor("_Color", c);
            m.SetFloat("_Smoothness", smooth);
            return m;
        }
    }
}
