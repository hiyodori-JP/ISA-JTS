using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace ISA.World.Editor
{
    /// <summary>
    /// 機体と武器のテクスチャを HDRP 向けに直す。
    /// 元は Enfusion 形式: BCR = 色 + アルファに粗さ、NMO = 法線(RG, DirectX 向き) + 青に金属度 + アルファに遮蔽。
    /// ・元の大きさで読み込む(4096 が 2048 に縮められていた)、高画質圧縮、異方性 8、トライリニア
    /// ・NMO から HDRP の法線マップ(_Normal, 緑を反転)とマスクマップ(_Mask: R 金属 G 遮蔽 A 滑らかさ)を作る
    /// ・FBX のマテリアルを外部の HDRP/Lit に置き換えて、色・法線・マスクを全部つなぐ。ガラスと風防は透明に
    /// </summary>
    public static class FcTextureFixer
    {
        const string ROOT = "Assets/ISA/Air/Models";
        const string MATERIALS = ROOT + "/Materials";

        [MenuItem("ISA/Air/Fix Textures")]
        public static void Run()
        {
            AssetDatabase.StartAssetEditing();
            var made = new List<string>();
            try
            {
                foreach (string bcr in Find("_BCR"))
                {
                    string nmo = bcr.Replace("_BCR.png", "_NMO.png");
                    made.AddRange(MakeMaps(bcr, File.Exists(nmo) ? nmo : null));
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            AssetDatabase.Refresh();

            AssetDatabase.StartAssetEditing();
            try { foreach (string png in Find("")) Import(png); }
            finally { AssetDatabase.StopAssetEditing(); }

            if (!AssetDatabase.IsValidFolder(MATERIALS)) AssetDatabase.CreateFolder(ROOT, "Materials");
            int fixedMaterials = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { ROOT }))
                fixedMaterials += Materials(AssetDatabase.GUIDToAssetPath(guid));
            AssetDatabase.SaveAssets();
            Debug.LogWarning($"[TEXFIX] maps made {made.Count}, materials {fixedMaterials}");
        }

        static IEnumerable<string> Find(string suffix)
        {
            foreach (string file in Directory.GetFiles(ROOT, "*" + suffix + ".png", SearchOption.AllDirectories))
                yield return file.Replace('\\', '/');
        }

        /// <summary>BCR と NMO から _Normal と _Mask。元より新しければ作り直さない</summary>
        static IEnumerable<string> MakeMaps(string bcrPath, string nmoPath)
        {
            string normalPath = bcrPath.Replace("_BCR.png", "_Normal.png"), maskPath = bcrPath.Replace("_BCR.png", "_Mask.png");
            System.DateTime newest = File.GetLastWriteTimeUtc(bcrPath);
            if (nmoPath != null && File.GetLastWriteTimeUtc(nmoPath) > newest) newest = File.GetLastWriteTimeUtc(nmoPath);
            if (File.Exists(maskPath) && File.GetLastWriteTimeUtc(maskPath) >= newest && (nmoPath == null || File.Exists(normalPath))) yield break;

            var bcr = Load(bcrPath);
            Texture2D nmo = nmoPath != null ? Load(nmoPath) : null;
            if (nmo != null && (nmo.width != bcr.width || nmo.height != bcr.height)) nmo = Resize(nmo, bcr.width, bcr.height);
            Color32[] c = bcr.GetPixels32(), n = nmo != null ? nmo.GetPixels32() : null;
            var mask = new Color32[c.Length];
            for (int i = 0; i < c.Length; i++)
            {
                byte metal = n != null ? n[i].b : (byte)0, occlusion = n != null ? n[i].a : (byte)255;
                mask[i] = new Color32(metal, occlusion, 0, (byte)(255 - c[i].a));   // 滑らかさ = 1 - 粗さ
            }
            Save(maskPath, mask, bcr.width, bcr.height);
            yield return maskPath;
            if (n != null)
            {
                var normal = new Color32[n.Length];
                for (int i = 0; i < n.Length; i++)
                {
                    float x = n[i].r / 127.5f - 1f, y = (255 - n[i].g) / 127.5f - 1f;   // DirectX → OpenGL: 緑を反転
                    float z = Mathf.Sqrt(Mathf.Max(0f, 1f - x * x - y * y));
                    normal[i] = new Color32(n[i].r, (byte)(255 - n[i].g), (byte)Mathf.RoundToInt((z * 0.5f + 0.5f) * 255f), 255);
                }
                Save(normalPath, normal, n.Length == c.Length ? bcr.width : nmo.width, n.Length == c.Length ? bcr.height : nmo.height);
                yield return normalPath;
            }
            Object.DestroyImmediate(bcr);
            if (nmo != null) Object.DestroyImmediate(nmo);
        }

        static Texture2D Load(string path)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            t.LoadImage(File.ReadAllBytes(path));
            return t;
        }

        static Texture2D Resize(Texture2D source, int w, int h)
        {
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Graphics.Blit(source, rt);
            var was = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            t.Apply();
            RenderTexture.active = was;
            RenderTexture.ReleaseTemporary(rt);
            Object.DestroyImmediate(source);
            return t;
        }

        static void Save(string path, Color32[] pixels, int w, int h)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            t.SetPixels32(pixels);
            t.Apply();
            File.WriteAllBytes(path, t.EncodeToPNG());
            Object.DestroyImmediate(t);
        }

        /// <summary>元の大きさ、高画質圧縮、異方性。データの画像は sRGB を外し、法線は法線マップとして</summary>
        static void Import(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;
            importer.GetSourceTextureWidthAndHeight(out int w, out int h);
            int size = Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Max(w, h)), 32, 8192);
            bool normal = path.EndsWith("_Normal.png"), data = path.EndsWith("_Mask.png") || path.EndsWith("_NMO.png");
            bool changed = importer.maxTextureSize != size || importer.textureCompression != TextureImporterCompression.CompressedHQ
                || importer.anisoLevel != 8 || importer.filterMode != FilterMode.Trilinear || !importer.mipmapEnabled
                || normal != (importer.textureType == TextureImporterType.NormalMap) || data == importer.sRGBTexture;
            if (!changed) return;
            importer.maxTextureSize = size;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.anisoLevel = 8;
            importer.filterMode = FilterMode.Trilinear;
            importer.mipmapEnabled = true;
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (!normal) importer.sRGBTexture = !data;
            foreach (string platform in new[] { "Standalone" })
            {
                var s = importer.GetPlatformTextureSettings(platform);
                s.overridden = false;
                importer.SetPlatformTextureSettings(s);
            }
            importer.SaveAndReimport();
        }

        /// <summary>FBX の中のマテリアルを、色・法線・マスクをつないだ外部の HDRP/Lit に置き換える</summary>
        static int Materials(string fbx)
        {
            var importer = AssetImporter.GetAtPath(fbx) as ModelImporter;
            if (importer == null) return 0;
            var remaps = importer.GetExternalObjectMap();
            string folder = Path.GetDirectoryName(fbx).Replace('\\', '/');
            int count = 0;
            bool changed = false;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(fbx))
            {
                if (!(o is Material embedded)) continue;
                if (embedded.name.Contains("Screen")) continue;   // 計器盤の画面は FcCockpit が描く
                var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), embedded.name);
                remaps.TryGetValue(id, out Object mapped);
                var target = mapped as Material;
                string bcr = Texture(embedded, folder);
                if (bcr == null) continue;
                if (target == null)
                {
                    string at = $"{MATERIALS}/{embedded.name}.mat";
                    target = AssetDatabase.LoadAssetAtPath<Material>(at);
                    if (target == null)
                    {
                        target = new Material(embedded);
                        AssetDatabase.CreateAsset(target, at);
                    }
                }
                Fill(target, bcr, embedded.name);
                if (mapped != target) { importer.AddRemap(id, target); changed = true; }
                count++;
            }
            if (changed) importer.SaveAndReimport();
            return count;
        }

        static string Key(string name)
        {
            string s = name.ToLowerInvariant().Replace("isa_fc_", "").Replace("_bcr", "").Replace("f16c_", "f16").Replace("jas39a", "jas39");
            return Regex.Replace(s, "[^a-z0-9]", "");
        }

        /// <summary>マテリアルの色の画像: FBX がつないだもの、なければ名前の近い _BCR(同じフォルダ、次に F16C の Textures)</summary>
        static string Texture(Material embedded, string folder)
        {
            var base_ = embedded.HasProperty("_BaseColorMap") ? embedded.GetTexture("_BaseColorMap") : null;
            if (base_ != null) return AssetDatabase.GetAssetPath(base_);
            string key = Key(embedded.name);
            foreach (string dir in new[] { folder, ROOT + "/F16C/Textures" })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (string file in Directory.GetFiles(dir, "*_BCR.png"))
                    if (Key(Path.GetFileNameWithoutExtension(file)) == key) return file.Replace('\\', '/');
            }
            return null;
        }

        static void Fill(Material m, string bcrPath, string name)
        {
            if (m.shader.name != "HDRP/Lit") m.shader = Shader.Find("HDRP/Lit");
            m.SetTexture("_BaseColorMap", AssetDatabase.LoadAssetAtPath<Texture2D>(bcrPath));
            var mask = AssetDatabase.LoadAssetAtPath<Texture2D>(bcrPath.Replace("_BCR.png", "_Mask.png"));
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(bcrPath.Replace("_BCR.png", "_Normal.png"));
            m.SetTexture("_MaskMap", mask);
            m.SetFloat("_MetallicRemapMin", 0f); m.SetFloat("_MetallicRemapMax", 1f);
            m.SetFloat("_SmoothnessRemapMin", 0f); m.SetFloat("_SmoothnessRemapMax", 1f);
            m.SetFloat("_AORemapMin", 0f); m.SetFloat("_AORemapMax", 1f);
            m.SetTexture("_NormalMap", normal);
            m.SetFloat("_NormalScale", 1f);
            // ガラス・風防・レンズ: 透明。濃さは _A の画像の平均
            string lower = name.ToLowerInvariant();
            if (lower.Contains("glass") || lower.Contains("canopy") || lower.Contains("lens"))
            {
                float alpha = 0.25f;
                string aPath = bcrPath.Replace("_BCR.png", "_A.png");
                if (File.Exists(aPath))
                {
                    var a = Load(aPath);
                    float sum = 0f;
                    foreach (Color32 p in a.GetPixels32()) sum += p.r;
                    alpha = Mathf.Clamp(sum / (255f * a.width * a.height), 0.05f, 0.9f);
                    Object.DestroyImmediate(a);
                }
                Color tint = m.GetColor("_BaseColor");
                tint.a = alpha;
                m.SetColor("_BaseColor", tint);
                m.SetFloat("_SurfaceType", 1f);
                m.SetFloat("_BlendMode", 0f);
                m.SetFloat("_AlphaCutoffEnable", 0f);
                m.SetFloat("_DoubleSidedEnable", 1f);
                m.SetTexture("_MaskMap", null);
                m.SetFloat("_Smoothness", 0.95f);
                m.SetFloat("_Metallic", 0f);
            }
            HDMaterial.ValidateMaterial(m);
            EditorUtility.SetDirty(m);
        }
    }
}
