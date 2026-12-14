// FlightGear F-16 (NikolaiVChr/f16, GPL-2.0-or-later) の計器を、その cockpit.xml の位置に置き、
// 各計器の xml の rotate / translate / textranslate / select のとおりに動かす。
// 置き場所と動きは Resources/FG/Instruments/Instruments.json(f16 の xml から作ったもの)。
using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ISA.Air
{
    public class FcFgInstruments
    {
        [Serializable]
        class Animation
        {
            public string type;
            public string[] objects;
            public string prop;
            public float factor = 1f, offset, min, max, step, scroll;
            public bool hasMin, hasMax, whenOn = true, whenOff = true;
            public float[] ind, dep, axis, centre;
        }

        [Serializable]
        class Instrument
        {
            public string name, model;
            public string[] keep;
            public float raise;
            public float[] origin, x, y, z;
            public Animation[] animations;
        }

        [Serializable]
        class List { public Instrument[] instruments; }

        /// <summary>動く物ひとつ: 根元の座標での元の位置・向きと、親までのずれ</summary>
        class Part
        {
            public Transform t;
            public Vector3 place, parentOffset;
            public Quaternion turn;
            public readonly System.Collections.Generic.List<Animation> moves = new System.Collections.Generic.List<Animation>();
        }

        class Placed
        {
            public GameObject root;
            public readonly System.Collections.Generic.List<Part> parts = new System.Collections.Generic.List<Part>();
            public readonly System.Collections.Generic.List<(Mesh mesh, Vector2[] uv, Animation a)> scrolls = new System.Collections.Generic.List<(Mesh, Vector2[], Animation)>();
            public readonly System.Collections.Generic.List<(GameObject go, Animation a)> selects = new System.Collections.Generic.List<(GameObject, Animation)>();
        }

        public struct Values
        {
            public bool power;
            public float climbFps, alpha, pitch, roll, rpm, ftit, nozzle, oilPsi;
        }

        readonly System.Collections.Generic.List<Placed> placed = new System.Collections.Generic.List<Placed>();
        readonly System.Collections.Generic.List<Mesh> meshes = new System.Collections.Generic.List<Mesh>();

        public bool IsValid => placed.Count > 0;

        public FcFgInstruments(Transform owner, Vector3 eyeLocal)
        {
            var text = Resources.Load<TextAsset>("FG/Instruments/Instruments");
            if (text == null) return;
            List list = JsonUtility.FromJson<List>(text.text);
            if (list?.instruments == null) return;
            foreach (Instrument ins in list.instruments)
            {
                var prefab = Resources.Load<GameObject>(ins.model);
                if (prefab == null) continue;
                var p = new Placed { root = Object.Instantiate(prefab) };
                p.root.name = "FG_" + ins.name;
                Transform root = p.root.transform;
                Vector3 origin = V(ins.origin);
                Vector3 lift = (eyeLocal - origin).normalized * ins.raise;
                root.SetParent(owner, false);
                root.localPosition = origin + lift;
                root.localRotation = Quaternion.LookRotation(V(ins.z), V(ins.y));
                if (ins.keep != null && ins.keep.Length > 0) Prune(root, ins.keep);
                var parts = new Dictionary<Transform, Part>();
                foreach (Animation a in ins.animations)
                    foreach (string name in a.objects)
                    {
                        Transform t = Find(root, name);
                        if (t == null || !t.gameObject.activeSelf) continue;
                        switch (a.type)
                        {
                            case "select": p.selects.Add((t.gameObject, a)); break;
                            case "textranslate":
                                foreach (MeshFilter f in t.GetComponentsInChildren<MeshFilter>(true))
                                {
                                    Mesh mesh = Object.Instantiate(f.sharedMesh);
                                    meshes.Add(mesh);
                                    f.sharedMesh = mesh;
                                    p.scrolls.Add((mesh, mesh.uv, a));
                                }
                                break;
                            default:
                                if (!parts.TryGetValue(t, out Part part))
                                {
                                    part = new Part { t = t, turn = t.localRotation };
                                    part.parentOffset = RootPosition(root, t.parent);
                                    part.place = part.parentOffset + t.localPosition;
                                    parts.Add(t, part);
                                    p.parts.Add(part);
                                }
                                part.moves.Add(a);
                                break;
                        }
                    }
                placed.Add(p);
            }
        }

        public void Pose(Values v)
        {
            foreach (Placed p in placed)
            {
                foreach (Part part in p.parts)
                {
                    Quaternion q = Quaternion.identity;
                    Vector3 shift = Vector3.zero;
                    foreach (Animation a in part.moves)
                    {
                        if (!(v.power ? a.whenOn : a.whenOff)) continue;
                        float amount = Amount(a, Input(a.prop, v));
                        Vector3 axis = V(a.axis);
                        Quaternion qa;
                        Vector3 ta;
                        if (a.type == "rotate")
                        {
                            qa = Quaternion.AngleAxis(-amount, axis);   // FlightGear の右手系から鏡写し
                            Vector3 c = V(a.centre);
                            ta = c - qa * c;
                        }
                        else { qa = Quaternion.identity; ta = axis * amount; }
                        // 先の動きが外側: 合わせて p' = q (qa p + ta) + shift
                        shift = q * ta + shift;
                        q = q * qa;
                    }
                    part.t.localPosition = q * part.place + shift - part.parentOffset;
                    part.t.localRotation = q * part.turn;
                }
                foreach (var (mesh, uv, a) in p.scrolls)
                {
                    float amount = (v.power ? a.whenOn : a.whenOff) ? Amount(a, Input(a.prop, v)) : 0f;
                    Vector2 d = new Vector2(a.axis[0], a.axis[1]) * amount;
                    var moved = new Vector2[uv.Length];
                    for (int i = 0; i < uv.Length; i++) moved[i] = uv[i] + d;
                    mesh.uv = moved;
                }
                foreach (var (go, a) in p.selects) go.SetActive(v.power ? a.whenOn : a.whenOff);
            }
        }

        static float Amount(Animation a, float value)
        {
            float amount;
            if (a.ind != null && a.ind.Length > 1) amount = Table(a.ind, a.dep, value);
            else if (a.type == "textranslate")
                amount = ((a.step > 0f ? Step(value, a.step, a.scroll) : value) + a.offset) * a.factor;
            else amount = value * a.factor + a.offset;
            if (a.hasMin) amount = Mathf.Max(amount, a.min);
            if (a.hasMax) amount = Mathf.Min(amount, a.max);
            return amount;
        }

        static float Input(string prop, Values v)
        {
            switch (prop)
            {
                case "f16/avionics/vvi-indicated-speed-fps": return v.climbFps;
                case "fdm/jsbsim/fcs/fly-by-wire/pitch/alpha-indicated": return v.alpha;
                case "instrumentation/attitude-indicator[2]/indicated-pitch-deg": return v.pitch;
                case "instrumentation/attitude-indicator[2]/indicated-roll-deg": return v.roll;
                case "engines/engine[0]/oil-pressure-psi": return v.oilPsi;
                case "engines/engine[0]/n2": return v.rpm;
                case "engines/engine[0]/ftit-degc": return v.ftit;
                case "engines/engine[0]/nozzle-pos-norm-lag": return v.nozzle;
            }
            return 0f;
        }

        static float Table(float[] ind, float[] dep, float x)
        {
            if (x <= ind[0]) return dep[0];
            for (int i = 1; i < ind.Length; i++)
                if (x <= ind[i]) return Mathf.Lerp(dep[i - 1], dep[i], (x - ind[i - 1]) / (ind[i] - ind[i - 1]));
            return dep[dep.Length - 1];
        }

        static float Step(float value, float step, float scroll)
        {
            float stepped = step * Mathf.Floor(value / step);
            float remainder = value - stepped;
            if (scroll > 0f && remainder > step - scroll) stepped += (scroll - step + remainder) / scroll * step;
            return stepped;
        }

        /// <summary>名前が keep のどれかで始まる物(とその中身)だけ残す</summary>
        static bool Prune(Transform t, string[] keep)
        {
            foreach (string k in keep) if (t.name.StartsWith(k)) return true;
            bool any = false;
            foreach (Transform c in t) any |= Prune(c, keep);
            if (!any && t.parent != null && t.GetComponent<MeshRenderer>() != null) t.gameObject.SetActive(false);
            else if (!any && t.parent != null) t.gameObject.SetActive(false);
            return any;
        }

        public void Delete()
        {
            foreach (Placed p in placed) if (p.root != null) { p.root.transform.SetParent(null, false); Object.Destroy(p.root); }
            placed.Clear();
            foreach (Mesh m in meshes) if (m != null) Object.Destroy(m);
            meshes.Clear();
        }

        static Vector3 V(float[] a) => a == null || a.Length < 3 ? Vector3.zero : new Vector3(a[0], a[1], a[2]);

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
    }
}
