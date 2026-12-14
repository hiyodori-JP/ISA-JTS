// Ported from ISA Flight Core (ISA_FC_Emitter.c). GPL-3.0-or-later.
using System.Collections.Generic;
using ISA.Core;
using UnityEngine;

namespace ISA.Air
{
    public enum EmitterKind { Search, Sam, Gun, Unknown }

    /// <summary>Which radar it is, for the warning receiver: its symbol and its sounds</summary>
    public enum RadarModel
    {
        Generic, SA2, SA5, SA8, SA10, Patriot, SA3, SA6, SA11, SA15, Hawk,
        MiG21, MiG23, MiG25, MiG29, MiG31, F4, F5, F14, F15, F18, Mirage
    }

    /// <summary>レーダー(対レーダーミサイルの目標・警報受信機に聞こえる)。WorldEntity のある物に付ける。判定はサーバー</summary>
    public class FcEmitter : MonoBehaviour
    {
        public EmitterKind type = EmitterKind.Sam;
        [Tooltip("最初から電波を出す")] public bool on = true;
        [Tooltip("ミサイルが来ると止めることがある")] public bool shutsDown = true;
        public RadarModel model;
        [Tooltip("[km] この距離の敵機を追尾する。0 しない、-1 レーダー既定")] public float trackRange = -1f;

        static readonly List<FcEmitter> all = new List<FcEmitter>();
        public static IReadOnlyList<FcEmitter> All => all;

        bool destroyed;
        float silentFrom, silentTo, nextDecision;

        public static FcEmitter Of(Component c) => c != null ? c.GetComponentInChildren<FcEmitter>() : null;

        void OnEnable() => all.Add(this);
        void OnDisable() => all.Remove(this);

        public Transform Radar() => transform;

        /// <summary>The number the warning receiver knows it by: 3 is a missile's and 4 a fighter's</summary>
        public int RwrCode()
        {
            if (model != RadarModel.Generic) return 5 + (int)model;
            if (type == EmitterKind.Unknown) return 5;
            return (int)type;
        }

        /// <summary>[m] inside this it goes from searching to tracking</summary>
        public float TrackRange()
        {
            if (trackRange >= 0f) return trackRange * 1000f;
            switch (model)
            {
                case RadarModel.SA2: return 40000; case RadarModel.SA5: return 80000; case RadarModel.SA8: return 10000;
                case RadarModel.SA10: return 75000; case RadarModel.Patriot: return 70000; case RadarModel.SA3: return 25000;
                case RadarModel.SA6: return 24000; case RadarModel.SA11: return 35000; case RadarModel.SA15: return 12000;
                case RadarModel.Hawk: return 40000; case RadarModel.MiG21: return 20000; case RadarModel.MiG23: return 35000;
                case RadarModel.MiG25: return 50000; case RadarModel.MiG29: return 50000; case RadarModel.MiG31: return 90000;
                case RadarModel.F4: return 40000; case RadarModel.F5: return 20000; case RadarModel.F14: return 90000;
                case RadarModel.F15: return 70000; case RadarModel.F18: return 60000; case RadarModel.Mirage: return 50000;
            }
            if (type == EmitterKind.Sam) return 80000;
            if (type == EmitterKind.Gun) return 6000;
            return 0;
        }

        public void SetRadiating(bool value) => on = value;

        public bool IsDestroyed()
        {
            if (destroyed) return true;
            var e = GetComponentInParent<WorldEntity>();
            return e != null && e.destroyed;
        }

        public bool IsRadiating()
        {
            if (!on || IsDestroyed()) return false;
            float now = FcWorld.Now;
            return now < silentFrom || now >= silentTo;
        }

        /// <summary>A missile is coming: sometimes it is noticed, and a while later the set goes quiet for half a minute or more</summary>
        public void Warn()
        {
            float now = FcWorld.Now;
            if (!shutsDown || now < nextDecision) return;
            nextDecision = now + 20f;
            if (Random.value > 0.5f) return;
            silentFrom = now + Random.Range(3f, 10f);
            silentTo = silentFrom + Random.Range(30f, 60f);
        }

        public void Destroy()
        {
            destroyed = true;
            var e = GetComponentInParent<WorldEntity>();
            if (e != null) e.destroyed = true;
        }
    }

    public class FcSpot
    {
        public int owner;          // player who lases
        public int code;           // pulse code, 1111 to 1788
        public Vector3 position;
        public Vector3 velocity;   // from how the spot has moved
        public float time;
    }

    /// <summary>Laser spots: the server keeps those being lased, the pilot's machine those it has been told of</summary>
    public class FcLaser
    {
        const float KEPT = 1f;

        public static readonly FcLaser Server = new FcLaser();
        public static readonly FcLaser Heard = new FcLaser();

        public readonly List<FcSpot> Spots = new List<FcSpot>();

        public static int BombCode = 1688;  // bombs and laser Maverick look for it
        public static int TgpCode = 1688;   // the pod lases with it
        public static int LstCode = 1688;   // the pod's spot tracker looks for it
        public static int LaserTime = 8;    // [s] before impact the laser comes on by itself
        public static bool TrainAg;
        public static bool TrainAa = true;

        static FcLaser()
        {
            WorldSpace.OriginShifted += d =>
            {
                foreach (var s in Server.Spots) s.position += d;
                foreach (var s in Heard.Spots) s.position += d;
            };
        }

        public static bool IsCode(int code)
        {
            int second = code / 100 % 10, third = code / 10 % 10, fourth = code % 10;
            return code / 1000 == 1 && second >= 1 && second <= 7 && third >= 1 && third <= 8 && fourth >= 1 && fourth <= 8;
        }

        /// <summary>digit 1 to 3 from the left, the first of the four being always 1. The code with that wheel turned on by one</summary>
        public static int Turned(int code, int digit)
        {
            int place = digit == 2 ? 10 : digit == 3 ? 1 : 100;
            int most = digit > 1 ? 8 : 7;
            int was = code / place % 10;
            int now = was % most + 1;
            return code + (now - was) * place;
        }

        public void Put(int owner, Vector3 position, int code)
        {
            float now = FcWorld.Now;
            FcSpot spot = Of(owner);
            if (spot == null)
            {
                Spots.Add(new FcSpot { owner = owner, code = code, position = position, time = now });
                return;
            }
            float since = now - spot.time;
            if (since < 0.05f) return;
            Vector3 moved = (position - spot.position) / since;
            if (moved.magnitude > 60f) moved = Vector3.zero;
            spot.velocity = spot.velocity * 0.5f + moved * 0.5f;
            spot.position = position;
            spot.code = code;
            spot.time = now;
        }

        public FcSpot Of(int owner)
        {
            Prune();
            foreach (var s in Spots) if (s.owner == owner) return s;
            return null;
        }

        /// <summary>The one of this code nearest a point, no farther than this</summary>
        public FcSpot Near(Vector3 point, float most, int code)
        {
            Prune();
            FcSpot best = null;
            float nearest = most;
            foreach (var s in Spots)
            {
                float away = Vector3.Distance(s.position, point);
                if (s.code == code && away <= nearest) { nearest = away; best = s; }
            }
            return best;
        }

        public void Prune()
        {
            float now = FcWorld.Now;
            for (int i = Spots.Count - 1; i >= 0; i--)
            {
                float age = now - Spots[i].time;
                if (age > KEPT || age < -1f) Spots.RemoveAt(i);
            }
        }
    }
}
