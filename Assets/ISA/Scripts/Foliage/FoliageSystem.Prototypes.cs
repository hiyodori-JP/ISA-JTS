using System;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace Foliage
{
    /// <summary>
    /// FoliageSystem の、描く種類(プレハブ → 部品・LOD・マテリアルが消える距離)と、選別用の値
    /// </summary>
    public partial class FoliageSystem
    {
        // ================================================================
        // 描く種類(プレハブ → 部品)
        // ================================================================

        private Prototype GetPrototype(GameObject template, FoliageSourceKind kind)
        {
            if (prototypesByTemplate.TryGetValue((template, kind), out Prototype cached)) return cached;
            string sig = Signature(template, kind);
            if (!prototypesBySignature.TryGetValue(sig, out Prototype proto))
            {
                proto = BuildPrototype(template, kind);
                proto.index = prototypeList.Count;
                prototypeList.Add(proto);
                prototypesBySignature[sig] = proto;
            }
            prototypesByTemplate[(template, kind)] = proto;
            return proto;
        }

        private static void CollectRenderers(GameObject template, List<(MeshRenderer r, int lod)> list, out LODGroup lodGroup, out LOD[] lods)
        {
            list.Clear();
            lods = null;
            lodGroup = template.GetComponent<LODGroup>();
            if (lodGroup != null && lodGroup.lodCount > 0)
            {
                lods = lodGroup.GetLODs();
                int n = Mathf.Min(lods.Length, ProtoData.MaxLods);
                for (int i = 0; i < n; i++)
                    foreach (Renderer r in lods[i].renderers)
                        if (r is MeshRenderer mr) list.Add((mr, i));
            }
            else
            {
                lodGroup = null;
                foreach (MeshRenderer mr in template.GetComponentsInChildren<MeshRenderer>(true)) list.Add((mr, 0));
            }
        }

        /// <summary>同じ形のものを、まとめるための文字列(メッシュ・マテリアル・部品の位置・LOD)</summary>
        private static string Signature(GameObject template, FoliageSourceKind kind)
        {
            var list = new List<(MeshRenderer r, int lod)>();
            CollectRenderers(template, list, out LODGroup lg, out LOD[] lods);
            var sb = new StringBuilder();
            sb.Append((int)kind).Append('|');
            FoliagePrototypeSettings ps = template.GetComponent<FoliagePrototypeSettings>();
            if (ps != null) sb.Append("S").Append(ps.GetInstanceID()).Append('|');
            if (lg != null)
            {
                sb.Append("L").Append(lg.size.ToString("F3")).Append(lg.localReferencePoint.ToString("F3")).Append((int)lg.fadeMode);
                foreach (LOD l in lods) sb.Append(',').Append(l.screenRelativeTransitionHeight.ToString("F5")).Append('/').Append(l.fadeTransitionWidth.ToString("F3"));
                sb.Append('|');
            }
            Matrix4x4 rootInv = template.transform.worldToLocalMatrix;
            foreach ((MeshRenderer r, int lod) in list)
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                Matrix4x4 m = rootInv * r.transform.localToWorldMatrix;
                sb.Append(lod).Append(':').Append(mf.sharedMesh.GetInstanceID());
                foreach (Material mat in r.sharedMaterials) sb.Append(',').Append(mat != null ? mat.GetInstanceID() : 0);
                for (int k = 0; k < 12; k++) sb.Append(',').Append(m[k].ToString("F4"));
                sb.Append(',').Append((int)r.shadowCastingMode).Append(r.receiveShadows ? 1 : 0).Append(r.gameObject.layer).Append(',').Append(r.renderingLayerMask);
                sb.Append('|');
            }
            return sb.ToString();
        }

        private Prototype BuildPrototype(GameObject template, FoliageSourceKind kind)
        {
            var proto = new Prototype
            {
                name = template.name,
                template = template,
                kind = kind,
                settings = template.GetComponent<FoliagePrototypeSettings>(),
            };

            var list = new List<(MeshRenderer r, int lod)>();
            CollectRenderers(template, list, out LODGroup lg, out LOD[] lods);
            if (lg != null)
            {
                proto.hasLodGroup = true;
                proto.lodCount = Mathf.Min(lods.Length, ProtoData.MaxLods);
                proto.lodHeights = new float[proto.lodCount];
                proto.fadeWidths = new float[proto.lodCount];
                for (int i = 0; i < proto.lodCount; i++)
                {
                    proto.lodHeights[i] = lods[i].screenRelativeTransitionHeight;
                    proto.fadeWidths[i] = lg.fadeMode == LODFadeMode.CrossFade ? lods[i].fadeTransitionWidth : defaultFadeWidth;
                }
                proto.lodSize = lg.size;
                proto.lodRefLocal = lg.localReferencePoint;
            }

            bool motionWanted = proto.settings == null || proto.settings.motionVectors == FoliagePrototypeSettings.Toggle.Auto
                ? kind == FoliageSourceKind.Detail
                : proto.settings.motionVectors == FoliagePrototypeSettings.Toggle.On;

            Matrix4x4 rootInv = template.transform.worldToLocalMatrix;
            Bounds all = default;
            bool hasAll = false;
            foreach ((MeshRenderer r, int lod) in list)
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null) continue;

                Matrix4x4 local = rootInv * r.transform.localToWorldMatrix;
                MatrixGroup group = null;
                foreach (MatrixGroup g in proto.groups)
                    if (MatrixNearlyEqual(g.local, local)) { group = g; break; }
                if (group == null) { group = new MatrixGroup { local = local }; proto.groups.Add(group); }

                Material[] mats = r.sharedMaterials;
                BatchMeshID meshID = GetMeshID(mesh);
                for (int s = 0; s < mesh.subMeshCount && s < mats.Length; s++)
                {
                    Material mat = mats[s];
                    if (mat == null) continue;
                    bool motion = motionWanted && mat.FindPass("MotionVectors") >= 0 && mat.GetShaderPassEnabled("MotionVectors")
                        && r.motionVectorGenerationMode != MotionVectorGenerationMode.ForceNoMotion;
                    group.items.Add(new DrawItem
                    {
                        meshID = meshID,
                        materialID = GetMaterialID(mat),
                        submeshIndex = (ushort)s,
                        lod = (byte)lod,
                        layer = (byte)r.gameObject.layer,
                        shadowCasting = r.shadowCastingMode,
                        receiveShadows = r.receiveShadows,
                        motion = motion,
                        renderingLayerMask = r.renderingLayerMask,
                    });
                }

                Bounds b = TransformBounds(local, mesh.bounds);
                if (group.hasBounds) group.bounds.Encapsulate(b); else { group.bounds = b; group.hasBounds = true; }
                if (hasAll) all.Encapsulate(b); else { all = b; hasAll = true; }
            }
            proto.groups.RemoveAll(g => g.items.Count == 0);
            proto.materialFadeEnd = MaterialFadeEnd(list);

            if (!proto.hasLodGroup && hasAll)
            {
                Vector3 size = all.size;
                proto.lodSize = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
                proto.lodRefLocal = all.center;
            }
            if (proto.groups.Count == 0)
                Debug.LogWarning($"[Foliage] {template.name}: 描けるメッシュがない(MeshRenderer + MeshFilter が必要)", template);
            return proto;
        }

        private static readonly int DistanceFadeEndID = Shader.PropertyToID("Distance_Fade_End");

        /// <summary>
        /// マテリアルが距離で自分で消える距離(TerrainGrass の Distance Fade End)。全部のマテリアルが持っているときだけ、その最大。
        /// 一つでも持っていなければ 0(その種類は、距離で消えない)
        /// </summary>
        private static float MaterialFadeEnd(List<(MeshRenderer r, int lod)> renderers)
        {
            float end = 0f;
            bool any = false;
            foreach ((MeshRenderer r, int _) in renderers)
            {
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null) continue;
                    if (!m.HasProperty(DistanceFadeEndID)) return 0f;
                    end = Mathf.Max(end, m.GetFloat(DistanceFadeEndID));
                    any = true;
                }
            }
            return any ? end : 0f;
        }

        /// <summary>この種類を描く距離の上限(マテリアルが自分で消える距離。少しだけ余裕を持たせる)。上限が無ければ float.MaxValue</summary>
        private float MaterialDistanceCap(Prototype p)
        {
            return matchMaterialFadeDistance && p.materialFadeEnd > 0f ? p.materialFadeEnd * 1.02f : float.MaxValue;
        }

        private ProtoData MakeProtoData(Prototype p)
        {
            var d = new ProtoData
            {
                lodCount = Mathf.Max(1, p.lodCount),
                hasLodGroup = p.hasLodGroup,
                maxDistSq = float.MaxValue,
                maxShadowDistSq = float.MaxValue,
            };
            unsafe
            {
                for (int i = 0; i < ProtoData.MaxLods; i++) { d.lodFactor[i] = float.MaxValue; d.fadeFactor[i] = float.MaxValue; }
                if (p.hasLodGroup)
                {
                    for (int i = 0; i < p.lodCount; i++)
                    {
                        float h = Mathf.Max(p.lodHeights[i], 1e-6f);
                        float prev = i == 0 ? 1f : p.lodHeights[i - 1];
                        float th = h + Mathf.Clamp01(p.fadeWidths[i]) * (prev - h);
                        d.lodFactor[i] = 1f / h;
                        d.fadeFactor[i] = 1f / Mathf.Max(th, h);
                    }
                }
            }
            float cap = MaterialDistanceCap(p);
            if (cap < float.MaxValue)
            {
                d.maxDistSq = cap * cap;
                d.selfFading = true;   // シェーダーが距離で消すので、描く距離の端のディザは要らない
            }
            FoliagePrototypeSettings s = p.settings;
            if (s != null)
            {
                if (s.maxRenderDistance > 0f) d.maxDistSq = Mathf.Min(d.maxDistSq, s.maxRenderDistance * s.maxRenderDistance);
                if (s.maxShadowDistance > 0f) d.maxShadowDistSq = s.maxShadowDistance * s.maxShadowDistance;
                d.minShadowLod = s.minShadowLod;
                d.maxShadowCascades = s.maxShadowCascades;
            }
            d.rangeDensity = s == null || s.rangeDensity == FoliagePrototypeSettings.Toggle.Auto
                ? p.kind == FoliageSourceKind.Detail
                : s.rangeDensity == FoliagePrototypeSettings.Toggle.On;
            d.smallMeshCulling = s == null || s.smallMeshCulling != FoliagePrototypeSettings.Toggle.Off;
            return d;
        }

        private static bool MatrixNearlyEqual(Matrix4x4 a, Matrix4x4 b)
        {
            for (int i = 0; i < 16; i++) if (Mathf.Abs(a[i] - b[i]) > 1e-4f) return false;
            return true;
        }

        private static Bounds TransformBounds(Matrix4x4 m, Bounds b)
        {
            Vector3 c = m.MultiplyPoint3x4(b.center);
            Vector3 e = b.extents;
            Vector3 ext = new Vector3(
                Mathf.Abs(m.m00) * e.x + Mathf.Abs(m.m01) * e.y + Mathf.Abs(m.m02) * e.z,
                Mathf.Abs(m.m10) * e.x + Mathf.Abs(m.m11) * e.y + Mathf.Abs(m.m12) * e.z,
                Mathf.Abs(m.m20) * e.x + Mathf.Abs(m.m21) * e.y + Mathf.Abs(m.m22) * e.z);
            return new Bounds(c, ext * 2f);
        }

        private BatchMeshID GetMeshID(Mesh mesh)
        {
            if (!meshIDs.TryGetValue(mesh, out BatchMeshID id)) meshIDs[mesh] = id = brg.RegisterMesh(mesh);
            return id;
        }

        private BatchMaterialID GetMaterialID(Material mat)
        {
            if (!materialIDs.TryGetValue(mat, out BatchMaterialID id)) materialIDs[mat] = id = brg.RegisterMaterial(mat);
            return id;
        }
    }
}
