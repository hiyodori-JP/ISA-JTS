// Ported from ISA Flight Core (ISA_FC_RearmMenu.c). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ISA.Air
{
    /// <summary>
    /// 兵装・燃料の積み替え画面(地上で停止中に Delete)。IMGUI で描く。
    /// 最適化: 開いている間だけ存在する。
    /// </summary>
    public class FcRearmMenu : MonoBehaviour
    {
        const float WIDE = 1100f, HIGH = 620f, POUNDS = 2.20462f;

        static readonly Color SHADE = Hex(0x90000000), PANEL = Hex(0xF42A3846), BAR = Hex(0xF4233040), MAP = Hex(0xFF1C2833),
            CELL = Hex(0xFF6E8794), HEAD = Hex(0xFF8A9298), INK = Hex(0xFF16222E), TEXT = Hex(0xFFF0F4F6), EDGE = Hex(0xFF8A9AA8),
            KNOB = Hex(0xFFD0D8DE), GREEN = Hex(0xFF5E8A36), RED = Hex(0xFFFF6050), LIT = Hex(0xFF3E5468);

        static Color Hex(uint argb) => new Color32((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));

        static FcRearmMenu open;

        AircraftController plane;
        FcPilot pilot;
        Loadout load;
        CombatData combat;
        string loadoutName = "";
        int list = -1;          // open list: a station, -2 the ready made loadouts, -1 none
        GUIStyle style;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Hook()
        {
            AircraftController.RearmMenuRequested -= Open;
            AircraftController.RearmMenuRequested += Open;
        }

        public static bool CanOpen(AircraftController p)
        {
            if (p == null) return false;
            FcState s = p.State;
            return s.onGround && !s.crashed && s.velocity.sqrMagnitude < 1f;
        }

        public static void Open(AircraftController p)
        {
            if (open != null) { open.Close(); return; }
            if (!CanOpen(p)) return;
            open = p.gameObject.AddComponent<FcRearmMenu>();
            open.Begin(p);
        }

        void Begin(AircraftController p)
        {
            plane = p;
            pilot = p.GetComponent<FcPilot>();
            if (pilot != null) pilot.RearmOpen = true;
            combat = p.data.combat;
            load = new Loadout();
            float internalFuel = p.data.mass.fuelCapacity;
            if (combat != null && p.Combat != null && p.Combat.Loadout != null)
            {
                load.Init(combat, internalFuel);
                p.Combat.Loadout.fuel = p.State.fuel;
                load.Decode(combat, p.Combat.Loadout.Encode(), internalFuel);
            }
            else load.fuel = p.State.fuel;
            FcCockpitCursor.Shut();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public void Close()
        {
            if (pilot != null) pilot.RearmOpen = false;
            if (open == this) open = null;
            if (Application.isPlaying) Destroy(this); else DestroyImmediate(this);
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (!CanOpen(plane) || kb != null && kb.escapeKey.wasPressedThisFrame) { Close(); return; }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        float Capacity() => combat == null ? plane.data.mass.fuelCapacity : load.FuelCapacity(combat, plane.data.mass.fuelCapacity);

        void OnGUI()
        {
            if (plane == null) return;
            if (style == null) style = new GUIStyle(GUI.skin.label) { wordWrap = false, clipping = TextClipping.Overflow };
            Rect(0, 0, Screen.width, Screen.height, SHADE);
            float scale = Mathf.Min(1f, Mathf.Min(Screen.width / (WIDE + 20f), Screen.height / (HIGH + 20f)));
            if (Screen.height > 1200) scale = Screen.height / 1080f;
            Matrix4x4 was = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - WIDE * scale) * 0.5f, (Screen.height - HIGH * scale) * 0.5f, 0f),
                Quaternion.identity, new Vector3(scale, scale, 1f));
            Draw();
            GUI.matrix = was;
        }

        void Draw()
        {
            AircraftData data = plane.data;
            Rect(0, 0, WIDE, HIGH, PANEL);
            Label(16, 28, data.displayName + "  REARM / REFUEL", TEXT, 22, 0f);
            Label(WIDE - 24, 28, "X", TEXT, 20);
            // 開いている一覧があるときは、下の部品は押せない
            GUI.enabled = true;
            if (list == -1 && Click(WIDE - 44, 8, 40, 40)) { Close(); return; }
            float x = 590f;
            float capacity = Capacity();
            load.fuel = Slider(x, 70, "FUEL", load.fuel / Mathf.Max(1f, capacity), Mathf.RoundToInt(load.fuel * POUNDS) + " lb") * capacity;
            if (combat != null) Armament(x);
            Rect(x, 350, 495, 44, GREEN);
            Label(x + 247, 372, "REARM / REFUEL ALL", TEXT, 18);
            if (list == -1 && Click(x, 350, 495, 44)) Fill();
            Foot(data);
            if (combat != null) Lists();
        }

        void Armament(float x)
        {
            PylonMap(16, 60);
            Stations(16, 350);
            load.rounds = Mathf.RoundToInt(Slider(x, 100, "GUN AMMO", load.rounds / Mathf.Max(1f, combat.gun.rounds), load.rounds.ToString()) * combat.gun.rounds);
            Label(x, 144, "AMMO TYPE", TEXT, 16, 0f);
            Frame(x + 155, 132, 340, 26, EDGE);
            if (combat.Arsenal.ammo.Count > 0)
            {
                Label(x + 163, 145, combat.Arsenal.Ammo(load.ammo).name, TEXT, 15, 0f);
                if (list == -1 && Click(x + 155, 132, 340, 26)) load.ammo = (load.ammo + 1) % combat.Arsenal.ammo.Count;
            }
            load.flares = Mathf.RoundToInt(Slider(x, 172, "FLARE", load.flares / Mathf.Max(1f, combat.flares), load.flares.ToString()) * combat.flares);
            load.chaff = Mathf.RoundToInt(Slider(x, 202, "CHAFF", load.chaff / Mathf.Max(1f, combat.chaff), load.chaff.ToString()) * combat.chaff);
            Label(x, 276, "SELECT LOADOUT:", TEXT, 16, 0f);
            Frame(x, 292, 495, 28, EDGE);
            Label(x + 8, 306, loadoutName, TEXT, 15, 0f);
            Label(x + 482, 306, "v", TEXT, 14);
            if (list == -1 && Click(x, 292, 495, 28)) list = -2;
        }

        void Foot(AircraftData data)
        {
            float foot = HIGH - 70;
            Rect(0, foot, WIDE, 70, BAR);
            Rect(16, foot + 18, 160, 38, HEAD);
            Label(96, foot + 37, "CANCEL", TEXT, 18);
            if (list == -1 && Click(16, foot + 18, 160, 38)) { Close(); return; }
            Rect(WIDE - 176, foot + 18, 160, 38, GREEN);
            Label(WIDE - 96, foot + 37, "OK", TEXT, 18);
            if (list == -1 && Click(WIDE - 176, foot + 18, 160, 38))
            {
                if (plane.Combat != null)
                    plane.Combat.RequestRearm(combat != null ? load.Encode() : Mathf.RoundToInt(load.fuel).ToString());
                Close();
                return;
            }
            if (combat != null)
            {
                Label(212, foot + 37, "BOMB CODE   1", TEXT, 16, 0f);
                for (int digit = 1; digit <= 3; digit++)
                {
                    int place = digit == 1 ? 100 : digit == 2 ? 10 : 1;
                    float at = 320 + digit * 28;
                    Rect(at, foot + 22, 24, 30, HEAD);
                    Label(at + 12, foot + 37, (FcLaser.BombCode / place % 10).ToString(), TEXT, 18);
                    if (list == -1 && Click(at, foot + 22, 24, 30)) FcLaser.BombCode = FcLaser.Turned(FcLaser.BombCode, digit);
                }
            }
            float mass = data.mass.emptyMass + data.mass.payload + load.fuel;
            if (combat != null) mass += load.Mass(combat);
            int total = Mathf.RoundToInt(mass * POUNDS), most = Mathf.RoundToInt(data.mass.maxMass * POUNDS);
            Label(440, foot + 28, "TOTAL WEIGHT", TEXT, 16, 1f);
            Label(550, foot + 28, total + " / " + most, total > most ? RED : TEXT, 21);
            Label(550, foot + 54, "lbs", TEXT, 14);
            Label(660, foot + 28, "MAXIMUM WEIGHT", TEXT, 16, 0f);
        }

        void PylonMap(float x, float y)
        {
            Rect(x, y, 540, 270, MAP);
            float cx = x + 270;
            int count = combat.stations.Count;
            if (count == 0) return;
            var order = new List<int>(count);
            float widest = 0.1f, front = -1000f, back = 1000f;
            for (int i = 0; i < count; i++)
            {
                Vector3 at = combat.stations[i].position;
                widest = Mathf.Max(widest, Mathf.Abs(at.x));
                front = Mathf.Max(front, at.z);
                back = Mathf.Min(back, at.z);
                int place = 0;
                while (place < order.Count && combat.stations[order[place]].position.x <= at.x) place++;
                order.Insert(place, i);
            }
            float wide = Mathf.Min(54f, 500f / count - 3f), gap = wide + 4f;
            var across = new float[count];
            var down = new float[count];
            for (int i = 0; i < count; i++)
            {
                Vector3 position = combat.stations[order[i]].position;
                across[i] = cx + position.x / widest * 232f;
                float aft = front - back > 0.01f ? (front - position.z) / (front - back) : 0.5f;
                down[i] = y + 80 + aft * 120f;
            }
            var pushed = (float[])across.Clone();
            for (int a = 1; a < count; a++) pushed[a] = Mathf.Max(pushed[a], pushed[a - 1] + gap);
            for (int b = count - 2; b >= 0; b--) across[b] = Mathf.Min(across[b], across[b + 1] - gap);
            for (int c = 0; c < count; c++) across[c] = (across[c] + pushed[c]) * 0.5f;
            Rect(cx - 0.5f, y + 22, 1, 226, EDGE);
            Line(cx - 8, y + 34, cx, y + 20, TEXT, 3);
            Line(cx, y + 20, cx + 8, y + 34, TEXT, 3);
            Label(x + 14, y + 20, "L", EDGE, 16);
            Label(x + 526, y + 20, "R", EDGE, 16);
            int last = -1;
            for (int d = 0; d < count; d++)
            {
                if (!string.IsNullOrEmpty(combat.stations[order[d]].label)) continue;
                if (last >= 0) Line(across[last], down[last], across[d], down[d], EDGE, 2);
                last = d;
            }
            for (int e = 0; e < count; e++)
            {
                int index = order[e];
                float left = across[e] - wide * 0.5f, top = down[e] - 24;
                StoreData store = combat.Arsenal.Store(load.stores[index]);
                Rect(left, top, wide, 48, list == index ? LIT : store != null ? CELL : INK);
                Frame(left, top, wide, 48, EDGE);
                Label(across[e], top + 13, combat.stations[index].Name(), TEXT, 15);
                if (store != null) Label(across[e], top + 34, store.code, store.count > 0 && load.left[index] < store.count ? RED : TEXT, 11);
                if (list == -1 && Click(left, top, wide, 48)) list = index;
            }
        }

        void Stations(float x, float y)
        {
            int count = combat.stations.Count;
            float width = 540f / Mathf.Max(1, count);
            for (int i = 0; i < count; i++)
            {
                float at = x + i * width;
                Rect(at + 1, y, width - 2, 24, HEAD);
                Label(at + width * 0.5f, y + 12, combat.stations[i].Name(), TEXT, 15);
                Rect(at + 1, y + 25, width - 2, 70, list == i ? LIT : CELL);
                StoreData store = combat.Arsenal.Store(load.stores[i]);
                if (store != null)
                {
                    Label(at + width * 0.5f, y + 48, store.code, TEXT, 12);
                    if (store.count > 0) Label(at + width * 0.5f, y + 72, "x" + load.left[i], load.left[i] < store.count ? RED : TEXT, 14);
                }
                if (list == -1 && Click(at + 1, y, width - 2, 95)) list = i;
            }
        }

        List<string> Choices(StationData station)
        {
            var choices = new List<string> { "" };
            foreach (string id in (station.allowed ?? "").Split(','))
                if (id.Trim() != "") choices.Add(id.Trim());
            return choices;
        }

        void Lists()
        {
            if (list == -1) return;
            var rows = new List<string>();
            List<string> ids = null;
            float x = 590, y = 322;
            if (list == -2)
                foreach (PresetData preset in combat.presets) rows.Add(preset.name);
            else
            {
                ids = Choices(combat.stations[list]);
                foreach (string id in ids)
                {
                    StoreData store = combat.Arsenal.Store(id);
                    rows.Add(store != null ? store.name : "EMPTY");
                }
                y = 60;
            }
            if (rows.Count == 0) { list = -1; return; }
            float step = Mathf.Min(28f, (HIGH - 70f) / rows.Count);
            Rect(x, y, 495, rows.Count * step + 8, BAR);
            Frame(x, y, 495, rows.Count * step + 8, EDGE);
            for (int i = 0; i < rows.Count; i++)
            {
                Label(x + 12, y + 4 + (i + 0.5f) * step, rows[i], TEXT, 16, 0f);
                if (!Click(x, y + 4 + i * step, 495, step)) continue;
                if (list == -2)
                {
                    load.Preset(combat, combat.presets[i]);
                    loadoutName = combat.presets[i].name;
                }
                else
                {
                    load.Hang(combat, list, ids[i]);
                    loadoutName = "";
                }
                list = -1;
                load.fuel = Mathf.Min(load.fuel, Capacity());
                return;
            }
            // 一覧の外を押したら閉じる
            if (Event.current.type == EventType.MouseDown) { list = -1; Event.current.Use(); }
        }

        void Fill()
        {
            if (combat == null) { load.fuel = plane.data.mass.fuelCapacity; return; }
            for (int i = 0; i < load.stores.Count; i++) load.Hang(combat, i, load.stores[i]);
            load.rounds = combat.gun.rounds;
            load.flares = combat.flares;
            load.chaff = combat.chaff;
            load.fuel = Capacity();
        }

        float Slider(float x, float y, string name, float share, string value)
        {
            Label(x, y + 12, name, TEXT, 16, 0f);
            Frame(x + 155, y, 266, 24, EDGE);
            share = Mathf.Clamp01(share);
            Rect(x + 155 + share * 250, y + 4, 16, 16, KNOB);
            Label(x + 430, y + 12, value, TEXT, 15, 0f);
            if (list != -1) return share;
            var area = new UnityEngine.Rect(x + 155, y, 266, 24);
            int id = GUIUtility.GetControlID(FocusType.Passive);
            Event e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown: if (area.Contains(e.mousePosition)) { GUIUtility.hotControl = id; e.Use(); } break;
                case EventType.MouseUp: if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); } break;
                case EventType.MouseDrag: if (GUIUtility.hotControl == id) e.Use(); break;
            }
            return GUIUtility.hotControl == id ? Mathf.Clamp01((e.mousePosition.x - x - 163) / 250f) : share;
        }

        static bool Click(float x, float y, float w, float h) => GUI.Button(new UnityEngine.Rect(x, y, w, h), GUIContent.none, GUIStyle.none);

        static void Rect(float x, float y, float w, float h, Color colour)
        {
            if (Event.current.type != EventType.Repaint) return;
            Color was = GUI.color;
            GUI.color = colour;
            GUI.DrawTexture(new UnityEngine.Rect(x, y, w, h), Texture2D.whiteTexture);
            GUI.color = was;
        }

        static void Frame(float x, float y, float w, float h, Color colour)
        {
            Rect(x, y, w, 2, colour);
            Rect(x, y + h - 2, w, 2, colour);
            Rect(x, y, 2, h, colour);
            Rect(x + w - 2, y, 2, h, colour);
        }

        /// <summary>斜めの線は短い四角の連なりで描く</summary>
        static void Line(float x0, float y0, float x1, float y1, Color colour, float width)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0)) / width));
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                Rect(Mathf.Lerp(x0, x1, t) - width * 0.5f, Mathf.Lerp(y0, y1, t) - width * 0.5f, width, width, colour);
            }
        }

        void Label(float x, float y, string text, Color colour, int size, float side = 0.5f)
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(text)) return;
            style.fontSize = size;
            style.normal.textColor = colour;
            var content = new GUIContent(text);
            Vector2 box = style.CalcSize(content);
            GUI.Label(new UnityEngine.Rect(x - box.x * side, y - box.y * 0.5f, box.x, box.y), content, style);
        }
    }
}
