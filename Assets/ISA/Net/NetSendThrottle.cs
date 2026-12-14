using FishNet.Component.Transforming;
using FishNet.Connection;
using FishNet.Object;
using ISA.Core;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.Net
{
    /// <summary>
    /// 送る頻度の間引き(サーバー)。いちばん近い見ている人までの距離で、NetworkTransform の送信間隔(tick 数)を変える。
    /// 近い物は毎 tick、遠い物ほどまばらに送る(受け取る側は補間するので、なめらかに見える)。
    /// </summary>
    public class NetSendThrottle : NetworkBehaviour
    {
        [System.Serializable]
        public struct Band { public float distance; [Range(1, 30)] public byte interval; }

        public Band[] bands =
        {
            new Band { distance = 500f, interval = 1 },
            new Band { distance = 2000f, interval = 2 },
            new Band { distance = 8000f, interval = 4 },
            new Band { distance = 20000f, interval = 8 },
            new Band { distance = float.MaxValue, interval = 15 },
        };
        [Tooltip("判定の間隔(秒)")]
        public float evaluateInterval = 0.5f;

        NetworkTransform netTransform;
        WorldEntity self;
        byte current;
        float timer;

        public byte CurrentInterval => current;

        void Awake()
        {
            netTransform = GetComponent<NetworkTransform>();
            self = GetComponent<WorldEntity>();
            timer = UnityEngine.Random.value * evaluateInterval;
        }

        void Update()
        {
            if (!IsServerInitialized || netTransform == null) return;
            timer -= Time.unscaledDeltaTime;
            if (timer > 0f) return;
            timer = evaluateInterval;

            double3 here = self != null ? self.WorldPosition : WorldSpace.ToWorld(transform.position);
            double best = double.MaxValue;
            foreach (NetworkConnection c in Observers)
            {
                foreach (NetworkObject nob in c.Objects)
                {
                    if (nob == NetworkObject) { best = 0; break; }
                    WorldEntity v = nob.GetComponentInParent<WorldEntity>();
                    double3 there = v != null ? v.WorldPosition : WorldSpace.ToWorld(nob.transform.position);
                    best = math.min(best, math.distance(here, there));
                }
            }
            byte interval = bands[bands.Length - 1].interval;
            foreach (Band b in bands) if (best <= b.distance) { interval = b.interval; break; }
            if (interval != current)
            {
                current = interval;
                netTransform.SetInterval(interval);
            }
        }
    }
}
