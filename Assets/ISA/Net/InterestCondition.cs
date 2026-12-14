using FishNet.Connection;
using FishNet.Object;
using FishNet.Observing;
using ISA.Core;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.Net
{
    /// <summary>
    /// 同期範囲。見る側(接続の持つ物)と見られる側(この物)の種類で、届く距離が変わる。
    /// 歩兵 2km / 車両 5km / 航空機 40km。航空機に乗っている人は、地上の物を遠くまで見る。
    /// 位置はワールド座標(double)で比べる(サーバーのゾーン別物理空間・クライアントの浮動原点でも正しい)。
    /// </summary>
    [CreateAssetMenu(menuName = "ISA/Net/Interest Condition", fileName = "InterestCondition")]
    public class InterestCondition : ObserverCondition
    {
        [Header("見られる側の種類ごとの距離(m)")]
        public float infantry = 2000f;
        public float groundVehicle = 5000f;
        public float aircraft = 40000f;
        public float munition = 8000f;
        public float staticObject = 5000f;

        [Header("航空機から見るとき")]
        [Tooltip("航空機に乗っている人が、地上の物(歩兵・車両・建物)を見る距離")]
        public float fromAircraftGround = 10000f;

        [Range(0f, 0.5f)] public float hidePercent = 0.1f;

        WorldEntity self;

        public override void Initialize(NetworkObject networkObject)
        {
            base.Initialize(networkObject);
            self = networkObject.GetComponentInParent<WorldEntity>();
        }

        public float RangeFor(EntityCategory target, EntityCategory viewer)
        {
            float r = target switch
            {
                EntityCategory.Infantry => infantry,
                EntityCategory.GroundVehicle => groundVehicle,
                EntityCategory.Aircraft => aircraft,
                EntityCategory.Munition => munition,
                _ => staticObject,
            };
            if (viewer == EntityCategory.Aircraft && target != EntityCategory.Aircraft && target != EntityCategory.Munition)
                r = Mathf.Max(r, fromAircraftGround);
            return r;
        }

        public override bool ConditionMet(NetworkConnection connection, bool currentlyAdded, out bool notProcessed)
        {
            notProcessed = false;
            double3 here = self != null ? self.WorldPosition : WorldSpace.ToWorld(NetworkObject.transform.position);
            EntityCategory cat = self != null ? self.category : EntityCategory.Static;
            float k = currentlyAdded ? 1f + hidePercent : 1f;
            foreach (NetworkObject nob in connection.Objects)
            {
                if (nob == NetworkObject) return true;   // 自分の物
                WorldEntity v = nob.GetComponentInParent<WorldEntity>();
                double3 there = v != null ? v.WorldPosition : WorldSpace.ToWorld(nob.transform.position);
                float r = RangeFor(cat, v != null ? v.category : EntityCategory.Infantry) * k;
                if (math.distancesq(here, there) <= (double)r * r) return true;
            }
            return false;
        }

        public override ObserverConditionType GetConditionType() => ObserverConditionType.Timed;
    }
}
