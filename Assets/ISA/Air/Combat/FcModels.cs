// Model lookup for the ported ISA Flight Core: Enfusion prefab paths (".../ISA_FC_Missile_AIM120C.et") to imported FBX.
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>
    /// 原作のプレハブのパス → 取り込んだ FBX。エディタの「ISA/Air/Build Model Registry」が Resources/FcModels.asset を作る。
    /// 出し入れの多い物(ミサイル・爆弾)は使い回す(Instantiate/Destroy を減らす)。
    /// </summary>
    public class FcModels : ScriptableObject
    {
        public List<string> keys = new List<string>();
        public List<GameObject> models = new List<GameObject>();

        static FcModels instance;
        static Dictionary<string, GameObject> byKey;
        static readonly Dictionary<string, string> keyOfPath = new Dictionary<string, string>();
        static readonly Dictionary<string, Stack<GameObject>> pool = new Dictionary<string, Stack<GameObject>>();
        static Transform poolRoot;

        /// <summary>"Prefabs/.../ISA_FC_Missile_AIM120C.et" → "aim120c"; "AIM-120C" → "aim120c"</summary>
        public static string Key(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            if (keyOfPath.TryGetValue(path, out string k)) return k;
            int slash = path.LastIndexOfAny(new[] { '/', '\\' });
            string name = slash >= 0 ? path.Substring(slash + 1) : path;
            if (name.EndsWith(".et") || name.EndsWith(".fbx")) name = name.Substring(0, name.LastIndexOf('.'));
            name = name.Replace("ISA_FC_", "").Replace("Missile_", "");
            var sb = new StringBuilder(name.Length);
            foreach (char c in name) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return keyOfPath[path] = sb.ToString();
        }

        static void Ensure()
        {
            if (byKey != null) return;
            byKey = new Dictionary<string, GameObject>();
            instance = Resources.Load<FcModels>("FcModels");
            if (instance == null) return;
            for (int i = 0; i < instance.keys.Count && i < instance.models.Count; i++)
                if (instance.models[i] != null) byKey[instance.keys[i]] = instance.models[i];
        }

        public static GameObject Prefab(string path)
        {
            Ensure();
            return byKey.TryGetValue(Key(path), out GameObject g) ? g : null;
        }

        public static bool Has(string path) => Prefab(path) != null;

        /// <summary>A model hung on parent (or loose), placed in its own space. null if there is none</summary>
        /// <summary>原作の FBX は前後が逆(-Z が機首)で取り込まれるので、Y 軸で半回転させて +Z を前にする</summary>
        public static void FaceForward(Transform model)
        {
            Quaternion half = Quaternion.Euler(0f, 180f, 0f);
            model.SetLocalPositionAndRotation(half * model.localPosition, half * model.localRotation);
        }

        public static GameObject Spawn(string path, Transform parent, Vector3 localPosition, Quaternion localRotation)
        {
            string key = Key(path);
            GameObject made = null;
            if (pool.TryGetValue(key, out var stack))
                while (stack.Count > 0 && made == null) made = stack.Pop();
            if (made == null)
            {
                GameObject prefab = Prefab(path);
                if (prefab == null) return null;
                // FBX の根は取り込み時の回転・拡大を持つので、入れ物をかぶせて外から姿勢を決める
                made = new GameObject(key);
                FaceForward(Object.Instantiate(prefab, made.transform, false).transform);
                foreach (var c in made.GetComponentsInChildren<Collider>()) Object.Destroy(c);
            }
            made.transform.SetParent(parent, false);
            made.transform.SetLocalPositionAndRotation(localPosition, localRotation);
            made.SetActive(true);
            return made;
        }

        /// <summary>Back to the pool instead of destroyed</summary>
        public static void Release(GameObject made)
        {
            if (made == null) return;
            if (!made.scene.isLoaded) return;        // シーンを閉じている最中は、いっしょに消える
            if (poolRoot == null)
            {
                poolRoot = new GameObject("FcModelPool").transform;
                Object.DontDestroyOnLoad(poolRoot.gameObject);
            }
            made.SetActive(false);
            made.transform.SetParent(poolRoot, false);
            if (!pool.TryGetValue(made.name, out var stack)) pool[made.name] = stack = new Stack<GameObject>();
            if (stack.Count < 32) stack.Push(made); else Object.Destroy(made);
        }
    }
}
