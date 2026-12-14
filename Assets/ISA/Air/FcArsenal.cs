// Ported from ISA Flight Core (ISA_FC_Arsenal.c). GPL-3.0-or-later.
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace ISA.Air
{
    public enum WeaponKind { IrMissile, RadarMissile, Bomb, Maverick, Harm }
    public enum SeekerKind { None, HeatImage, Television, Laser, Antiradar, AntiradarActive }

    [System.Serializable]
    public class WeaponData
    {
        public string id;
        public int kind;
        public string model;
        public string modelOut;
        public int seeker;
        public bool lead;
        public float activeRange;
        public float length = 3f;
        public bool gps;
        public float mass = 100f;
        public float diameter = 0.13f;
        public float dragCoefficient = 0.4f;
        public float propellant;
        public float boostThrust, boostTime, sustainThrust, sustainTime;
        public float maxG = 30f;
        public float navGain = 4f;
        public float guideDelay = 0.5f;
        public float battery = 60f;
        public float seekerRange;
        public float seekerView = 3f;
        public float seekerGimbal = 40f;
        public bool allAspect = true;
        public float decoyResistance = 0.5f;
        public float armTime = 1f;
        public float fuze;
        public float damage = 150f;
        public float blastRadius = 12f;
        public int charges = 1;

        public WeaponKind Kind => (WeaponKind)kind;
        public SeekerKind Seeker => (SeekerKind)seeker;
        public bool IsAirToAir() => Kind == WeaponKind.IrMissile || Kind == WeaponKind.RadarMissile;
    }

    [System.Serializable]
    public class StoreData
    {
        public string id, code, name, weapon;
        public int count;
        public float mass, fuel, drag;
        public bool pod, hts;
        public float startTime = 60f;
        public string model, rack;
        public Vector3 place1, place2, place3;
    }

    [System.Serializable]
    public class AmmoData
    {
        public string name;
        public float muzzleSpeed = 1030f;
        public float drag = 0.00045f;
        public float damage = 12f;
    }

    [System.Serializable]
    public class Arsenal
    {
        public List<WeaponData> weapons = new List<WeaponData>();
        public List<StoreData> stores = new List<StoreData>();
        public List<AmmoData> ammo = new List<AmmoData>();

        static readonly Dictionary<string, Arsenal> loaded = new Dictionary<string, Arsenal>();

        /// <summary>Resources/Data/&lt;name&gt;.json; the path of the .conf is taken as well</summary>
        public static Arsenal Load(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string name = System.IO.Path.GetFileNameWithoutExtension(path).Replace("ISA_FC_", "");
            if (loaded.TryGetValue(name, out Arsenal a)) return a;
            var text = Resources.Load<TextAsset>("Data/" + name);
            if (text == null) return null;
            a = JsonUtility.FromJson<Arsenal>(text.text);
            if (a == null || a.ammo.Count == 0) return null;
            loaded[name] = a;
            return a;
        }

        public WeaponData Weapon(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var w in weapons) if (w.id == id) return w;
            return null;
        }

        public StoreData Store(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var s in stores) if (s.id == id) return s;
            return null;
        }

        public AmmoData Ammo(int index) => ammo[Mathf.Clamp(index, 0, ammo.Count - 1)];
    }

    [System.Serializable]
    public class RadarData
    {
        public float detectRange = 40f;
        public float lookDown = 0.75f;
        public float gimbal = 60f;
        public float scanSpeed = 60f;
        public float clutterSpeed = 71f;
        public int tracks = 10;
        public float trackMemory = 13f;
    }

    [System.Serializable]
    public class GunData
    {
        public int rounds = 510;
        public float rate = 100f;
        public float spinUp = 0.3f;
        public float dispersion = 3f;
        public float roundMass = 0.26f;
        public Vector3 muzzle = new Vector3(-0.9f, 2.1f, 3f);
    }

    [System.Serializable]
    public class StationData
    {
        public int number = 1;
        public string label;
        public string allowed;
        public Vector3 position = new Vector3(0, 1.2f, 0);
        public string rail;
        public Vector3 missile;
        public Vector3 hang;
        public string pylon;
        public float drop;
        public float cant;

        /// <summary>The station's own frame: x right, y up, z forward, turned outboard by its cant</summary>
        public void Frame(out Vector3 x, out Vector3 y, out Vector3 z, out Vector3 origin)
        {
            float a = cant * Mathf.Deg2Rad;
            if (position.x < 0) a = -a;
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            x = new Vector3(c, s, 0);
            y = new Vector3(-s, c, 0);
            z = Vector3.forward;
            origin = position;
        }

        public Vector3 Canted(Vector3 v)
        {
            Frame(out Vector3 x, out Vector3 y, out Vector3 z, out _);
            return x * v.x + y * v.y + z * v.z;
        }

        public string Name() => string.IsNullOrEmpty(label) ? number.ToString() : label;
    }

    [System.Serializable]
    public class PresetData
    {
        public string name;
        public string stores;
    }

    [System.Serializable]
    public class CombatData
    {
        public string arsenal;
        public RadarData radar = new RadarData();
        public GunData gun = new GunData();
        public List<StationData> stations = new List<StationData>();
        public List<PresetData> presets = new List<PresetData>();
        public int flares = 60;
        public int chaff = 60;
        public bool thermalPicture = true;

        [System.NonSerialized] public Arsenal Arsenal;

        public bool Prepare()
        {
            Arsenal = Arsenal.Load(arsenal);
            return Arsenal != null && radar != null && gun != null && stations != null && presets != null;
        }
    }

    /// <summary>What is aboard: fuel, gun, decoys and what hangs on every station</summary>
    public class Loadout
    {
        public float fuel;
        public int rounds;
        public int ammo;
        public int flares;
        public int chaff;
        public readonly List<string> stores = new List<string>();
        public readonly List<int> left = new List<int>();
        const float BOMB_TOP = 0.105f;

        public void Init(CombatData combat, float internalFuel)
        {
            rounds = combat.gun.rounds;
            flares = combat.flares;
            chaff = combat.chaff;
            stores.Clear();
            left.Clear();
            for (int i = 0; i < combat.stations.Count; i++) { stores.Add(""); left.Add(0); }
            if (combat.presets.Count > 0) Preset(combat, combat.presets[0]);
            fuel = FuelCapacity(combat, internalFuel);
        }

        public void Preset(CombatData combat, PresetData preset)
        {
            string[] ids = (preset.stores ?? "").Split(',');
            for (int i = 0; i < stores.Count; i++) Hang(combat, i, i < ids.Length ? ids[i] : "");
        }

        public static bool Allows(StationData station, string id)
        {
            if (string.IsNullOrEmpty(id)) return true;
            foreach (string a in (station.allowed ?? "").Split(','))
                if (a.Length > 0 && a == id) return true;
            return false;
        }

        public void Hang(CombatData combat, int station, string id)
        {
            if (station < 0 || station >= stores.Count) return;
            StoreData store = combat.Arsenal.Store(id);
            if (store == null || !Allows(combat.stations[station], id))
            {
                stores[station] = "";
                left[station] = 0;
                return;
            }
            stores[station] = id;
            left[station] = store.count;
        }

        public float FuelCapacity(CombatData combat, float internalFuel)
        {
            float f = internalFuel;
            foreach (string id in stores) { var s = combat.Arsenal.Store(id); if (s != null) f += s.fuel; }
            return f;
        }

        public float Mass(CombatData combat)
        {
            float mass = rounds * combat.gun.roundMass;
            for (int i = 0; i < stores.Count; i++)
            {
                StoreData store = combat.Arsenal.Store(stores[i]);
                if (store == null) continue;
                mass += store.mass;
                WeaponData weapon = combat.Arsenal.Weapon(store.weapon);
                if (weapon != null) mass += weapon.mass * left[i];
            }
            return mass;
        }

        public float Drag(CombatData combat)
        {
            float drag = 0;
            for (int i = 0; i < stores.Count; i++)
            {
                StoreData store = combat.Arsenal.Store(stores[i]);
                if (store != null && (left[i] > 0 || string.IsNullOrEmpty(store.weapon))) drag += store.drag;
                else if (store != null) drag += store.drag * 0.3f;
            }
            return drag;
        }

        public bool HasHts(CombatData combat)
        {
            for (int i = 0; i < stores.Count; i++) { var s = combat.Arsenal.Store(stores[i]); if (s != null && s.hts) return true; }
            return false;
        }

        public int PodStation(CombatData combat)
        {
            for (int i = 0; i < stores.Count; i++) { var s = combat.Arsenal.Store(stores[i]); if (s != null && s.pod) return i; }
            return -1;
        }

        public Vector3 HangPoint(CombatData combat, int station, int index)
        {
            StoreData store = combat.Arsenal.Store(stores[station]);
            if (store == null) return Vector3.zero;
            StationData spot = combat.stations[station];
            WeaponData weapon = combat.Arsenal.Weapon(store.weapon);
            if (OnRail(store, weapon)) return spot.missile + spot.hang * (weapon.diameter * 0.5f);
            Vector3 foot = Foot(combat, station);
            if (!string.IsNullOrEmpty(store.rack))
            {
                Vector3 place = index == 1 ? store.place2 : index >= 2 ? store.place3 : store.place1;
                if (spot.position.x < 0) place.x = -place.x;
                return foot + place;
            }
            if (weapon == null || weapon.Kind != WeaponKind.Bomb) return foot;
            return foot + new Vector3(0, BOMB_TOP - weapon.diameter * 0.5f, 0);
        }

        public static bool OnRail(StoreData store, WeaponData weapon) =>
            store != null && weapon != null && string.IsNullOrEmpty(store.rack)
            && (weapon.Kind == WeaponKind.IrMissile || weapon.Kind == WeaponKind.RadarMissile);

        public Vector3 Foot(CombatData combat, int station)
        {
            StoreData store = combat.Arsenal.Store(stores[station]);
            if (store == null || OnRail(store, combat.Arsenal.Weapon(store.weapon))) return Vector3.zero;
            return new Vector3(0, -combat.stations[station].drop, 0);
        }

        public string MountModel(CombatData combat, int station)
        {
            StoreData store = combat.Arsenal.Store(stores[station]);
            if (store == null) return "";
            return OnRail(store, combat.Arsenal.Weapon(store.weapon)) ? combat.stations[station].rail : combat.stations[station].pylon;
        }

        public string WeaponOn(CombatData combat, int station)
        {
            StoreData store = combat.Arsenal.Store(stores[station]);
            if (store == null || left[station] <= 0) return "";
            return store.weapon ?? "";
        }

        public int Count(CombatData combat, string weapon)
        {
            int n = 0;
            for (int i = 0; i < stores.Count; i++) if (WeaponOn(combat, i) == weapon) n += left[i];
            return n;
        }

        readonly Dictionary<int, Vector3> bore = new Dictionary<int, Vector3>();

        /// <summary>How far the Maverick on each station looks beside where it is pointed [deg] right, up</summary>
        public Vector3 Bore(int station)
        {
            if (!bore.TryGetValue(station, out Vector3 off))
            {
                float round = Random.Range(0f, Mathf.PI * 2f);
                float size = Random.Range(0.5f, 1.3f);
                off = new Vector3(Mathf.Cos(round) * size, Mathf.Sin(round) * size, 0);
                bore[station] = off;
            }
            return off;
        }

        public void SetBore(int station, Vector3 off) => bore[station] = off;
        public void ForgetBore() { bore.Clear(); wanted = -1; }

        public int wanted = -1;

        public void StepStation(CombatData combat, string weapon)
        {
            int now = NextStation(combat, weapon);
            if (now < 0) return;
            int n = stores.Count;
            for (int step = 1; step <= n; step++)
            {
                int i = (now + step) % n;
                if (WeaponOn(combat, i) == weapon && left[i] > 0) { wanted = i; return; }
            }
        }

        public int NextStation(CombatData combat, string weapon)
        {
            int n = stores.Count;
            if (wanted >= 0 && wanted < n && WeaponOn(combat, wanted) == weapon && left[wanted] > 0) return wanted;
            int best = -1, bestKey = -1;
            for (int i = 0; i < n; i++)
            {
                if (WeaponOn(combat, i) != weapon) continue;
                int key = left[i] * 100 + Mathf.Abs(i * 2 - (n - 1));
                if (key > bestKey) { best = i; bestKey = key; }
            }
            return best;
        }

        public string NextWeapon(CombatData combat, string now, bool airToAir)
        {
            var kinds = new List<string>();
            foreach (var w in combat.Arsenal.weapons)
                if (w.IsAirToAir() == airToAir && Count(combat, w.id) > 0) kinds.Add(w.id);
            if (kinds.Count == 0) return now;
            int at = kinds.IndexOf(now);
            return kinds[(at + 1) % kinds.Count];
        }

        public string Encode()
        {
            var sb = new StringBuilder();
            sb.Append(Mathf.Round(fuel).ToString(CultureInfo.InvariantCulture)).Append(';').Append(rounds).Append(';').Append(ammo)
              .Append(';').Append(flares).Append(';').Append(chaff).Append(';');
            for (int i = 0; i < stores.Count; i++) sb.Append(stores[i]).Append(':').Append(left[i]).Append(',');
            return sb.ToString();
        }

        public void Decode(CombatData combat, string text, float internalFuel)
        {
            string[] parts = text.Split(';');
            if (parts.Length < 6) return;
            rounds = Mathf.Clamp(ToInt(parts[1]), 0, combat.gun.rounds);
            ammo = Mathf.Clamp(ToInt(parts[2]), 0, combat.Arsenal.ammo.Count - 1);
            flares = Mathf.Clamp(ToInt(parts[3]), 0, combat.flares);
            chaff = Mathf.Clamp(ToInt(parts[4]), 0, combat.chaff);
            string[] st = parts[5].Split(',');
            for (int i = 0; i < stores.Count; i++)
            {
                string[] pair = i < st.Length ? st[i].Split(':') : new string[0];
                Hang(combat, i, pair.Length > 0 ? pair[0] : "");
                if (pair.Length > 1) left[i] = Mathf.Clamp(ToInt(pair[1]), 0, left[i]);
            }
            float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float f);
            fuel = Mathf.Clamp(f, 0, FuelCapacity(combat, internalFuel));
        }

        static int ToInt(string s) { int.TryParse(s, out int v); return v; }
    }
}
