using FishNet.Managing;
using UnityEngine;

namespace ISA.Net
{
    /// <summary>
    /// ネットワークの基本設定。サーバーの tick = 30Hz(航空機の物理は所有者が 60Hz で計算し、30Hz で送る)。
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class NetBootstrap : MonoBehaviour
    {
        public ushort tickRate = 30;
        [Tooltip("所有者側の物理の頻度(航空機)")]
        public int physicsRate = 60;

        void Awake()
        {
            var nm = GetComponent<NetworkManager>();
            nm.TimeManager.SetTickRate(tickRate);
            Time.fixedDeltaTime = 1f / physicsRate;
        }
    }
}
