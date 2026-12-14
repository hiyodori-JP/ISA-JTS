using UnityEngine;
using UnityEngine.InputSystem;

namespace ISA.Air
{
    /// <summary>歩兵に付ける: 近くの航空機に F で乗る</summary>
    public class FcBoarder : MonoBehaviour
    {
        void Update()
        {
            if (ISA.Core.Controls.Blocked) return;
            var keys = Keyboard.current;
            var pad = Gamepad.current;
            if (!(keys != null && keys.fKey.wasPressedThisFrame || pad != null && pad.buttonWest.wasPressedThisFrame)) return;
            foreach (AircraftController plane in AircraftController.All)
            {
                if (!FcBoarding.CanEnter(plane, transform.position)) continue;
                FcBoarding.Enter(plane, gameObject);
                return;
            }
        }
    }
}
