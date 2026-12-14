// Ported from ISA Flight Core (ISA_FC_Cockpit.c, ISA_FC_CockpitMenu.c). GPL-3.0-or-later.
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace ISA.Air
{
    /// <summary>
    /// The live screens of a cockpit, on the machine of its pilot: a model with the faces of the screens, and a render texture they show.
    /// 最適化: 画面は毎フレームでなく 25 Hz で描き直す。
    /// </summary>
    public class FcCockpit
    {
        const float NEAR_EYE = 0.9f;       // [m] a camera this close to the pilot's eye is in the cockpit
        const float REDRAW = 1f / 25f;
        readonly CockpitData data;
        readonly Transform owner;
        GameObject screens;
        RenderTexture target;
        Material material;
        public readonly FcMfd mfd;
        FcGauges gauges;
        FcAltimeter altimeter;
        FcFgInstruments instruments;
        bool shown = true;
        float drawn = -1f;

        public FcCockpit(Transform owner, CockpitData data, Vector3 home, CombatData combat)
        {
            this.owner = owner;
            this.data = data;
            mfd = new FcMfd(home, combat);
            gauges = new FcGauges(owner, data);
            if (string.IsNullOrEmpty(data.screens) || !FcModels.Has(data.screens)) return;
            screens = FcModels.Spawn(data.screens, owner, Vector3.zero, Quaternion.identity);
            if (screens == null) return;
            // 2048px(元の 1024 座標を 2 倍で描く)。ミップマップと異方性で斜めから見ても潰れない
            target = new RenderTexture(FcMfd.COCKPIT_PIXELS, FcMfd.COCKPIT_PIXELS, 0) { name = "FcCockpitScreens", useMipMap = true, autoGenerateMips = true,
                filterMode = FilterMode.Trilinear, anisoLevel = 8 };
            material = Glass(target);
            foreach (Renderer r in screens.GetComponentsInChildren<Renderer>()) r.sharedMaterial = material;
            // 高度計は FlightGear の模型(画面の "ALT" のマスの丸の上)。置けなければ画面に描いた計器のまま
            altimeter = new FcAltimeter(screens, owner.TransformPoint(data.eye), new Rect(192f / 1024f, 512f / 1024f, 192f / 1024f, 192f / 1024f));
            if (!altimeter.IsValid) altimeter = null;
            mfd.altimeterModel = altimeter != null;
            // VSI・AOA・予備 ADI・油圧計は FlightGear の模型を cockpit.xml の位置に(画面と一緒に出し入れ)
            instruments = new FcFgInstruments(screens.transform, data.eye);
            if (!instruments.IsValid) instruments = null;
            Show(false);
        }

        public bool IsValid => screens != null;

        /// <summary>画面は自分で光る面: 露出に左右されず、描いた色がそのまま出る</summary>
        static Material Glass(Texture picture)
        {
            var m = new Material(Shader.Find("HDRP/Unlit"));
            m.SetColor("_UnlitColor", Color.black);
            m.SetTexture("_EmissiveColorMap", picture);
            m.SetColor("_EmissiveColor", Color.white);
            m.SetFloat("_EmissiveExposureWeight", 0f);
            HDMaterial.ValidateMaterial(m);
            return m;
        }

        /// <summary>True while the view is that of the pilot in the cockpit</summary>
        public bool IsInside(Vector3 camera) => Vector3.Distance(camera, owner.TransformPoint(data.eye)) < NEAR_EYE;

        /// <summary>Hidden, the still pictures of the cockpit show</summary>
        public void Show(bool on)
        {
            if (screens == null || on == shown) return;
            shown = on;
            screens.SetActive(on);
        }

        public void Draw(FcState state, FcInputs inputs, AircraftData aircraft, float sea, FcFireControl weapons, Loadout loadout)
        {
            if (Time.time - drawn < REDRAW) return;
            drawn = Time.time;
            mfd.DrawCockpit(state, inputs, aircraft, sea, weapons, loadout);
            if (target != null && shown) mfd.canvas.DrawInto(target, Color.black);
            gauges?.Pose(mfd.gauges);
            altimeter?.Pose(mfd.altitudeFeet, mfd.BatteryOn);
            instruments?.Pose(new FcFgInstruments.Values
            {
                power = mfd.BatteryOn,
                climbFps = state.velocity.y * 3.28084f,
                alpha = state.alpha * Mathf.Rad2Deg,
                pitch = mfd.gauges[(int)Gauge.PITCH],
                roll = mfd.gauges[(int)Gauge.ROLL],
                oilPsi = state.rpm > 0.05f ? Mathf.Min(55f, 15f + 45f * state.rpm) : 0f,
            });
        }

        public void Button(int side, int number, FcFireControl weapons) => mfd.Button(side, number, weapons);
        public void Dim(int side, int way) => mfd.Dim(side, way);
        public void SetAvionics(FcAvionics avionics) => mfd.SetAvionics(avionics);

        public void Delete()
        {
            mfd.Delete();
            gauges?.Delete();
            altimeter?.Delete();
            altimeter = null;
            instruments?.Delete();
            instruments = null;
            gauges = null;
            if (screens != null) FcModels.Release(screens);
            screens = null;
            if (target != null) target.Release();
            target = null;
            if (material != null) Object.Destroy(material);
        }
    }

    /// <summary>The free mouse cursor of the cockpit: the aircraft is flown on with the keys meanwhile; the pilot clicks the switches</summary>
    public static class FcCockpitCursor
    {
        public static bool Out { get; private set; }

        public static void Toggle() => Set(!Out);
        public static void Shut() => Set(false);

        static void Set(bool on)
        {
            Out = on;
            Cursor.visible = on;
            Cursor.lockState = on ? CursorLockMode.None : CursorLockMode.Locked;
        }
    }
}
