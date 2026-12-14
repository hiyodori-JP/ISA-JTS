using System.Collections.Generic;
using ISA.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ISA.Air
{
    /// <summary>
    /// 航空機の操作。「航空機共通」(どの機体でも同じ)と「F-16」(F-16 の兵装・アビオニクス)の 2 組に分け、設定画面で割り当てを変えられる。
    /// ゲームパッドの割り当ては FcPilot が直接読む(ここはキーボードとマウス)。
    /// </summary>
    public static class FcControls
    {
        public static ControlSet Common, F16;
        static readonly Dictionary<string, InputAction> actions = new Dictionary<string, InputAction>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOnPlay()
        {
            Common?.map.Dispose();
            F16?.map.Dispose();
            Common = F16 = null;
            actions.Clear();
        }

        static void Init()
        {
            if (Common != null) return;
            Common = new ControlSet("aircraft", "航空機(共通)", new InputActionMap("Aircraft"));
            B(Common, "pitch_up", "機首上げ", "<Keyboard>/s");
            B(Common, "pitch_down", "機首下げ", "<Keyboard>/w");
            B(Common, "roll_left", "左ロール", "<Keyboard>/a");
            B(Common, "roll_right", "右ロール", "<Keyboard>/d");
            B(Common, "yaw_left", "左ヨー(ラダー)", "<Keyboard>/q");
            B(Common, "yaw_right", "右ヨー(ラダー)", "<Keyboard>/e");
            B(Common, "throttle_up", "スロットルを上げる", "<Keyboard>/leftShift");
            B(Common, "throttle_down", "スロットルを下げる", "<Keyboard>/leftCtrl");
            B(Common, "idle_stop", "スロットルのアイドルストップ", "<Keyboard>/rightCtrl");
            B(Common, "engine", "エンジン始動・停止", "<Keyboard>/i", "<Keyboard>/home");
            B(Common, "brake", "車輪ブレーキ", "<Keyboard>/b");
            B(Common, "parking", "駐機ブレーキ", "<Keyboard>/n", "<Keyboard>/p");
            B(Common, "gear", "脚の上げ下げ", "<Keyboard>/g", "<Keyboard>/pageUp");
            B(Common, "flaps", "フラップ", "<Keyboard>/f", "<Keyboard>/pageDown");
            B(Common, "airbrake", "エアブレーキ / 降りる", "<Keyboard>/x");
            B(Common, "canopy", "キャノピー", "<Keyboard>/k");
            B(Common, "fire", "機関砲・引き金", "<Mouse>/leftButton");
            B(Common, "release", "兵装の投下・発射", "<Keyboard>/space");
            B(Common, "decoys", "チャフ・フレア", "<Keyboard>/c");
            B(Common, "slew_left", "カーソル左", "<Keyboard>/leftArrow");
            B(Common, "slew_right", "カーソル右", "<Keyboard>/rightArrow");
            B(Common, "slew_up", "カーソル上", "<Keyboard>/upArrow");
            B(Common, "slew_down", "カーソル下", "<Keyboard>/downArrow");
            B(Common, "view", "視点 操縦席/機外", "<Keyboard>/f1");
            B(Common, "view_reset", "視点を戻す", "<Keyboard>/j");
            B(Common, "free_look", "頭を動かす(押しながらマウス)", "<Keyboard>/leftAlt");
            B(Common, "cursor", "操縦席のカーソル", "<Keyboard>/h", "<Mouse>/middleButton");
            B(Common, "panels", "画面の MFD・RWR 表示", "<Keyboard>/insert");
            B(Common, "rearm", "兵装の積み替え", "<Keyboard>/delete");

            F16 = new ControlSet("f16", "F-16", new InputActionMap("F16"));
            B(F16, "aa", "空対空モード", "<Keyboard>/1");
            B(F16, "ag", "空対地モード", "<Keyboard>/2");
            B(F16, "dgft", "ドッグファイト", "<Keyboard>/3");
            B(F16, "msl", "ミサイル優先", "<Keyboard>/4");
            B(F16, "master_arm", "マスターアーム", "<Keyboard>/0");
            B(F16, "step_weapon", "兵装の切り替え", "<Keyboard>/v");
            B(F16, "submode", "サブモード", "<Keyboard>/semicolon");
            B(F16, "tms_up", "TMS 上(指定・ロック)", "<Keyboard>/u");
            B(F16, "tms_down", "TMS 下(解除)", "<Keyboard>/o");
            B(F16, "tms_right", "TMS 右(次の目標)", "<Keyboard>/minus");
            B(F16, "cms_aft", "CMS 後(自動散布)", "<Keyboard>/z");
            B(F16, "cms_right", "CMS 右", "<Keyboard>/t");
            B(F16, "dms", "SOI の切り替え(DMS)", "<Keyboard>/rightShift");
            B(F16, "sensor", "センサー・レーダーモード", "<Keyboard>/equals");
            B(F16, "narrow", "視野の切り替え", "<Keyboard>/comma");
            B(F16, "bars", "走査バー・追尾", "<Keyboard>/period");
            B(F16, "laser", "レーザー", "<Keyboard>/end");
            B(F16, "snowplow", "スノープラウ", "<Keyboard>/quote");
            B(F16, "pod_standby", "ポッド待機", "<Keyboard>/slash");
            B(F16, "antenna_up", "アンテナ上げ", "<Keyboard>/rightBracket");
            B(F16, "antenna_down", "アンテナ下げ", "<Keyboard>/leftBracket");
            // HOTAS・操縦桿・ペダルの軸(設定の「デバイス」で割り当て直す)
            X("axis_pitch", "ピッチ(操縦桿 前後)", "<Joystick>/stick/y", true);
            X("axis_roll", "ロール(操縦桿 左右)", "<Joystick>/stick/x", false);
            X("axis_yaw", "ヨー(ひねり・ペダル)", "<Joystick>/twist", false);
            X("axis_throttle", "スロットル", "<Joystick>/z", true);
            X("axis_brake_left", "左ブレーキ(ペダル)", null, false);
            X("axis_brake_right", "右ブレーキ(ペダル)", null, false);
            Controls.Register(Common);
            Controls.Register(F16);
            Common.map.Enable();
            F16.map.Enable();
        }

        static readonly Dictionary<string, bool> invertDefault = new Dictionary<string, bool>();
        static readonly Dictionary<string, float> lastRaw = new Dictionary<string, float>();
        static readonly HashSet<string> moved = new HashSet<string>();

        static void X(string id, string label, string path, bool invert)
        {
            actions[id] = Common.Axis(id, label, path);
            invertDefault[id] = invert;
        }

        public static bool InvertDefault(string id) => invertDefault.TryGetValue(id, out bool b) && b;

        /// <summary>軸の生の値(-1〜1)。割り当てが無ければ 0</summary>
        public static float Raw(string id) { var a = A(id); return a != null ? a.ReadValue<float>() : 0f; }

        /// <summary>軸の値(反転・遊び済み、-1〜1)。メニュー中は 0</summary>
        public static float Value(string id)
        {
            if (Controls.Blocked) return 0f;
            return AxisTuning.Apply(id, Raw(id), InvertDefault(id));
        }

        /// <summary>この軸が一度でも動いたか(つないでいない軸がキーを上書きしないように)</summary>
        public static bool Live(string id)
        {
            if (moved.Contains(id)) return true;
            float r = Raw(id);
            if (!lastRaw.TryGetValue(id, out float was)) { lastRaw[id] = r; return false; }
            if (Mathf.Abs(r - was) > 0.05f) { moved.Add(id); return true; }
            return false;
        }

        static void B(ControlSet set, string id, string label, string key, string key2 = null)
        {
            actions[id] = set.Button(id, label, key, key2);
        }

        /// <summary>設定画面に組を出すため、ゲームの始めに呼ぶ</summary>
        public static void Ensure() => Init();

        static InputAction A(string id) { Init(); return actions.TryGetValue(id, out var a) ? a : null; }

        public static bool On(string id) { var a = A(id); return a != null && !Controls.Blocked && a.IsPressed(); }
        public static bool Down(string id) { var a = A(id); return a != null && !Controls.Blocked && a.WasPressedThisFrame(); }
        public static float Axis(string plus, string minus) => (On(plus) ? 1f : 0f) - (On(minus) ? 1f : 0f);
    }
}
