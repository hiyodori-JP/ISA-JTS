// Ported from ISA Flight Core (ISA_FC_Switches.c). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>
    /// 操縦席のスイッチ・ノブ・ボタン。ポインター下のものを輪で示して名前を出し、クリックで操作する。
    /// 最適化: id → index は辞書、場所の文字列分割はキャッシュ、モデルはプール(FcModels)。
    /// </summary>
    public class FcSwitches
    {
        const float LEAST = 11f;
        readonly AircraftController plane;
        readonly CockpitData data;
        readonly GameObject[] models;
        readonly Dictionary<string, int> index = new Dictionary<string, int>();
        readonly string[][] places;
        readonly HashSet<int> back = new HashSet<int>();
        float pressed;
        int pushed = -1;
        bool fromEye;
        Vector3 eye, eyeRight, eyeUp, eyeAhead;
        float focal;

        public int Count => data.switches.Count;
        List<int> States => plane.SwitchStates;

        public FcSwitches(AircraftController plane, CockpitData data)
        {
            this.plane = plane;
            this.data = data;
            int n = data.switches.Count;
            models = new GameObject[n];
            places = new string[n][];
            if (States.Count != n)
            {
                States.Clear();
                foreach (var first in data.switches) States.Add(first.start);
            }
            for (int i = 0; i < n; i++)
            {
                SwitchData s = data.switches[i];
                index[s.id] = i;
                places[i] = string.IsNullOrEmpty(s.places) ? System.Array.Empty<string>() : s.places.Split('|');
                string prefab = string.IsNullOrEmpty(s.model) ? Prefab((SwitchKind)s.kind) : s.model;
                if (string.IsNullOrEmpty(prefab) || !FcModels.Has(prefab)) continue;
                models[i] = FcModels.Spawn(prefab, plane.transform, Vector3.zero, Quaternion.identity);
                Turn(i);
            }
        }

        string Prefab(SwitchKind kind)
        {
            switch (kind)
            {
                case SwitchKind.Toggle: return data.toggle;
                case SwitchKind.Knob: return data.knob;
                case SwitchKind.Handle: return data.handle;
                case SwitchKind.Guard: return data.guard;
            }
            return null;
        }

        /// <summary>Puts the model of a switch where its state says</summary>
        void Turn(int i)
        {
            GameObject model = models[i];
            if (model == null) return;
            SwitchData d = data.switches[i];
            int state = States[i];
            if (!string.IsNullOrEmpty(d.model))
            {
                if ((SwitchKind)d.kind == SwitchKind.Button) state = i == pushed ? 1 : 0;
                Pose(model.transform, d, state);
                return;
            }
            float turn;
            if ((SwitchKind)d.kind == SwitchKind.Knob) turn = (state - (d.positions - 1) * 0.5f) * 50f;
            else if ((SwitchKind)d.kind == SwitchKind.Handle) turn = state == 0 ? 45f : -5f;
            else turn = (state / Mathf.Max(1f, d.positions - 1) - 0.5f) * 52f;
            float c = Mathf.Cos(turn * Mathf.Deg2Rad), s = Mathf.Sin(turn * Mathf.Deg2Rad);
            Vector3 up = d.up.normalized, on = d.on.normalized;
            Vector3 right = Vector3.Cross(up, on);
            Vector3 y, z;
            if ((SwitchKind)d.kind == SwitchKind.Knob) { y = up; z = on * c + right * s; }
            else { y = up * c + on * s; z = on * c - up * s; }
            model.transform.SetLocalPositionAndRotation(d.position, Quaternion.LookRotation(z, y));
        }

        /// <summary>Its own model: turned about the axis through the pivot and slid along it</summary>
        static void Pose(Transform model, SwitchData d, int state)
        {
            float turn = d.turns != null && d.turns.Count > 0 ? d.turns[Mathf.Clamp(state, 0, d.turns.Count - 1)] : 0f;
            float slide = d.slides != null && d.slides.Count > 0 ? d.slides[Mathf.Clamp(state, 0, d.slides.Count - 1)] : 0f;
            Vector3 a = d.axis.normalized;
            // Enfusion's rows turn by -turn about a in Unity's handedness
            Quaternion q = Quaternion.AngleAxis(-turn, a);
            model.SetLocalPositionAndRotation(d.pivot + a * slide, q);
        }

        public void SetEye(bool own, Vector3 e, Vector3 right, Vector3 up, Vector3 ahead)
        {
            fromEye = own; eye = e; eyeRight = right; eyeUp = up; eyeAhead = ahead;
        }

        /// <summary>Where a switch is on the screen (GUI pixels, y down) and how large. False when behind the eye</summary>
        bool OnScreen(Camera cam, SwitchData d, int i, out float x, out float y, out float size)
        {
            x = y = size = 0f;
            if (d.radius <= 0f) return false;
            Vector3 where = Where(d);
            if (!fromEye)
            {
                Vector3 at = plane.transform.TransformPoint(where);
                Vector3 seen = cam.WorldToScreenPoint(at);
                Vector3 edge = cam.WorldToScreenPoint(at + cam.transform.right * d.radius);
                x = seen.x; y = FcCanvas.ScreenHeight - seen.y;
                size = Mathf.Max(LEAST, Vector2.Distance(seen, edge));
                return seen.z > 0f;
            }
            Vector3 way = where - eye;
            float depth = Vector3.Dot(way, eyeAhead);
            if (depth < 0.05f) return false;
            x = FcCanvas.ScreenWidth * 0.5f + focal * Vector3.Dot(way, eyeRight) / depth;
            y = FcCanvas.ScreenHeight * 0.5f - focal * Vector3.Dot(way, eyeUp) / depth;
            size = Mathf.Max(LEAST, focal * d.radius / depth);
            return true;
        }

        /// <summary>The switch nearest the pointer (GUI pixels) among those it is on, -1 none</summary>
        public int Pick(Camera cam, float x, float y)
        {
            focal = FcCanvas.ScreenHeight * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            int best = -1;
            float nearest = 1f;
            for (int i = 0; i < data.switches.Count; i++)
            {
                if (!OnScreen(cam, data.switches[i], i, out float sx, out float sy, out float size)) continue;
                float part = Mathf.Sqrt((sx - x) * (sx - x) + (sy - y) * (sy - y)) / size;
                if (part >= nearest) continue;
                nearest = part;
                best = i;
            }
            return best;
        }

        /// <summary>Where a switch is now: those on the throttle go with it</summary>
        Vector3 Where(SwitchData d)
        {
            HandsData hands = plane.data.hands;
            if (hands == null || d.id != "SPD_BRK" && !d.id.StartsWith("THR_")) return d.position;
            float lever = FcEngine.Lever(plane.State, plane.Inputs.throttle);
            float angle = (lever - 0.5f) * hands.throttleSwing * Mathf.Deg2Rad;
            Vector3 arm = d.position - hands.throttleAxle;
            return hands.throttleAxle + new Vector3(arm.x, arm.y * Mathf.Cos(angle) - arm.z * Mathf.Sin(angle), arm.z * Mathf.Cos(angle) + arm.y * Mathf.Sin(angle));
        }

        /// <summary>Works the switch: way +1 up or clockwise, -1 the other way, 0 the button. Returns its new state</summary>
        public int Work(int i, int way)
        {
            SwitchData d = data.switches[i];
            pressed = Time.time + 0.15f;
            if ((SwitchKind)d.kind == SwitchKind.Button)
            {
                int was = pushed;
                pushed = i;
                if (was >= 0 && was != i) Turn(was);
                Turn(i);
                return States[i];
            }
            int count = Mathf.Max(2, d.positions);
            if (way == 0 && count == 2) States[i] = 1 - States[i];
            else if ((SwitchKind)d.kind == SwitchKind.Knob && d.id.StartsWith("EHSI_")) States[i] = (States[i] + way + count) % count;
            else
            {
                if (way == 0)
                {
                    if (States[i] >= count - 1) back.Add(i);
                    else if (States[i] <= 0) back.Remove(i);
                    way = back.Contains(i) ? -1 : 1;
                }
                States[i] = Mathf.Clamp(States[i] + way, 0, count - 1);
            }
            Turn(i);
            return States[i];
        }

        /// <summary>Brings a switch to what the aircraft says</summary>
        public void Follow(string id, int state)
        {
            int i = Find(id);
            if (i < 0 || States[i] == state) return;
            States[i] = state;
            Turn(i);
        }

        public int Find(string id) => id != null && index.TryGetValue(id, out int i) ? i : -1;

        public int State(string id, int otherwise)
        {
            int i = Find(id);
            return i < 0 ? otherwise : States[i];
        }

        public bool Knob(int i)
        {
            string id = Id(i);
            return (SwitchKind)data.switches[i].kind == SwitchKind.Knob || id.StartsWith("WHEEL_")
                || id.StartsWith("MFD") && id.IndexOf("_BRT") > 0 || id == "THR_DGFT" || id == "THR_ANT";
        }

        public bool Turns(int i) => Knob(i) || (SwitchKind)data.switches[i].kind != SwitchKind.Button;
        public string Id(int i) => data.switches[i].id;

        static Texture2D dot;
        static GUIStyle label;

        /// <summary>Rings and names the switch under the pointer. Call from OnGUI (Repaint)</summary>
        public void Draw(Camera cam, int i, bool aimDot, float x, float y)
        {
            if (pushed >= 0 && Time.time >= pressed)
            {
                int p = pushed;
                pushed = -1;
                Turn(p);
            }
            if (i < 0 || Event.current.type != EventType.Repaint) return;
            SwitchData d = data.switches[i];
            if (!OnScreen(cam, d, i, out float sx, out float sy, out float radius)) return;
            Color colour = Time.time < pressed ? new Color32(0x40, 0xFF, 0x60, 0xFF) : new Color32(0xE8, 0xF0, 0xE8, 0xFF);
            Ring(sx, sy, radius, colour);
            string words = d.name;
            int state = States[i];
            if (state >= 0 && state < places[i].Length) words = d.name + " : " + places[i][state];
            if (label == null) label = new GUIStyle(GUI.skin.label) { fontSize = 15 };
            GUI.color = colour;
            GUI.Label(new Rect(sx + radius + 6f, sy - radius - 6f - 18f, 400f, 24f), words, label);
            if (aimDot) Ring(x, y, 2f, colour);
            GUI.color = Color.white;
        }

        static void Ring(float x, float y, float r, Color c)
        {
            if (dot == null) { dot = new Texture2D(1, 1); dot.SetPixel(0, 0, Color.white); dot.Apply(); }
            GUI.color = c;
            for (int k = 0; k < 20; k++)
            {
                float a = k * 18f * Mathf.Deg2Rad;
                GUI.DrawTexture(new Rect(x + Mathf.Cos(a) * r - 1f, y + Mathf.Sin(a) * r - 1f, 2f, 2f), dot);
            }
        }

        public void Delete()
        {
            for (int i = 0; i < models.Length; i++)
            {
                if (models[i] != null) FcModels.Release(models[i]);
                models[i] = null;
            }
        }
    }
}
