// FlightGear の高度計(FGData Aircraft/Instruments-3d/altimeter, GPL-2.0-or-later)を F-16 の計器盤に置いて動かす。
// 動きは f16 Models/Cockpit/Instruments/altimeter.xml のとおり。
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    public class FcAltimeter
    {
        const string MODEL = "FG/Altimeter/altimeter";
        const float INHG = 29.92f;
        readonly GameObject root;
        readonly Transform needle;
        readonly Vector3 needlePlace;   // 根元の座標での針の位置(回すのは根元の原点まわり)
        readonly Vector3 needleOffset;  // 針の親の位置
        readonly Quaternion needleTurn;
        readonly List<(Mesh mesh, Vector2[] uv, int kind)> drums = new List<(Mesh, Vector2[], int)>();
        readonly GameObject negative, below1000, below10000;
        float seen = float.NaN;
        bool seenPower;

        public bool IsValid => root != null;

        /// <summary>計器盤の画面(screens)の中で、絵の (x, y, side) のマスに描かれた丸の上に置く</summary>
        public FcAltimeter(GameObject screens, Vector3 eye, Rect cell)
        {
            var prefab = Resources.Load<GameObject>(MODEL);
            if (prefab == null || !Place(screens, eye, cell, out Vector3 centre, out Vector3 normal, out float radius, out Vector3 up)) return;
            root = Object.Instantiate(prefab);
            root.name = "FcAltimeter";
            Transform face = Find(root.transform, "face");
            Bounds faceBounds = Local(root.transform, face);
            float scale = radius / Mathf.Max(0.001f, Mathf.Max(faceBounds.extents.x, faceBounds.extents.y));
            Quaternion turn = Quaternion.LookRotation(-normal, up);
            // 文字盤の奥の数字ドラムと地(bkg)まで、計器盤の丸より手前に出す
            Bounds back = Local(root.transform, Find(root.transform, "bkg"));
            float depth = Mathf.Max(0f, back.max.z - faceBounds.min.z) * scale + 0.0005f;
            Vector3 front = new Vector3(faceBounds.center.x, faceBounds.center.y, faceBounds.min.z) * scale;
            root.transform.SetPositionAndRotation(centre - turn * front + normal * depth, turn);
            root.transform.localScale = Vector3.one * scale;
            root.transform.SetParent(screens.transform, true);

            needle = Find(root.transform, "needle");
            if (needle != null)
            {
                needleOffset = needle.parent == root.transform ? Vector3.zero : RootPosition(root.transform, needle.parent);
                needlePlace = needleOffset + needle.localPosition;
                needleTurn = needle.localRotation;
            }
            for (int k = 1; k <= 3; k++) Drum(root.transform, "drum-" + k, k);
            for (int k = 1; k <= 4; k++) Drum(root.transform, "drum-inhg-" + k, 10 + k);
            negative = Find(root.transform, "negativ-flag")?.gameObject;
            below1000 = Find(root.transform, "below-1000-flag")?.gameObject;
            below10000 = Find(root.transform, "below-10000-flag")?.gameObject;
        }

        void Drum(Transform top, string name, int kind)
        {
            var filter = Find(top, name)?.GetComponent<MeshFilter>();
            if (filter == null) return;
            Mesh mesh = Object.Instantiate(filter.sharedMesh);
            filter.sharedMesh = mesh;
            drums.Add((mesh, mesh.uv, kind));
        }

        public void Pose(float feet, bool power)
        {
            if (root == null || power == seenPower && Mathf.Abs(feet - seen) < 0.5f) return;
            seen = feet;
            seenPower = power;
            if (needle != null)
            {
                Quaternion q = Quaternion.AngleAxis(power ? feet * 0.36f : 0f, Vector3.forward);
                needle.localPosition = q * needlePlace - needleOffset;
                needle.localRotation = q * needleTurn;
            }
            foreach (var (mesh, uv, kind) in drums)
            {
                float shift = 0f;
                if (power)
                    switch (kind)
                    {
                        case 1: shift = (Step(feet, 100f, 10f) - 100f) * 0.001f; break;
                        case 2: shift = (Step(feet, 1000f, 25f) - 1000f) * 0.0001f; break;
                        case 3: shift = (Step(feet, 10000f, 25f) - 10000f) * 0.00001f; break;
                        case 11: shift = (INHG - 0.01f) * 10f; break;
                        case 12: shift = (Step(INHG, 0.1f, 0.01f) - 0.1f) * 1f; break;
                        case 13: shift = (Step(INHG, 1f, 0.01f) - 1f) * 0.1f; break;
                        case 14: shift = (Step(INHG, 10f, 0.01f) - 10f) * 0.01f; break;
                    }
                shift -= Mathf.Floor(shift);
                var moved = new Vector2[uv.Length];
                for (int i = 0; i < uv.Length; i++) moved[i] = new Vector2(uv[i].x, uv[i].y - shift);
                mesh.uv = moved;
            }
            if (negative != null) negative.SetActive(power && feet < 0f);
            if (below1000 != null) below1000.SetActive(power && feet < 1000f);
            if (below10000 != null) below10000.SetActive(power && feet < 10000f);
        }

        /// <summary>SimGear の step/scroll: 段ごとに止まり、次の段の手前 scroll の間で回る(距離計の数字)</summary>
        static float Step(float value, float step, float scroll)
        {
            float stepped = step * Mathf.Floor(value / step);
            float remainder = value - stepped;
            if (remainder > step - scroll) stepped += (scroll - step + remainder) / scroll * step;
            return stepped;
        }

        public void Delete()
        {
            foreach (var (mesh, _, _) in drums) if (mesh != null) Object.Destroy(mesh);
            drums.Clear();
            if (root != null) { root.transform.SetParent(null, false); Object.Destroy(root); }
        }

        static Transform Find(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                Transform f = Find(c, name);
                if (f != null) return f;
            }
            return null;
        }

        static Vector3 RootPosition(Transform top, Transform t)
        {
            Vector3 p = Vector3.zero;
            for (; t != null && t != top; t = t.parent) p += t.localPosition;
            return p;
        }

        /// <summary>物体の形の、根元の座標での大きさ(この模型は回転なし・倍率 1)</summary>
        static Bounds Local(Transform top, Transform t)
        {
            var filter = t != null ? t.GetComponent<MeshFilter>() : null;
            if (filter == null) return new Bounds(Vector3.zero, Vector3.one * 0.08f);
            Bounds b = filter.sharedMesh.bounds;
            b.center += RootPosition(top, t);
            return b;
        }

        /// <summary>画面のマスに入る三角形から、丸の中心・向き・半径を出す。向きは目の側</summary>
        static bool Place(GameObject screens, Vector3 eye, Rect cell, out Vector3 centre, out Vector3 normal, out float radius, out Vector3 up)
        {
            centre = normal = up = Vector3.zero;
            radius = 0f;
            var points = new List<Vector3>();
            foreach (MeshFilter f in screens.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = f.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                Vector3[] v = mesh.vertices;
                Vector2[] uv = mesh.uv;
                int[] tris = mesh.triangles;
                if (uv.Length != v.Length) continue;
                for (int i = 0; i < tris.Length; i += 3)
                    {
                        Vector2 m = (uv[tris[i]] + uv[tris[i + 1]] + uv[tris[i + 2]]) / 3f;
                        m.y = 1f - m.y;   // 絵は上が y = 0
                        if (!cell.Contains(m)) continue;
                        Vector3 a = f.transform.TransformPoint(v[tris[i]]), b = f.transform.TransformPoint(v[tris[i + 1]]), c = f.transform.TransformPoint(v[tris[i + 2]]);
                        points.Add(a); points.Add(b); points.Add(c);
                        normal += Vector3.Cross(b - a, c - a);
                    }
            }
            if (points.Count < 3 || normal.sqrMagnitude < 1e-12f) return false;
            Vector3 min = points[0], max = points[0];
            foreach (Vector3 p in points) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
            centre = (min + max) * 0.5f;
            normal.Normalize();
            if (Vector3.Dot(normal, eye - centre) < 0f) normal = -normal;
            foreach (Vector3 p in points) radius = Mathf.Max(radius, Vector3.ProjectOnPlane(p - centre, normal).magnitude);
            up = Vector3.ProjectOnPlane(screens.transform.up, normal).normalized;
            return radius > 0.005f;
        }
    }
}
