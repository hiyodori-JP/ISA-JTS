using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Foliage
{
    /// <summary>
    /// 一つのプレハブを、たくさん置く。位置・回転・大きさだけを保存し、一つずつの GameObject は持たない(軽い)。
    /// Flora の Instance Container にあたる。当たり判定は無い(見た目だけ)。
    /// 使い方:
    ///  1. 空のオブジェクトにこれを付け、Prefab に置きたいプレハブを入れる
    ///  2. そのプレハブを、このオブジェクトの子として好きなだけ置く
    ///  3. コンポーネントの右クリックメニュー →「子のプレハブを取り込む」(子は消え、位置だけが残る)
    ///  元に戻すときは「GameObject に戻す」。スクリプトからは AddInstance で足せる。
    /// </summary>
    [ExecuteAlways]
    public class FoliageInstanceContainer : MonoBehaviour, IFoliageInstanceSource
    {
        [Serializable]
        public struct Item
        {
            public Vector3 position;     // このオブジェクトから見た位置
            public Quaternion rotation;
            public Vector3 scale;
        }

        [Tooltip("置くプレハブ")]
        public GameObject prefab;
        [Tooltip("置いた位置・回転・大きさ(このオブジェクトから見た値)")]
        public List<Item> instances = new List<Item>();

        private bool dirty = true;

        public GameObject Template => prefab;
        public bool IsDirty => dirty || transform.hasChanged;

        public void ClearDirty()
        {
            dirty = false;
            transform.hasChanged = false;
        }

        public void CollectMatrices(List<Matrix4x4> roots, List<GameObject> owners)
        {
            Matrix4x4 parent = transform.localToWorldMatrix;
            foreach (Item it in instances)
            {
                roots.Add(parent * Matrix4x4.TRS(it.position, it.rotation, it.scale));
                owners.Add(gameObject);   // クリックすると、このコンテナが選ばれる
            }
        }

        public void SetAttached(bool attached) { }

        /// <summary>一つ足す</summary>
        public void AddInstance(Vector3 position, Quaternion rotation, Vector3 scale, Space space = Space.World)
        {
            if (space == Space.World)
            {
                Matrix4x4 m = transform.worldToLocalMatrix * Matrix4x4.TRS(position, rotation, scale);
                position = m.GetColumn(3);
                rotation = m.rotation;
                scale = m.lossyScale;
            }
            instances.Add(new Item { position = position, rotation = rotation, scale = scale });
            dirty = true;
        }

        public void ClearInstances()
        {
            instances.Clear();
            dirty = true;
        }

        void OnEnable()
        {
            dirty = true;
            FoliageSystem.RegisterSource(this);
        }

        void OnDisable()
        {
            FoliageSystem.UnregisterSource(this);
        }

        void OnValidate() { dirty = true; }

#if UNITY_EDITOR
        [ContextMenu("子のプレハブを取り込む")]
        private void CollectChildren()
        {
            if (prefab == null) { Debug.LogWarning("[Foliage] Prefab が空", this); return; }
            Undo.RecordObject(this, "子のプレハブを取り込む");
            var remove = new List<GameObject>();
            foreach (Transform child in transform)
            {
                GameObject source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(child.gameObject);
                if (source != prefab) continue;
                instances.Add(new Item { position = child.localPosition, rotation = child.localRotation, scale = child.localScale });
                remove.Add(child.gameObject);
            }
            foreach (GameObject g in remove) Undo.DestroyObjectImmediate(g);
            dirty = true;
            Debug.Log($"[Foliage] {remove.Count} 個を取り込んだ(全部で {instances.Count} 個)", this);
        }

        [ContextMenu("GameObject に戻す")]
        private void RestoreChildren()
        {
            if (prefab == null) { Debug.LogWarning("[Foliage] Prefab が空", this); return; }
            Undo.RecordObject(this, "GameObject に戻す");
            foreach (Item it in instances)
            {
                var g = (GameObject)PrefabUtility.InstantiatePrefab(prefab, transform);
                g.transform.localPosition = it.position;
                g.transform.localRotation = it.rotation;
                g.transform.localScale = it.scale;
                Undo.RegisterCreatedObjectUndo(g, "GameObject に戻す");
            }
            instances.Clear();
            dirty = true;
        }
#endif
    }
}
