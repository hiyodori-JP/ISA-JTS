using System.Collections.Generic;
using UnityEngine;

namespace Foliage
{
    /// <summary>
    /// 置いたプレハブ(岩・茂み・木など)を、Foliage で描く。プレハブの一番上のオブジェクトに付ける。
    /// Flora の Instance Renderer にあたる。
    /// ・LODGroup があれば LOD とクロスフェードを使う。なければ、子の MeshRenderer を全部描く
    /// ・Foliage が動いている間は、元の Renderer を描かない(forceRenderingOff。シーンには保存されない)
    /// ・同じ形(メッシュ・マテリアル・部品の位置・LOD)のものは、まとめて描く
    /// ・当たり判定(Collider)は、元のまま使われる
    /// ・動かすと、描く位置も追いかける(ただし作り直しになるので、毎フレーム動かす物には向かない)
    /// 制限: LODGroup の子の部品の位置がそれぞれ違うときは、位置ごとに分けて描く(重さが少し増える)。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class FoliageInstanceRenderer : MonoBehaviour, IFoliageInstanceSource
    {
        private bool attached;
        private bool dirty = true;
        private readonly List<Renderer> hidden = new List<Renderer>();

        public GameObject Template => gameObject;
        public bool IsDirty => dirty || transform.hasChanged;

        public void ClearDirty()
        {
            dirty = false;
            transform.hasChanged = false;
        }

        public void CollectMatrices(List<Matrix4x4> roots, List<GameObject> owners)
        {
            roots.Add(transform.localToWorldMatrix);
            owners.Add(gameObject);
        }

        public void SetAttached(bool value)
        {
            if (attached == value) return;
            attached = value;
            if (value)
            {
                hidden.Clear();
                GetComponentsInChildren(true, hidden);
                hidden.RemoveAll(r => r is not MeshRenderer);
                foreach (Renderer r in hidden) r.forceRenderingOff = true;
            }
            else
            {
                foreach (Renderer r in hidden) if (r != null) r.forceRenderingOff = false;
                hidden.Clear();
            }
        }

        void OnEnable()
        {
            dirty = true;
            FoliageSystem.RegisterSource(this);
        }

        void OnDisable()
        {
            FoliageSystem.UnregisterSource(this);
            SetAttached(false);
        }

        void OnValidate() { dirty = true; }
    }
}
