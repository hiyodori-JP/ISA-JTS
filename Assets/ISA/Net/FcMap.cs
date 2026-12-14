using System.Collections.Generic;
using System.Threading;
using FishNet.Object;
using ISA.Air;
using ISA.Core;
using ISA.World;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ISA.Net
{
    /// <summary>
    /// M で開く地図。地形(段彩・陰影・等高線 100m/500m)と経緯線を最初に一度だけ焼き、
    /// 上に空港・自分・味方を描く。カーソルの緯度経度・標高・自分からの方位距離、距離ツール(折れ線)と角度ツール(3 点)。
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class FcMap : MonoBehaviour
    {
        const int SIZE = 2048;
        const float CONTOUR = 100f, INDEX = 500f;
        const double DECLINATION = -9.0;   // 磁気偏差(西偏 9°)

        public static FcMap Instance { get; private set; }
        public static int EscFrame = -1;
        public static ControlSet General { get; private set; }
        static InputAction mapAction;

        enum Tool { Move, Ruler, Angle }

        Texture2D texture;
        Color32[] pixels;
        float[] heights;
        volatile bool baked;
        Thread worker;
        MapMeta meta;

        bool open;
        Tool tool = Tool.Ruler;
        double2 center;          // 地図の中心(ワールド x, z)
        double scale = 0.004;    // 画面 px / m
        readonly List<double2> ruler = new List<double2>();
        readonly List<double2> angle = new List<double2>();
        Vector2 lastMouse;
        bool dragging;
        Texture2D white;
        GUIStyle small, label, head;

        public static void Ensure()
        {
            if (General != null) return;
            General = new ControlSet("general", "全般", new InputActionMap("General"));
            mapAction = General.Button("map", "地図を開く・閉じる", "<Keyboard>/m");
            Controls.Register(General);
            General.map.Enable();
        }

        void Awake()
        {
            Instance = this;
            Ensure();
            white = Texture2D.whiteTexture;
        }

        void OnDestroy() { if (Instance == this) Instance = null; }

        // ------------------------------------------------------------------ baking

        void Bake()
        {
            if (worker != null) return;
            meta = MapMeta.Load(FindFirstObjectByType<TerrainStreamer>()?.mapName ?? "Hokkaido");
            if (meta == null) return;
            worker = new Thread(Work) { IsBackground = true, Name = "FcMap bake" };
            worker.Start();
        }

        void Work()
        {
            try
            {
                int n = meta.farTilesPerSide, res = meta.farResolution;
                var tiles = new float[n * n][,];
                for (int fz = 0; fz < n; fz++)
                    for (int fx = 0; fx < n; fx++)
                        tiles[fz * n + fx] = MapMeta.ReadR16(meta.FarTilePath(fx, fz), res);
                double px = meta.mapSize / SIZE;
                var h = new float[SIZE * SIZE];
                for (int z = 0; z < SIZE; z++)
                    for (int x = 0; x < SIZE; x++)
                    {
                        double gx = (x + 0.5) * px, gz = (z + 0.5) * px;
                        int fx = math.min((int)(gx / meta.farTileSize), n - 1), fz = math.min((int)(gz / meta.farTileSize), n - 1);
                        double u = (gx - fx * meta.farTileSize) / meta.farTileSize * (res - 1), v = (gz - fz * meta.farTileSize) / meta.farTileSize * (res - 1);
                        float[,] t = tiles[fz * n + fx];
                        int iu = math.min((int)u, res - 2), iv = math.min((int)v, res - 2);
                        float a = (float)(u - iu), b = (float)(v - iv);
                        float k = math.lerp(math.lerp(t[iv, iu], t[iv, iu + 1], a), math.lerp(t[iv + 1, iu], t[iv + 1, iu + 1], a), b);
                        h[z * SIZE + x] = meta.heightMin + k * meta.HeightRange;
                    }
                var c = new Color32[SIZE * SIZE];
                float cell = (float)px;
                for (int z = 0; z < SIZE; z++)
                    for (int x = 0; x < SIZE; x++)
                    {
                        int i = z * SIZE + x;
                        float e = h[i];
                        float hx = h[z * SIZE + math.min(x + 1, SIZE - 1)] - h[z * SIZE + math.max(x - 1, 0)];
                        float hz = h[math.min(z + 1, SIZE - 1) * SIZE + x] - h[math.max(z - 1, 0) * SIZE + x];
                        float3 nrm = math.normalize(new float3(-hx, 2f * cell, -hz));
                        float shade = math.saturate(math.dot(nrm, math.normalize(new float3(-1f, 1.2f, 1f))));
                        Color col;
                        if (e <= 0.5f) col = new Color(0.62f, 0.78f, 0.90f);
                        else
                        {
                            col = Hypso(e) * (0.55f + 0.6f * shade);
                            int here = (int)math.floor(e / CONTOUR);
                            float er = h[z * SIZE + math.min(x + 1, SIZE - 1)], eu = h[math.min(z + 1, SIZE - 1) * SIZE + x];
                            if ((int)math.floor(er / CONTOUR) != here || (int)math.floor(eu / CONTOUR) != here)
                            {
                                float top = math.max(e, math.max(er, eu));
                                bool index = math.abs(math.round(top / INDEX) * INDEX - math.floor(top / CONTOUR) * CONTOUR) < 1f;
                                col = Color.Lerp(col, new Color(0.42f, 0.25f, 0.12f), index ? 0.85f : 0.45f);
                            }
                        }
                        c[i] = col;
                    }
                Graticule(c);
                heights = h;
                pixels = c;
                baked = true;
            }
            catch (System.Exception ex) { Debug.LogError("[Map] " + ex); }
        }

        static Color Hypso(float e)
        {
            Color[] k = { new Color(0.55f, 0.75f, 0.50f), new Color(0.78f, 0.82f, 0.55f), new Color(0.80f, 0.68f, 0.45f), new Color(0.62f, 0.50f, 0.38f), new Color(0.95f, 0.95f, 0.95f) };
            float[] at = { 0f, 300f, 800f, 1500f, 2200f };
            for (int i = 1; i < at.Length; i++) if (e < at[i]) return Color.Lerp(k[i - 1], k[i], (e - at[i - 1]) / (at[i] - at[i - 1]));
            return k[k.Length - 1];
        }

        /// <summary>経緯線(0.25° ごと)を焼く</summary>
        void Graticule(Color32[] c)
        {
            var line = new Color32(40, 60, 110, 255);
            double2 sw = GeoProjection.ToGeo(new double3(-WorldSpace.MapHalf, 0, -WorldSpace.MapHalf));
            double2 ne = GeoProjection.ToGeo(new double3(WorldSpace.MapHalf, 0, WorldSpace.MapHalf));
            double2 nw = GeoProjection.ToGeo(new double3(-WorldSpace.MapHalf, 0, WorldSpace.MapHalf));
            double2 se = GeoProjection.ToGeo(new double3(WorldSpace.MapHalf, 0, -WorldSpace.MapHalf));
            double lat0 = math.floor(math.min(sw.x, se.x) * 4) / 4, lat1 = math.max(nw.x, ne.x);
            double lon0 = math.floor(math.min(sw.y, nw.y) * 4) / 4, lon1 = math.max(se.y, ne.y);
            for (double lat = lat0; lat <= lat1; lat += 0.25)
                for (double lon = lon0; lon <= lon1; lon += 0.0005) Plot(c, lat, lon, line);
            for (double lon = lon0; lon <= lon1; lon += 0.25)
                for (double lat = lat0; lat <= lat1; lat += 0.0005) Plot(c, lat, lon, line);
        }

        void Plot(Color32[] c, double lat, double lon, Color32 col)
        {
            double3 w = GeoProjection.ToWorld(lat, lon, 0, GeoProjection.Lat0, GeoProjection.Lon0);
            int x = (int)((w.x + WorldSpace.MapHalf) / meta.mapSize * SIZE), z = (int)((w.z + WorldSpace.MapHalf) / meta.mapSize * SIZE);
            if (x < 0 || z < 0 || x >= SIZE || z >= SIZE) return;
            c[z * SIZE + x] = col;
        }

        float HeightAt(double2 w)
        {
            if (heights == null) return 0f;
            int x = (int)((w.x + WorldSpace.MapHalf) / meta.mapSize * SIZE), z = (int)((w.y + WorldSpace.MapHalf) / meta.mapSize * SIZE);
            if (x < 0 || z < 0 || x >= SIZE || z >= SIZE) return 0f;
            return heights[z * SIZE + x];
        }

        // ------------------------------------------------------------------ input

        void Update()
        {
            Ensure();
            bool toggle = mapAction.WasPressedThisFrame() && !Controls.MenuOpen && !Controls.Rebinding;
            var kb = Keyboard.current;
            if (open && kb != null && kb.escapeKey.wasPressedThisFrame) { toggle = true; EscFrame = Time.frameCount; }
            if (toggle) SetOpen(!open);
            if (open && Controls.MenuOpen) SetOpen(false);
            if (!open) return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (baked && texture == null)
            {
                texture = new Texture2D(SIZE, SIZE, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
                texture.SetPixels32(pixels);
                texture.Apply(true, true);
                pixels = null;
            }
            Mouse();
        }

        public void SetOpen(bool on)
        {
            if (open == on) return;
            open = on;
            Controls.MapOpen = on;
            if (on)
            {
                Bake();
                double2 me = Me(out _);
                if (scale <= 0.0041) center = me;
            }
        }

        double2 Me(out float heading)
        {
            Camera cam = Camera.main;
            heading = 0f;
            if (cam == null) return center;
            Vector3 f = cam.transform.forward;
            heading = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            double3 w = WorldSpace.ToWorld(cam.transform.position);
            return new double2(w.x, w.z);
        }

        Rect View => new Rect(0, 0, UnityEngine.Screen.width - 320, UnityEngine.Screen.height);

        Vector2 ToScreen(double2 w)
        {
            Rect v = View;
            return new Vector2((float)(v.center.x + (w.x - center.x) * scale), (float)(v.center.y - (w.y - center.y) * scale));
        }

        double2 ToWorld(Vector2 s)
        {
            Rect v = View;
            return new double2(center.x + (s.x - v.center.x) / scale, center.y - (s.y - v.center.y) / scale);
        }

        void Mouse()
        {
            var m = UnityEngine.InputSystem.Mouse.current;
            if (m == null) return;
            Vector2 p = m.position.ReadValue();
            p.y = UnityEngine.Screen.height - p.y;   // GUI 座標
            bool inside = View.Contains(p);
            float wheel = m.scroll.ReadValue().y;
            if (inside && Mathf.Abs(wheel) > 0.01f)
            {
                double2 before = ToWorld(p);
                scale = math.clamp(scale * (wheel > 0 ? 1.25 : 0.8), 0.002, 0.5);
                double2 after = ToWorld(p);
                center += before - after;
            }
            bool pan = m.rightButton.isPressed || m.middleButton.isPressed || tool == Tool.Move && m.leftButton.isPressed;
            if (pan && dragging)
            {
                Vector2 d = p - lastMouse;
                center += new double2(-d.x / scale, d.y / scale);
            }
            dragging = pan && inside;
            lastMouse = p;

            if (!inside) return;
            if (m.leftButton.wasPressedThisFrame)
            {
                double2 w = ToWorld(p);
                if (tool == Tool.Ruler) ruler.Add(w);
                else if (tool == Tool.Angle) { if (angle.Count >= 3) angle.Clear(); angle.Add(w); }
            }
            if (Keyboard.current != null && Keyboard.current.backspaceKey.wasPressedThisFrame)
            {
                if (tool == Tool.Ruler && ruler.Count > 0) ruler.RemoveAt(ruler.Count - 1);
                if (tool == Tool.Angle && angle.Count > 0) angle.RemoveAt(angle.Count - 1);
            }
        }

        // ------------------------------------------------------------------ drawing

        void OnGUI()
        {
            if (!open) return;
            if (small == null)
            {
                small = new GUIStyle(GUI.skin.label) { fontSize = 12 };
                small.normal.textColor = new Color(0.05f, 0.1f, 0.3f);
                label = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
                head = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
            }
            Rect v = View;
            GUI.color = new Color(0.62f, 0.78f, 0.90f);
            GUI.DrawTexture(v, white);
            GUI.color = Color.white;
            GUI.BeginGroup(v);
            if (texture != null)
            {
                Vector2 a = ToScreen(new double2(-WorldSpace.MapHalf, WorldSpace.MapHalf)), b = ToScreen(new double2(WorldSpace.MapHalf, -WorldSpace.MapHalf));
                GUI.DrawTexture(new Rect(a.x, a.y, b.x - a.x, b.y - a.y), texture);
            }
            else GUI.Label(new Rect(20, 20, 400, 30), "地図を作っています…", head);
            Labels();
            Airfields();
            Units();
            Tools();
            GUI.EndGroup();
            Panel();
        }

        void Line(Vector2 a, Vector2 b, Color col, float width = 2f)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 0.5f) return;
            Matrix4x4 keep = GUI.matrix;
            GUI.color = col;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, len, width), white);
            GUI.matrix = keep;
            GUI.color = Color.white;
        }

        void Dot(Vector2 p, Color col, float size)
        {
            GUI.color = col;
            GUI.DrawTexture(new Rect(p.x - size * 0.5f, p.y - size * 0.5f, size, size), white);
            GUI.color = Color.white;
        }

        void Text(Vector2 p, string s, Color col, int size = 13)
        {
            var st = new GUIStyle(small) { fontSize = size, fontStyle = FontStyle.Bold };
            st.normal.textColor = Color.black;
            GUI.Label(new Rect(p.x + 1, p.y + 1, 300, 24), s, st);
            st.normal.textColor = col;
            GUI.Label(new Rect(p.x, p.y, 300, 24), s, st);
        }

        /// <summary>経緯線の数字(左と下の端)</summary>
        void Labels()
        {
            Rect v = View;
            double2 mid = GeoProjection.ToGeo(new double3(center.x, 0, center.y));
            for (double lat = math.floor(mid.x) - 2; lat <= mid.x + 2; lat += 0.25)
            {
                double3 w = GeoProjection.ToWorld(lat, mid.y, 0, GeoProjection.Lat0, GeoProjection.Lon0);
                Vector2 s = ToScreen(new double2(w.x, w.z));
                if (s.y > 0 && s.y < v.height) GUI.Label(new Rect(4, s.y - 16, 120, 18), Dms(lat, "N", "S"), small);
            }
            for (double lon = math.floor(mid.y) - 3; lon <= mid.y + 3; lon += 0.25)
            {
                double3 w = GeoProjection.ToWorld(mid.x, lon, 0, GeoProjection.Lat0, GeoProjection.Lon0);
                Vector2 s = ToScreen(new double2(w.x, w.z));
                if (s.x > 0 && s.x < v.width) GUI.Label(new Rect(s.x + 3, v.height - 20, 120, 18), Dms(lon, "E", "W"), small);
            }
            // 縮尺
            double meters = Nice(150 / scale);
            float len = (float)(meters * scale);
            Vector2 o = new Vector2(20, v.height - 50);
            Line(o, o + new Vector2(len, 0), Color.black, 3);
            GUI.Label(new Rect(o.x, o.y - 22, 200, 20), meters >= 1000 ? $"{meters / 1000:0.#} km" : $"{meters:0} m", small);
        }

        static double Nice(double x)
        {
            double p = math.pow(10, math.floor(math.log10(x)));
            double f = x / p;
            return (f < 2 ? 1 : f < 5 ? 2 : 5) * p;
        }

        byte MyTeam()
        {
            var me = NetGame.Instance != null ? NetGame.Instance.Me : null;
            return me.HasValue ? me.Value.team : (byte)0;
        }

        void Airfields()
        {
            foreach (Airfield a in Airfield.All)
            {
                if (a == null) continue;
                double2 c = new double2(a.Center.x, a.Center.z);
                Vector3 h = a.Along * (a.length * 0.5f);
                Vector2 p = ToScreen(c - new double2(h.x, h.z)), q = ToScreen(c + new double2(h.x, h.z));
                Color col = new Color(1f, 0.85f, 0.2f);
                Line(p, q, Color.black, 6);
                Line(p, q, col, 3);
                Text((p + q) * 0.5f + new Vector2(8, -8), $"{a.icao} {a.displayName}", col);
            }
        }

        void Units()
        {
            byte team = MyTeam();
            var game = NetGame.Instance;
            if (game != null && team != 0)
            {
                foreach (AircraftController a in AircraftController.All)
                {
                    var nob = a.GetComponent<NetworkObject>();
                    if (nob == null || nob.IsOwner) continue;
                    int i = game.Find(nob.OwnerId);
                    if (i < 0 || game.Players[i].team != team) continue;
                    double3 w = WorldSpace.ToWorld(a.transform.position);
                    Vector2 s = ToScreen(new double2(w.x, w.z));
                    Arrow(s, a.transform.eulerAngles.y, new Color(0.3f, 0.6f, 1f), 10);
                    Text(s + new Vector2(8, 2), game.Players[i].name, new Color(0.6f, 0.8f, 1f), 12);
                }
            }
            double2 me = Me(out float heading);
            Vector2 at = ToScreen(me);
            Arrow(at, heading, Color.yellow, 14);
        }

        void Arrow(Vector2 at, float heading, Color col, float size)
        {
            float r = heading * Mathf.Deg2Rad;
            Vector2 f = new Vector2(Mathf.Sin(r), -Mathf.Cos(r)), s = new Vector2(-f.y, f.x);
            Vector2 tip = at + f * size, l = at - f * size * 0.6f + s * size * 0.6f, rr = at - f * size * 0.6f - s * size * 0.6f;
            Line(tip, l, Color.black, 4); Line(tip, rr, Color.black, 4); Line(l, rr, Color.black, 4);
            Line(tip, l, col, 2); Line(tip, rr, col, 2); Line(l, rr, col, 2);
            Dot(at, col, 4);
        }

        void Tools()
        {
            Color rc = new Color(1f, 0.2f, 0.8f);
            for (int i = 0; i < ruler.Count; i++)
            {
                Vector2 s = ToScreen(ruler[i]);
                Dot(s, rc, 7);
                if (i == 0) continue;
                Vector2 p = ToScreen(ruler[i - 1]);
                Line(p, s, Color.black, 4);
                Line(p, s, rc, 2);
                double d = math.distance(ruler[i - 1], ruler[i]);
                Text((p + s) * 0.5f + new Vector2(6, 0), $"{Km(d)} {Bearing(ruler[i - 1], ruler[i]):000}°", rc, 12);
            }
            Color ac = new Color(0.1f, 0.9f, 0.9f);
            for (int i = 0; i < angle.Count; i++)
            {
                Vector2 s = ToScreen(angle[i]);
                Dot(s, ac, 7);
                if (i > 0) { Vector2 v0 = ToScreen(angle[0]); Line(v0, s, Color.black, 4); Line(v0, s, ac, 2); }
            }
            if (angle.Count == 3) Text(ToScreen(angle[0]) + new Vector2(8, 8), $"{AngleDeg():0.0}°", ac, 15);
        }

        double AngleDeg()
        {
            double a = Bearing(angle[0], angle[1]), b = Bearing(angle[0], angle[2]);
            double d = math.abs(a - b) % 360;
            return d > 180 ? 360 - d : d;
        }

        static double Bearing(double2 from, double2 to)
        {
            double b = math.degrees(math.atan2(to.x - from.x, to.y - from.y));
            return (b + 360) % 360;
        }

        static string Km(double m) => m >= 1000 ? $"{m / 1000:0.00} km ({m / 1852:0.0} NM)" : $"{m:0} m";
        static double Mag(double trueDeg) => ((trueDeg - DECLINATION) % 360 + 360) % 360;

        static string Dms(double deg, string pos, string neg)
        {
            string h = deg >= 0 ? pos : neg;
            deg = math.abs(deg);
            int d = (int)deg;
            double mins = (deg - d) * 60;
            int m = (int)mins;
            double s = (mins - m) * 60;
            return $"{h}{d}°{m:00}'{s:00.0}\"";
        }

        void Panel()
        {
            Rect r = new Rect(UnityEngine.Screen.width - 320, 0, 320, UnityEngine.Screen.height);
            GUI.color = new Color(0f, 0f, 0f, 0.85f);
            GUI.DrawTexture(r, white);
            GUI.color = Color.white;
            GUILayout.BeginArea(new Rect(r.x + 12, 12, r.width - 24, r.height - 24));
            GUILayout.Label("地図", head);
            int t = GUILayout.Toolbar((int)tool, new[] { "移動", "距離", "角度" }, GUILayout.Height(32));
            tool = (Tool)t;
            GUILayout.Label("左クリック: 点を置く / 右ドラッグ: 移動 / ホイール: 拡大 / Backspace: 1 つ戻す / M・Esc: 閉じる", label);
            GUILayout.Space(8);

            var m = UnityEngine.InputSystem.Mouse.current;
            if (m != null)
            {
                Vector2 p = m.position.ReadValue();
                p.y = UnityEngine.Screen.height - p.y;
                if (View.Contains(p))
                {
                    double2 w = ToWorld(p);
                    double2 g = GeoProjection.ToGeo(new double3(w.x, 0, w.y));
                    GUILayout.Label("カーソル", head);
                    GUILayout.Label($"{Dms(g.x, "N", "S")}  {Dms(g.y, "E", "W")}", label);
                    GUILayout.Label($"{g.x:0.00000}, {g.y:0.00000}", label);
                    float e = HeightAt(w);
                    GUILayout.Label($"標高 {e:0} m ({e * 3.28084f:0} ft)", label);
                    GUILayout.Label($"X {w.x / 1000:0.00} km  Y {w.y / 1000:0.00} km", label);
                    double2 me = Me(out _);
                    double b = Bearing(me, w);
                    GUILayout.Label($"自分から {b:000}°真 / {Mag(b):000}°磁  {Km(math.distance(me, w))}", label);
                    GUILayout.Space(8);
                }
            }
            if (ruler.Count > 1)
            {
                double total = 0;
                for (int i = 1; i < ruler.Count; i++) total += math.distance(ruler[i - 1], ruler[i]);
                double b = Bearing(ruler[ruler.Count - 2], ruler[ruler.Count - 1]);
                GUILayout.Label("距離", head);
                GUILayout.Label($"合計 {Km(total)}({ruler.Count - 1} 区間)", label);
                GUILayout.Label($"最後の区間 {b:000}°真 / {Mag(b):000}°磁(逆 {(b + 180) % 360:000}°)", label);
            }
            if (angle.Count == 3)
            {
                GUILayout.Label("角度", head);
                GUILayout.Label($"{AngleDeg():0.0}°(頂点 = 最初の点)", label);
            }
            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("消す", GUILayout.Height(30))) { ruler.Clear(); angle.Clear(); }
            if (GUILayout.Button("自分へ", GUILayout.Height(30))) center = Me(out _);
            if (GUILayout.Button("閉じる", GUILayout.Height(30))) SetOpen(false);
            GUILayout.EndHorizontal();
            GUILayout.Label($"等高線 {CONTOUR:0} m(太線 {INDEX:0} m)/ 磁気偏差 9°W", small);
            GUILayout.EndArea();
        }

        /// <summary>バッチ確認用: 地図を焼いて PNG に書く</summary>
        public bool BakeNow(string png)
        {
            Bake();
            if (worker == null) return false;
            worker.Join();
            if (!baked || pixels == null) return false;
            var tex = new Texture2D(SIZE, SIZE, TextureFormat.RGBA32, false);
            tex.SetPixels32(pixels);
            tex.Apply();
            System.IO.File.WriteAllBytes(png, tex.EncodeToPNG());
            return true;
        }
    }
}
