// Cockpit head movement ported from ISA Flight Core (ISA_FC_Camera.c). GPL-3.0-or-later.
using UnityEngine;
using UnityEngine.InputSystem;

namespace ISA.Air
{
    /// <summary>
    /// 追いかけるカメラと操縦席の視点(F1 で切り替え)。
    /// 操縦席: マウスで見回す(振り向くと頭が横へ寄り、下を見ると前へ出る)、Alt+マウスで頭の高さ、Alt+ホイールでズーム、J で戻す。
    /// 外: 右ドラッグで見回す、ホイールで距離。
    /// </summary>
    [DefaultExecutionOrder(50)]
    public class ChaseCamera : MonoBehaviour
    {
        const float LEAN = 0.20f, LEAN_FROM = 10f, LEAN_FULL = 110f, NOD = 0.11f, LOW = -0.063f;
        const float PER_PIXEL = 0.12f, SHIFT_PER_PIXEL = 0.0004f, SHIFT_UP = 0.12f, ZOOM_STEP = 1.15f, ZOOM_MOST = 5f;

        public Transform target;
        public float distance = 22f;
        public float height = 5f;
        public Vector3 cockpitEye = new Vector3(0, 2.55f, 4.4f);
        public float smooth = 10f;
        public bool cockpit;
        public float yaw, pitch;
        float shift, zoom = 1f, wide, near;
        AircraftController plane;
        FcPilot pilot;
        Camera cam;

        void LateUpdate()
        {
            if (target == null) return;
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            if (FcControls.Down("view")) { cockpit = !cockpit; yaw = pitch = 0f; FcCockpitCursor.Shut(); }
            Place();
            if (ISA.Core.Controls.Blocked) { mouse = null; kb = null; }
            if (cockpit) Head(mouse, kb);
            else Chase(mouse);
        }

        /// <summary>視点をすぐに置き直す(エディタの撮影にも使う)</summary>
        public void Place()
        {
            if (plane == null || plane.transform != target) { plane = target.GetComponent<AircraftController>(); pilot = null; }
            if (pilot == null && plane != null) pilot = plane.GetComponent<FcPilot>();
            if (cam == null)
            {
                cam = GetComponent<Camera>();
                if (cam != null) { wide = cam.fieldOfView; near = cam.nearClipPlane; }
            }
            if (cockpit) Seat();
            else if (cam != null) { cam.fieldOfView = wide; cam.nearClipPlane = near; }
        }

        void Head(Mouse mouse, Keyboard kb)
        {
            if (mouse != null && !FcCockpitCursor.Out && !FcPilot.Slewing)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Vector2 d = mouse.delta.ReadValue();
                if (FcControls.On("free_look"))
                {
                    float turned = mouse.scroll.ReadValue().y;
                    if (turned != 0f) zoom = Mathf.Clamp(zoom * (turned > 0f ? ZOOM_STEP : 1f / ZOOM_STEP), 1f, ZOOM_MOST);
                    shift = Mathf.Clamp(shift + d.y * SHIFT_PER_PIXEL, -SHIFT_UP, SHIFT_UP);
                }
                else
                {
                    // ズーム中はその分ゆっくり回る
                    yaw = Mathf.Clamp(yaw + d.x * PER_PIXEL / zoom, -180f, 180f);
                    pitch = Mathf.Clamp(pitch - d.y * PER_PIXEL / zoom, -89f, 89f);
                }
            }
            if (FcControls.Down("view_reset")) { yaw = pitch = shift = 0f; zoom = 1f; }
        }

        void Seat()
        {
            float share = Mathf.SmoothStep(0f, 1f, (Mathf.Abs(yaw) - LEAN_FROM) / (LEAN_FULL - LEAN_FROM));
            float back = Mathf.Clamp01((Mathf.Abs(yaw) - 60f) / 90f);
            float down = Mathf.Clamp01((pitch - 20f) / 69f);
            Vector3 eye = plane != null && plane.data != null && plane.data.cockpit != null ? plane.data.cockpit.eye : cockpitEye;
            eye += new Vector3(Mathf.Sign(yaw) * LEAN * share, LOW - 0.03f * down + shift, 0.05f * back + NOD * down);
            Quaternion look = target.rotation * Quaternion.Euler(pitch, yaw, 0f);
            if (FcOpenTrack.Read(out Vector3 head, out Vector3 moved))
            {
                // OpenTrack: マウスの向きに頭の動きを足す(ピッチは上が +)
                look = target.rotation * Quaternion.Euler(pitch - head.x, yaw + head.y, -head.z);
                eye += moved;
            }
            if (pilot != null && pilot.Shake > 0f)
            {
                float s = pilot.Shake;
                look *= Quaternion.Euler(Random.Range(-s, s) * 0.8f, Random.Range(-s, s) * 0.5f, 0f);
                pilot.Shaken(Mathf.MoveTowards(s, 0f, Time.deltaTime * 2.5f));
            }
            transform.SetPositionAndRotation(target.TransformPoint(eye), look);
            if (cam == null) return;
            cam.nearClipPlane = 0.05f;
            cam.fieldOfView = 2f * Mathf.Atan(Mathf.Tan(wide * 0.5f * Mathf.Deg2Rad) / zoom) * Mathf.Rad2Deg;
        }

        void Chase(Mouse mouse)
        {
            if (!FcCockpitCursor.Out && Cursor.lockState == CursorLockMode.Locked) Cursor.lockState = CursorLockMode.None;
            if (mouse != null)
            {
                if (mouse.rightButton.isPressed)
                {
                    Vector2 d = mouse.delta.ReadValue() * 0.15f;
                    yaw += d.x; pitch = Mathf.Clamp(pitch - d.y, -80f, 80f);
                }
                else { yaw = Mathf.Lerp(yaw, 0f, Time.deltaTime * 2f); pitch = Mathf.Lerp(pitch, 0f, Time.deltaTime * 2f); }
                distance = Mathf.Clamp(distance - mouse.scroll.ReadValue().y * 0.01f, 8f, 200f);
            }
            // 機首方位には追従、ロールは半分だけ
            Quaternion follow = Quaternion.Slerp(Quaternion.LookRotation(target.forward, Vector3.up), target.rotation, 0.5f) * Quaternion.Euler(pitch, yaw, 0);
            Vector3 want = target.position - follow * Vector3.forward * distance + follow * Vector3.up * height;
            float k = 1f - Mathf.Exp(-smooth * Time.deltaTime);
            transform.position = Vector3.Lerp(transform.position, want, k);
            if ((transform.position - want).sqrMagnitude > 400f * 400f) transform.position = want;
            transform.rotation = Quaternion.LookRotation(target.position + target.forward * 10f - transform.position, follow * Vector3.up);
        }
    }
}
