using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace ISA.World.Editor
{
    /// <summary>
    /// FlightGear の AC3D モデル(.ac)を読む。物体ごとに子の GameObject(名前はそのまま、アニメーションで探す)。
    /// 座標: AC は x 後ろ(操縦者側)・y 上・z 左。Unity では x 右・y 上・z 前(計器の奥)にする
    /// </summary>
    [ScriptedImporter(4, "ac")]
    public class FcAcImporter : ScriptedImporter
    {
        struct AcMaterial { public Color color; public float trans; }

        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        static Vector3 Convert(float x, float y, float z) => new Vector3(-z, y, -x);

        public override void OnImportAsset(AssetImportContext ctx)
        {
            string[] lines = File.ReadAllLines(ctx.assetPath);
            var materials = new List<AcMaterial>();
            int at = 0;
            var made = new Dictionary<string, Material>();
            string folder = Path.GetDirectoryName(ctx.assetPath).Replace('\\', '/');
            GameObject root = null;
            int count = 0;

            Material MaterialFor(int index, string texture)
            {
                string key = index + "|" + texture;
                if (made.TryGetValue(key, out Material m)) return m;
                AcMaterial a = index >= 0 && index < materials.Count ? materials[index] : new AcMaterial { color = Color.white };
                m = new Material(Shader.Find("HDRP/Lit")) { name = $"{Path.GetFileNameWithoutExtension(texture ?? "plain")}_{index}" };
                m.SetColor("_BaseColor", a.color);
                if (texture != null)
                {
                    string path = folder + "/" + texture;
                    // "../Textures/x.png" のような相対の道: AssetDatabase は ".." を読まない
                    var parts = new System.Collections.Generic.List<string>();
                    foreach (string piece in path.Split('/'))
                        if (piece == ".." && parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                        else if (piece != ".") parts.Add(piece);
                    path = string.Join("/", parts);
                    ctx.DependsOnArtifact(path);
                    m.SetTexture("_BaseColorMap", AssetDatabase.LoadAssetAtPath<Texture2D>(path));
                }
                m.SetFloat("_Metallic", 0f);
                m.SetFloat("_Smoothness", 0.25f);
                // FlightGear は裏面を消さない: 模型の面の向きはそろっていない(数字の円筒など)
                m.SetFloat("_DoubleSidedEnable", 1f);
                m.SetFloat("_DoubleSidedNormalMode", 0f);
                HDMaterial.ValidateMaterial(m);
                ctx.AddObjectToAsset("material" + made.Count, m);
                made[key] = m;
                return m;
            }

            GameObject ReadObject(Transform parent)
            {
                string kind = lines[at++].Trim().Split(' ')[1];
                var go = new GameObject(kind);
                if (parent != null) go.transform.SetParent(parent, false);
                string texture = null;
                var verts = new List<Vector3>();
                var positions = new List<Vector3>();
                var uvs = new List<Vector2>();
                var byMaterial = new Dictionary<Material, List<int>>();
                Vector2 texrep = Vector2.one, texoff = Vector2.zero;
                int kids = 0;
                while (at < lines.Length)
                {
                    string line = lines[at].Trim();
                    string[] p = line.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                    at++;
                    if (p.Length == 0) continue;
                    switch (p[0])
                    {
                        case "name": go.name = line.Substring(5).Trim().Trim('"'); break;
                        case "texture": texture = line.Substring(8).Trim().Trim('"'); break;
                        case "texrep": texrep = new Vector2(F(p[1]), F(p[2])); break;
                        case "texoff": texoff = new Vector2(F(p[1]), F(p[2])); break;
                        case "loc": go.transform.localPosition = Convert(F(p[1]), F(p[2]), F(p[3])); break;
                        case "numvert":
                            int n = int.Parse(p[1]);
                            for (int i = 0; i < n; i++)
                            {
                                string[] v = lines[at++].Trim().Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                                verts.Add(Convert(F(v[0]), F(v[1]), F(v[2])));
                            }
                            break;
                        case "numsurf":
                            int surfaces = int.Parse(p[1]);
                            for (int s = 0; s < surfaces; s++)
                            {
                                int flags = 0, mat = 0, refs = 0;
                                while (true)
                                {
                                    string[] q = lines[at++].Trim().Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                                    if (q[0] == "SURF") flags = System.Convert.ToInt32(q[1], 16);
                                    else if (q[0] == "mat") mat = int.Parse(q[1]);
                                    else if (q[0] == "refs") { refs = int.Parse(q[1]); break; }
                                }
                                int first = positions.Count;
                                for (int r = 0; r < refs; r++)
                                {
                                    string[] q = lines[at++].Trim().Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                                    positions.Add(verts[int.Parse(q[0])]);
                                    uvs.Add(new Vector2(F(q[1]) * texrep.x + texoff.x, F(q[2]) * texrep.y + texoff.y));
                                }
                                if ((flags & 0xF) != 0 || refs < 3) continue;   // 線は描かない
                                if (mat < materials.Count && materials[mat].trans >= 0.99f) continue;   // 透明な面は無いのと同じ
                                Material m = MaterialFor(mat, texture);
                                if (!byMaterial.TryGetValue(m, out List<int> tris)) byMaterial[m] = tris = new List<int>();
                                bool twoSided = (flags & 0x20) != 0;
                                foreach (var (a, b, c) in Triangulate(positions, first, refs))
                                {
                                    // 左手系へ変えたので巻きを逆に
                                    tris.Add(a); tris.Add(c); tris.Add(b);
                                    if (twoSided) { tris.Add(a); tris.Add(b); tris.Add(c); }
                                }
                            }
                            break;
                        case "kids":
                            kids = int.Parse(p[1]);
                            goto done;
                    }
                }
            done:
                if (byMaterial.Count > 0)
                {
                    var mesh = new Mesh { name = go.name };
                    mesh.SetVertices(positions);
                    mesh.SetUVs(0, uvs);
                    mesh.subMeshCount = byMaterial.Count;
                    var mats = new List<Material>();
                    int sub = 0;
                    foreach (var kv in byMaterial) { mesh.SetTriangles(kv.Value, sub++); mats.Add(kv.Key); }
                    mesh.RecalculateNormals();
                    mesh.RecalculateBounds();
                    ctx.AddObjectToAsset("mesh" + count++, mesh);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterials = mats.ToArray();
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                for (int k = 0; k < kids; k++)
                {
                    while (at < lines.Length && !lines[at].StartsWith("OBJECT")) at++;
                    ReadObject(go.transform);
                }
                return go;
            }

            while (at < lines.Length)
            {
                string line = lines[at];
                if (line.StartsWith("MATERIAL"))
                {
                    string[] p = line.Substring(line.LastIndexOf('"') + 1).Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                    var a = new AcMaterial { color = Color.white };
                    for (int i = 0; i < p.Length; i++)
                    {
                        if (p[i] == "rgb") a.color = new Color(F(p[i + 1]), F(p[i + 2]), F(p[i + 3]));
                        else if (p[i] == "trans") a.trans = F(p[i + 1]);
                    }
                    materials.Add(a);
                    at++;
                }
                else if (line.StartsWith("OBJECT")) { root = ReadObject(null); break; }
                else at++;
            }
            if (root == null) root = new GameObject("empty");
            root.name = Path.GetFileNameWithoutExtension(ctx.assetPath);
            ctx.AddObjectToAsset("root", root);
            ctx.SetMainObject(root);
        }

        /// <summary>凹んだ多角形も切る(耳を切り落とす)。文字盤は窓の穴をよける凹んだ面でできている</summary>
        static List<(int, int, int)> Triangulate(List<Vector3> p, int first, int n)
        {
            var result = new List<(int, int, int)>();
            if (n == 3) { result.Add((first, first + 1, first + 2)); return result; }
            Vector3 normal = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                Vector3 a = p[first + i], b = p[first + (i + 1) % n];
                normal += new Vector3((a.y - b.y) * (a.z + b.z), (a.z - b.z) * (a.x + b.x), (a.x - b.x) * (a.y + b.y));
            }
            if (normal.sqrMagnitude < 1e-20f) { for (int r = 1; r < n - 1; r++) result.Add((first, first + r, first + r + 1)); return result; }
            normal.Normalize();
            var left = new List<int>();
            for (int i = 0; i < n; i++) left.Add(first + i);
            int guard = n * n;
            while (left.Count > 3 && guard-- > 0)
            {
                bool cut = false;
                for (int i = 0; i < left.Count; i++)
                {
                    int ia = left[(i + left.Count - 1) % left.Count], ib = left[i], ic = left[(i + 1) % left.Count];
                    Vector3 a = p[ia], b = p[ib], c = p[ic];
                    if (Vector3.Dot(Vector3.Cross(b - a, c - b), normal) <= 0f) continue;   // 凹んだ角
                    bool inside = false;
                    foreach (int j in left)
                    {
                        if (j == ia || j == ib || j == ic) continue;
                        if (Inside(p[j], a, b, c, normal)) { inside = true; break; }
                    }
                    if (inside) continue;
                    result.Add((ia, ib, ic));
                    left.RemoveAt(i);
                    cut = true;
                    break;
                }
                if (!cut) break;
            }
            for (int r = 1; r < left.Count - 1; r++) result.Add((left[0], left[r], left[r + 1]));
            return result;
        }

        static bool Inside(Vector3 q, Vector3 a, Vector3 b, Vector3 c, Vector3 n) =>
            Vector3.Dot(Vector3.Cross(b - a, q - a), n) >= 0f && Vector3.Dot(Vector3.Cross(c - b, q - b), n) >= 0f && Vector3.Dot(Vector3.Cross(a - c, q - c), n) >= 0f;

        static float F(string s) => float.Parse(s, NumberStyles.Float, C);
    }
}
