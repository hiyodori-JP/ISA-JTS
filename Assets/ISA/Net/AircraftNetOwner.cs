using FishNet.Object;
using ISA.Air;

namespace ISA.Net
{
    /// <summary>航空機の計算は所有者だけが行う(他の人は NetworkTransform で受け取る)</summary>
    public class AircraftNetOwner : NetworkBehaviour
    {
        AircraftController aircraft;

        void Awake() => aircraft = GetComponent<AircraftController>();

        public override void OnStartClient() => Apply();
        public override void OnOwnershipClient(FishNet.Connection.NetworkConnection prev) => Apply();
        public override void OnStartServer() => Apply();

        void Apply()
        {
            if (aircraft == null) return;
            bool mine = IsOwner || (IsServerInitialized && !Owner.IsValid);
            aircraft.simulate = mine;
            aircraft.playerInput = IsOwner && aircraft.occupant != null;   // 乗るまでは操縦しない
            var e = GetComponent<ISA.Core.WorldEntity>();
            if (e != null) e.SetPlayer(IsOwner);
        }
    }
}
