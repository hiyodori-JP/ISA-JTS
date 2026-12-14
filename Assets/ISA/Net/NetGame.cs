using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Managing.Server;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using FishNet.Transporting;
using ISA.Air;
using ISA.Core;
using ISA.World;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.Net
{
    /// <summary>対戦の参加者(全員に配る)</summary>
    public struct NetPlayer
    {
        public int id;
        public string name;
        public byte team;          // 0 未選択、1 青、2 赤
        public string airfield;    // 出た空港(ICAO)
        public bool alive;
        public int kills, deaths;
    }

    /// <summary>
    /// 対戦の進行(サーバーが決める)。参加者の一覧・チーム・空港の選択・スポーン・死亡とリスポーン。
    /// サーバーが始まると NetLauncher がこのプレハブを出す。
    /// </summary>
    public class NetGame : NetworkBehaviour
    {
        public const int PROTOCOL = 1;
        public static string Version => Application.version + "/" + PROTOCOL;

        public static NetGame Instance { get; private set; }

        [Tooltip("機体(NetworkObject 付き)")] public NetworkObject aircraftPrefab;
        [Tooltip("歩兵(NetworkObject 付き)")] public NetworkObject infantryPrefab;
        [Tooltip("墜落してから消すまで(秒)")] public float wreckSeconds = 4f;

        public readonly SyncList<NetPlayer> Players = new SyncList<NetPlayer>();

        /// <summary>自分がスポーンした(機体, 歩兵)。クライアント</summary>
        public static event System.Action<AircraftController, GameObject> Spawned;
        /// <summary>自分が死んだ(理由)。クライアント</summary>
        public static event System.Action<string> Died;
        /// <summary>サーバーに断られた(理由)。クライアント</summary>
        public static event System.Action<string> Refused;

        class Owned { public NetworkObject aircraft, infantry; }
        readonly Dictionary<int, Owned> owned = new Dictionary<int, Owned>();

        public override void OnStartNetwork() => Instance = this;
        public override void OnStopNetwork() { if (Instance == this) Instance = null; }

        public override void OnStartServer()
        {
            ServerManager.OnRemoteConnectionState += OnConnection;
            FcCombat.Destroyed += OnDestroyed;
        }

        public override void OnStopServer()
        {
            ServerManager.OnRemoteConnectionState -= OnConnection;
            FcCombat.Destroyed -= OnDestroyed;
        }

        public override void OnStartClient()
        {
            Debug.Log("[NET] game object on client");
            Hello(PlayerPrefs.GetString("ISA.Name", "Pilot"), Version);
        }

        public int Find(int id)
        {
            for (int i = 0; i < Players.Count; i++) if (Players[i].id == id) return i;
            return -1;
        }

        public NetPlayer? Me
        {
            get
            {
                if (!ClientManager.Started || ClientManager.Connection == null) return null;
                int i = Find(ClientManager.Connection.ClientId);
                return i >= 0 ? Players[i] : (NetPlayer?)null;
            }
        }

        // ------------------------------------------------------------------ server

        void OnConnection(NetworkConnection conn, RemoteConnectionStateArgs args)
        {
            if (args.ConnectionState != RemoteConnectionState.Stopped) return;
            Clear(conn.ClientId);
            int i = Find(conn.ClientId);
            if (i >= 0) Players.RemoveAt(i);
        }

        [ServerRpc(RequireOwnership = false)]
        void Hello(string name, string version, NetworkConnection sender = null)
        {
            if (version != Version)
            {
                TargetRefused(sender, $"バージョンが違います(サーバー {Version}、あなた {version})");
                sender.Disconnect(false);
                return;
            }
            name = string.IsNullOrWhiteSpace(name) ? "Pilot" : name.Trim();
            if (name.Length > 24) name = name.Substring(0, 24);
            int i = Find(sender.ClientId);
            var p = i >= 0 ? Players[i] : new NetPlayer { id = sender.ClientId };
            p.name = name;
            if (i >= 0) Players[i] = p; else Players.Add(p);
            Debug.Log($"[NET] {name} joined (client {sender.ClientId})");
        }

        [ServerRpc(RequireOwnership = false)]
        public void ChooseTeam(byte team, NetworkConnection sender = null)
        {
            int i = Find(sender.ClientId);
            if (i < 0 || team < 1 || team > 2) return;
            var p = Players[i];
            if (p.team == team) return;
            if (p.alive) { Clear(sender.ClientId); p.alive = false; }
            p.team = team;
            Players[i] = p;
            Debug.Log($"[NET] {p.name} is on team {team}");
        }

        /// <summary>空港を選んで出る(すでに出ていれば、今の機体と体を消して出直す = リスポーン)</summary>
        [ServerRpc(RequireOwnership = false)]
        public void RequestSpawn(string icao, NetworkConnection sender = null)
        {
            int i = Find(sender.ClientId);
            if (i < 0) return;
            var p = Players[i];
            Airfield field = Airfield.Find(icao);
            if (field == null || p.team == 0)
            {
                TargetRefused(sender, "その空港からは出られません");
                return;
            }
            Clear(sender.ClientId);
            int slot = FreeSlot(field);
            field.Parking(slot, out double3 world, out Quaternion rot);

            NetworkObject jet = Instantiate(aircraftPrefab, WorldSpace.ToLocal(world), rot);
            var plane = jet.GetComponent<AircraftController>();
            FcSpawn.Park(plane, world, rot, false, true);
            Spawn(jet.gameObject, sender);

            Vector3 side = plane.transform.TransformPoint(new Vector3(-4f, 0f, plane.data.cockpit != null ? plane.data.cockpit.eye.z : 0f));
            NetworkObject body = Instantiate(infantryPrefab, side, Quaternion.Euler(0f, rot.eulerAngles.y, 0f));
            body.GetComponent<FcNetInfantry>().team = p.team;
            Spawn(body.gameObject, sender);

            owned[sender.ClientId] = new Owned { aircraft = jet, infantry = body };
            p.alive = true;
            p.airfield = icao;
            Players[i] = p;
            TargetSpawned(sender, jet.ObjectId, body.ObjectId, world.x, world.y, world.z, rot.eulerAngles.y);
            Debug.Log($"[NET] {p.name} spawned at {icao} parking {slot}");
        }

        int FreeSlot(Airfield field)
        {
            int n = field.ParkingCount;
            for (int s = 0; s < n; s++)
            {
                field.Parking(s, out double3 w, out _);
                Vector3 at = WorldSpace.ToLocal(w);
                bool taken = false;
                foreach (AircraftController a in AircraftController.All)
                    if ((a.transform.position - at).sqrMagnitude < 15f * 15f) { taken = true; break; }
                if (!taken) return s;
            }
            return UnityEngine.Random.Range(0, n);
        }

        void Clear(int client)
        {
            if (!owned.TryGetValue(client, out Owned o)) return;
            if (o.aircraft != null && o.aircraft.IsSpawned) Despawn(o.aircraft.gameObject);
            if (o.infantry != null && o.infantry.IsSpawned) Despawn(o.infantry.gameObject);
            owned.Remove(client);
        }

        /// <summary>機体が地面に落ちて爆発した。乗っていた人は死ぬ。機体は少しして消す</summary>
        void OnDestroyed(AircraftController plane)
        {
            var nob = plane.GetComponent<NetworkObject>();
            if (nob == null || !nob.IsSpawned) return;
            foreach (var kv in owned)
            {
                if (kv.Value.aircraft != nob) continue;
                var inf = kv.Value.infantry != null ? kv.Value.infantry.GetComponent<FcNetInfantry>() : null;
                bool aboard = inf != null && inf.Aboard;
                kv.Value.aircraft = null;
                StartCoroutine(Remove(nob, wreckSeconds));
                if (aboard) Kill(kv.Key, plane.State.crashReason == "shot down" ? "撃墜されました" : "墜落しました");
                return;
            }
            StartCoroutine(Remove(nob, wreckSeconds));
        }

        System.Collections.IEnumerator Remove(NetworkObject nob, float after)
        {
            yield return new WaitForSeconds(after);
            if (nob != null && nob.IsSpawned) Despawn(nob.gameObject);
        }

        void Kill(int client, string why)
        {
            if (owned.TryGetValue(client, out Owned o) && o.infantry != null && o.infantry.IsSpawned) Despawn(o.infantry.gameObject);
            if (o != null) o.infantry = null;
            int i = Find(client);
            if (i < 0) return;
            var p = Players[i];
            p.alive = false;
            p.deaths++;
            Players[i] = p;
            if (ServerManager.Clients.TryGetValue(client, out NetworkConnection conn)) TargetDied(conn, why);
            Debug.Log($"[NET] {p.name} died: {why}");
        }

        /// <summary>無線の送受信の場所。乗っていれば機体(機上無線)、降りていれば歩兵(携帯無線機)。死んでいれば false</summary>
        public bool ServerRadioOf(int client, out double3 world, out RadioKind kind)
        {
            world = default;
            kind = RadioKind.Handheld;
            if (!owned.TryGetValue(client, out Owned o) || o.infantry == null || !o.infantry.IsSpawned) return false;
            Transform at = o.infantry.transform;
            var inf = o.infantry.GetComponent<FcNetInfantry>();
            if (inf != null && inf.Aboard && o.aircraft != null && o.aircraft.IsSpawned) { at = o.aircraft.transform; kind = RadioKind.Aircraft; }
            world = WorldSpace.ToWorld(at.position);
            return true;
        }

        public string NameOf(int client)
        {
            int i = Find(client);
            return i >= 0 ? Players[i].name : "?";
        }

        /// <summary>歩兵が死んだ(Health から)</summary>
        public void ServerInfantryDied(FcNetInfantry who, string why)
        {
            if (!IsServerInitialized) return;
            foreach (var kv in owned)
                if (kv.Value.infantry != null && kv.Value.infantry.gameObject == who.gameObject) { Kill(kv.Key, why); return; }
        }

        // ------------------------------------------------------------------ client

        [TargetRpc]
        void TargetRefused(NetworkConnection conn, string why) => Refused?.Invoke(why);

        [TargetRpc]
        void TargetDied(NetworkConnection conn, string why) => Died?.Invoke(why);

        [TargetRpc]
        void TargetSpawned(NetworkConnection conn, int jetId, int bodyId, double x, double y, double z, float heading)
        {
            StartCoroutine(Place(jetId, bodyId, new double3(x, y, z), Quaternion.Euler(0f, heading, 0f)));
        }

        System.Collections.IEnumerator Place(int jetId, int bodyId, double3 world, Quaternion rot)
        {
            NetworkObject jet = null, body = null;
            for (int t = 0; t < 120; t++)
            {
                ClientManager.Objects.Spawned.TryGetValue(jetId, out jet);
                ClientManager.Objects.Spawned.TryGetValue(bodyId, out body);
                if (jet != null && body != null) break;
                yield return null;
            }
            if (jet == null || body == null) { Refused?.Invoke("スポーンした物が届きません"); yield break; }

            // 自分の原点をスポーン地点へ移し、地形を読み込んでから置く
            var origin = FloatingOrigin.Instance;
            if (origin != null) origin.Shift(new double3(math.round(world.x / 100) * 100, 0, math.round(world.z / 100) * 100));
            var streamer = Object.FindFirstObjectByType<TerrainStreamer>();
            if (streamer != null) streamer.LoadAroundSync(world);

            var plane = jet.GetComponent<AircraftController>();
            if (!IsServerInitialized) FcSpawn.Park(plane, world, rot, false, true);
            var inf = body.GetComponent<FcNetInfantry>();
            inf.PlaceBeside(plane);
            if (origin != null) origin.focus = body.transform;
            if (streamer != null) streamer.focus = body.transform;
            Spawned?.Invoke(plane, body.gameObject);
        }
    }
}
