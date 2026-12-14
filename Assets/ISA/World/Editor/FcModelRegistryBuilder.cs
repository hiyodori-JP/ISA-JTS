using System.IO;
using ISA.Air;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace ISA.World.Editor
{
    /// <summary>Air/Models の FBX を Resources/FcModels.asset に登録し、_BCR の色を HDRP/Lit のマテリアルにする</summary>
    public static class FcModelRegistryBuilder
    {
        const string ROOT = "Assets/ISA/Air/Models";
        const string ASSET = "Assets/ISA/Air/Resources/FcModels.asset";

        [MenuItem("ISA/Air/Build Model Registry")]
        public static void Build()
        {
            var reg = AssetDatabase.LoadAssetAtPath<FcModels>(ASSET);
            if (reg == null)
            {
                reg = ScriptableObject.CreateInstance<FcModels>();
                AssetDatabase.CreateAsset(reg, ASSET);
            }
            reg.keys.Clear();
            reg.models.Clear();
            foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { ROOT }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase)) continue;
                FixMaterials(path);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null) continue;
                reg.keys.Add(FcModels.Key(Path.GetFileNameWithoutExtension(path)));
                reg.models.Add(go);
            }
            EditorUtility.SetDirty(reg);
            AssetDatabase.SaveAssets();
            Debug.Log($"[FcModels] {reg.keys.Count} models registered");
        }

        /// <summary>武器の FBX: 同じフォルダの &lt;name&gt;_BCR.png を色に使う HDRP/Lit を外部マテリアルとして割り当てる</summary>
        static void FixMaterials(string fbx)
        {
            string dir = Path.GetDirectoryName(fbx).Replace('\\', '/');
            string name = Path.GetFileNameWithoutExtension(fbx);
            string bcr = $"{dir}/{name}_BCR.png";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(bcr);
            if (tex == null) return;
            string matPath = $"{dir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("HDRP/Lit"));
                mat.SetTexture("_BaseColorMap", tex);
                mat.SetFloat("_Smoothness", 0.45f);
                mat.SetFloat("_Metallic", 0.2f);
                HDMaterial.ValidateMaterial(mat);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            var importer = AssetImporter.GetAtPath(fbx) as ModelImporter;
            if (importer == null) return;
            bool changed = false;
            foreach (var m in AssetDatabase.LoadAllAssetsAtPath(fbx))
            {
                if (!(m is Material embedded)) continue;
                var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), embedded.name);
                importer.AddRemap(id, mat);
                changed = true;
            }
            if (changed) importer.SaveAndReimport();
        }
    }
}
