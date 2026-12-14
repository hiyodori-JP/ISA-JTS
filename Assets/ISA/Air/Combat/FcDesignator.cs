// Ported from ISA Flight Core (ISA_FC_Designator.c, the laser part of ISA_FC_Network.c). GPL-3.0-or-later.
using ISA.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ISA.Air
{
    public enum DesignatorMode { OFF, RANGE, MARK }

    /// <summary>
    /// 携行レーザー指示器 AN/PEQ-1。手に持ったときにアイポイント(camera)から照射。
    /// MARK: 押すと照射 on/off(0.2 s 毎に光点更新)、RANGE: 1 回測距。最適化: RaycastNonAlloc、GUI は表示中のみ。
    /// </summary>
    public class FcDesignator : MonoBehaviour
    {
        [Tooltip("How far the laser and the range finder reach [m]")] public float reach = 19995f;
        [Tooltip("Pulse code, 1111 to 1788")] public int code = 1688;
        public DesignatorMode mode = DesignatorMode.MARK;
        public bool lastReturn;
        [Range(0, 3)] public int reticleLight;
        public int zoom = 4;
        [Tooltip("At the eye: set by whoever holds it")] public bool raised;
        public Camera eye;
        public int ownerId;

        /// <summary>Sends the spot to the server when not the host (Fish-Net hook)</summary>
        public static System.Action<int, Vector3, int> SendSpot;

        bool down, marking;
        float wait, range = -1f, rangeUntil;
        static readonly RaycastHit[] hits = new RaycastHit[16];
        static Texture2D pixel;

        public float FieldOfView => 50f / zoom;

        public void Zoom(float way) => zoom = way > 0f ? Mathf.Min(zoom + 1, 16) : Mathf.Max(zoom - 1, 4);
        public void CycleMode() => mode = (DesignatorMode)(((int)mode + 1) % 3);
        public void TurnCode(int digit) => code = FcLaser.Turned(code, digit);

        void Update()
        {
            if (!raised || eye == null)
            {
                marking = false;
                rangeUntil = 0f;
                return;
            }
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            bool now = (mouse != null && mouse.leftButton.isPressed) || (kb != null && kb.lKey.isPressed);
            bool pressed = now && !down;
            down = now;
            wait -= Time.deltaTime;
            if (mouse != null)
            {
                float wheel = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(wheel) > 0.01f) Zoom(wheel);
            }
            eye.fieldOfView = FieldOfView;

            float time = FcWorld.Now;
            if (pressed && mode == DesignatorMode.MARK) { marking = !marking; wait = 0f; }
            if (mode != DesignatorMode.MARK) marking = false;
            bool once = pressed && mode == DesignatorMode.RANGE;
            if (once || marking && wait <= 0f)
            {
                range = Measure(out Vector3 point);
                rangeUntil = time + 5f;
                if (marking)
                {
                    wait = 0.2f;
                    if (range >= 0f) Lase(point);
                }
            }
        }

        void Lase(Vector3 point)
        {
            if (FcLaser.TrainAg) return;
            if (SendSpot != null) SendSpot(ownerId, point, code);
            else FcLaser.Server.Put(ownerId, point, code);
        }

        /// <summary>The distance to what is looked at, -1 if nothing sends the pulse back. FIRST takes the first, LAST the farthest solid</summary>
        float Measure(out Vector3 point)
        {
            Transform t = eye.transform;
            point = Vector3.zero;
            int n = Physics.RaycastNonAlloc(t.position, t.forward, hits, reach, FcOrdnance.HitMask, QueryTriggerInteraction.Ignore);
            float best = lastReturn ? -1f : float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (hits[i].transform.IsChildOf(transform.root)) continue;
                float d = hits[i].distance;
                if (lastReturn ? d > best : d < best) best = d;
            }
            // terrain heightmap as the back stop, without needing terrain colliders far away
            float ground = TerrainRange(t.position, t.forward);
            if (ground >= 0f && (best < 0f || best == float.MaxValue || best > ground)) best = ground;
            if (best < 0f || best == float.MaxValue) return -1f;
            point = t.position + t.forward * best;
            return best;
        }

        float TerrainRange(Vector3 from, Vector3 way)
        {
            float step = 25f, before = 0f;
            for (float along = step; along < reach; along += step)
            {
                Vector3 p = from + way * along;
                if (p.y > FcWorld.Surface(p)) { before = along; step = Mathf.Min(step * 1.1f, 200f); continue; }
                float lo = before, hi = along;
                for (int i = 0; i < 10; i++)
                {
                    float m = (lo + hi) * 0.5f;
                    Vector3 b = from + way * m;
                    if (b.y <= FcWorld.Surface(b)) hi = m; else lo = m;
                }
                return hi;
            }
            return -1f;
        }

        /// <summary>The eyepiece: an open cross 0.2 mil thick, and five red figures with the range</summary>
        void OnGUI()
        {
            if (!raised || eye == null || Event.current.type != EventType.Repaint) return;
            if (pixel == null) { pixel = new Texture2D(1, 1); pixel.SetPixel(0, 0, Color.white); pixel.Apply(); }
            float w = Screen.width, h = Screen.height, x = w * 0.5f, y = h * 0.5f;
            float mil = h * 0.5f / Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad) * 0.001f;
            Color c = reticleLight == 1 ? new Color32(0x7A, 0x1C, 0x12, 255) : reticleLight == 2 ? new Color32(0xBC, 0x2A, 0x1A, 255)
                : reticleLight == 3 ? new Color32(0xFF, 0x3A, 0x24, 255) : new Color32(0x0C, 0x0C, 0x0C, 255);
            float thick = Mathf.Max(1.2f, 0.2f * mil);
            GUI.color = c;
            for (int side = -1; side <= 1; side += 2)
            {
                float a = side * 2f * mil, b = side * 14f * mil;
                GUI.DrawTexture(new Rect(x + Mathf.Min(a, b), y - thick * 0.5f, Mathf.Abs(b - a), thick), pixel);
                GUI.DrawTexture(new Rect(x - thick * 0.5f, y + Mathf.Min(a, b), thick, Mathf.Abs(b - a)), pixel);
            }
            if (FcWorld.Now < rangeUntil && mode != DesignatorMode.OFF)
            {
                int metres = range >= 200f ? Mathf.RoundToInt(range / 5f) * 5 : 0;
                GUI.color = new Color32(0xFF, 0x3A, 0x24, 255);
                var style = new GUIStyle(GUI.skin.label) { fontSize = 30, alignment = TextAnchor.MiddleCenter };
                GUI.Label(new Rect(x - 100f, h * 0.74f - 20f, 200f, 40f), metres.ToString("D5"), style);
            }
            GUI.color = Color.white;
        }
    }
}
