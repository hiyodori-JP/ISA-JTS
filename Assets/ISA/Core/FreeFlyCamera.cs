using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ISA.Core
{
    /// <summary>
    /// 確認用の自由飛行カメラ。右ドラッグで向き、WASD/QE で移動、Shift で加速、ホイールで速さ。
    /// 画面左上にワールド座標・原点を出す。
    /// </summary>
    public class FreeFlyCamera : MonoBehaviour
    {
        public float speed = 200f;
        public float boost = 10f;
        public float lookSensitivity = 0.15f;
        float yaw, pitch;

        void Start()
        {
            Vector3 e = transform.eulerAngles;
            yaw = e.y; pitch = e.x > 180 ? e.x - 360 : e.x;
        }

        void Update()
        {
            var kb = Keyboard.current; var mouse = Mouse.current;
            if (kb == null || mouse == null) return;
            if (mouse.rightButton.isPressed)
            {
                Vector2 d = mouse.delta.ReadValue() * lookSensitivity;
                yaw += d.x; pitch = Mathf.Clamp(pitch - d.y, -89f, 89f);
                transform.rotation = Quaternion.Euler(pitch, yaw, 0);
            }
            float scroll = mouse.scroll.ReadValue().y;
            if (scroll != 0) speed = Mathf.Clamp(speed * (scroll > 0 ? 1.25f : 0.8f), 5f, 5000f);

            Vector3 m = Vector3.zero;
            if (kb.wKey.isPressed) m += Vector3.forward;
            if (kb.sKey.isPressed) m += Vector3.back;
            if (kb.dKey.isPressed) m += Vector3.right;
            if (kb.aKey.isPressed) m += Vector3.left;
            if (kb.eKey.isPressed) m += Vector3.up;
            if (kb.qKey.isPressed) m += Vector3.down;
            float s = speed * (kb.leftShiftKey.isPressed ? boost : 1f);
            transform.Translate(m * (s * Time.unscaledDeltaTime), Space.Self);
        }

        void OnGUI()
        {
            double3 w = WorldSpace.ToWorld(transform.position);
            GUI.Label(new Rect(10, 10, 600, 60),
                $"World E {w.x / 1000:F2} km  N {w.z / 1000:F2} km  Alt {w.y:F0} m   speed {speed:F0} m/s\n" +
                $"Origin {WorldSpace.Origin.x / 1000:F1}, {WorldSpace.Origin.y:F0}, {WorldSpace.Origin.z / 1000:F1} km   local {transform.position}");
        }
    }
}
