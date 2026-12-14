// Ported from ISA Flight Core (ISA_FC_Lights.c). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>
    /// 航法灯・編隊灯・衝突防止灯・着陸灯・操縦席の照明。
    /// 最適化: 最初に点けるまで何も作らない。点滅の状態が変わったときだけ切り替える。
    /// </summary>
    public class FcAircraftLights
    {
        public const int NAV = 1, FLASH = 2, BEACON = 4, FORMATION = 8, LANDING = 16, TAXI = 32;

        class Lamp
        {
            public Light light;
            public GameObject bulb;
            bool lit = true;
            public void Burn(bool on)
            {
                if (on == lit) return;
                lit = on;
                if (light != null) light.enabled = on;
                if (bulb != null) bulb.SetActive(on);
            }
        }

        readonly Transform owner;
        readonly List<Lamp> nav = new List<Lamp>();
        readonly List<Lamp> formation = new List<Lamp>();
        Lamp beacon, landing, taxi;
        readonly Lamp[] inside = new Lamp[4];
        static readonly Dictionary<Color, Material> glows = new Dictionary<Color, Material>();

        public FcAircraftLights(Transform owner) => this.owner = owner;

        public void Update(FcState state, int lights)
        {
            if (beacon == null)
            {
                if (lights == 0) return;
                Build();
            }
            float time = Time.time;
            bool on = (lights & NAV) != 0;
            if (on && (lights & FLASH) != 0) on = time % 1f < 0.5f;
            foreach (Lamp lamp in nav) lamp.Burn(on);
            bool strip = (lights & FORMATION) != 0;
            foreach (Lamp lamp in formation) lamp.Burn(strip);
            beacon.Burn((lights & BEACON) != 0 && time % 1.3f < 0.08f);
            bool down = state.gear > 0.99f;
            landing.Burn(down && (lights & LANDING) != 0);
            taxi.Burn(down && (lights & TAXI) != 0);
        }

        /// <summary>The cockpit's own lamps: consoles, instrument panel, flood. Levels 0..1</summary>
        public void Cockpit(float consoles, float panel, float flood)
        {
            Inside(0, new Vector3(-0.30f, 2.38f, 4.15f), 0.45f, new Color(0.35f, 0.9f, 0.55f), consoles);
            Inside(1, new Vector3(0.30f, 2.38f, 4.15f), 0.45f, new Color(0.35f, 0.9f, 0.55f), consoles);
            Inside(2, new Vector3(0f, 2.52f, 4.42f), 0.45f, new Color(0.35f, 0.9f, 0.55f), panel);
            Inside(3, new Vector3(0f, 2.92f, 4.20f), 1.2f, new Color(1f, 0.25f, 0.12f), flood);
        }

        void Inside(int i, Vector3 at, float range, Color color, float level)
        {
            if (level <= 0f) { inside[i]?.Burn(false); return; }
            if (inside[i] == null) inside[i] = new Lamp { light = Point(at, color, range, 0.2f) };
            inside[i].light.intensity = (0.3f + level * 1.4f) * 0.15f;
            inside[i].Burn(true);
        }

        public void Delete()
        {
            foreach (Lamp l in nav) Remove(l);
            foreach (Lamp l in formation) Remove(l);
            nav.Clear(); formation.Clear();
            Remove(beacon); Remove(landing); Remove(taxi);
            beacon = landing = taxi = null;
            for (int i = 0; i < inside.Length; i++) { Remove(inside[i]); inside[i] = null; }
        }

        static void Remove(Lamp l)
        {
            if (l == null) return;
            if (l.light != null) Object.Destroy(l.light.gameObject);
            if (l.bulb != null) Object.Destroy(l.bulb);
        }

        void Build()
        {
            Color red = new Color(1f, 0.03f, 0.02f), green = new Color(0.03f, 1f, 0.25f), white = new Color(1f, 0.97f, 0.9f), slime = new Color(0.35f, 1f, 0.2f);
            nav.Add(Make(new Vector3(-4.64f, 1.93f, -0.30f), red, 6f, 30f, 0.09f));
            nav.Add(Make(new Vector3(4.64f, 1.93f, -0.30f), green, 6f, 30f, 0.09f));
            nav.Add(Make(new Vector3(-0.80f, 1.52f, 3.20f), red, 3f, 10f, 0.06f));
            nav.Add(Make(new Vector3(0.80f, 1.52f, 3.20f), green, 3f, 10f, 0.06f));
            nav.Add(Make(new Vector3(0f, 4.85f, -6.47f), white, 4f, 20f, 0.07f));
            formation.Add(Make(new Vector3(-4.70f, 1.99f, -1.2f), slime, 1.2f, 2f, 0.05f));
            formation.Add(Make(new Vector3(4.70f, 1.99f, -1.2f), slime, 1.2f, 2f, 0.05f));
            formation.Add(Make(new Vector3(-0.06f, 4.20f, -5.4f), slime, 1.2f, 2f, 0.05f));
            formation.Add(Make(new Vector3(0.06f, 4.20f, -5.4f), slime, 1.2f, 2f, 0.05f));
            beacon = Make(new Vector3(0f, 5.27f, -5.95f), white, 20f, 600f, 0.12f);
            landing = Spot(new Vector3(0.12f, 0.85f, 3.10f), new Vector3(0, -0.10f, 1), 220f, 28f, 200000f);
            taxi = Spot(new Vector3(-0.12f, 0.85f, 3.10f), new Vector3(0, -0.22f, 1), 80f, 60f, 30000f);
            foreach (Lamp l in nav) l.Burn(false);
            foreach (Lamp l in formation) l.Burn(false);
            beacon.Burn(false); landing.Burn(false); taxi.Burn(false);
        }

        Light Point(Vector3 at, Color color, float range, float intensity)
        {
            var go = new GameObject("Lamp");
            go.transform.SetParent(owner, false);
            go.transform.localPosition = at;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.range = range;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            return l;
        }

        GameObject Bulb(Vector3 at, Color color, float size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(go.GetComponent<Collider>());
            go.name = "Bulb";
            go.transform.SetParent(owner, false);
            go.transform.localPosition = at;
            go.transform.localScale = Vector3.one * size;
            if (!glows.TryGetValue(color, out Material m) || m == null)
            {
                m = new Material(Shader.Find("HDRP/Unlit"));
                m.SetColor("_UnlitColor", color);
                m.SetColor("_EmissiveColor", color * 3000f);
                glows[color] = m;
            }
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        Lamp Make(Vector3 at, Color color, float range, float intensity, float size) =>
            new Lamp { light = Point(at, color, range, intensity), bulb = Bulb(at, color, size) };

        Lamp Spot(Vector3 at, Vector3 way, float range, float cone, float intensity)
        {
            Color color = new Color(1f, 0.95f, 0.8f);
            Light l = Point(at, color, range, intensity);
            l.type = LightType.Spot;
            l.spotAngle = cone;
            l.transform.localRotation = Quaternion.LookRotation(way.normalized);
            return new Lamp { light = l, bulb = Bulb(at, color, 0.08f) };
        }
    }
}
