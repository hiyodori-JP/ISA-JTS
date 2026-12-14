using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ISA.Core
{
    /// <summary>
    /// 操作の割り当ての一覧(設定画面で変えられる)。組ごと(歩兵・航空機共通・機体固有)に InputActionMap を持ち、
    /// 変えた割り当ては PlayerPrefs に保存する。
    /// </summary>
    public class ControlSet
    {
        public readonly string id, title;
        public readonly InputActionMap map;
        public readonly List<(string action, string label)> entries = new List<(string, string)>();
        string Key => "ISA.Controls." + id;

        public ControlSet(string id, string title, InputActionMap map)
        {
            this.id = id; this.title = title; this.map = map;
        }

        /// <summary>設定画面に出すボタン操作を足す(キーボード・マウスの割り当てを 1 つめ、ゲームパッドを 2 つめに置く)</summary>
        public InputAction Button(string action, string label, string key, string key2 = null, string pad = null)
        {
            var a = map.FindAction(action) ?? map.AddAction(action, InputActionType.Button);
            if (key != null) a.AddBinding(key, groups: "Keyboard");
            if (key2 != null) a.AddBinding(key2, groups: "Keyboard");
            if (pad != null) a.AddBinding(pad, groups: "Gamepad");
            entries.Add((action, label));
            return a;
        }

        /// <summary>HOTAS などの軸(設定画面の「デバイス」で割り当てる)</summary>
        public readonly List<(string action, string label)> axes = new List<(string, string)>();

        public InputAction Axis(string action, string label, string path)
        {
            var a = map.FindAction(action) ?? map.AddAction(action, InputActionType.Value, expectedControlLayout: "Axis");
            if (path != null) a.AddBinding(path, groups: "Joystick");
            axes.Add((action, label));
            return a;
        }

        public void Load()
        {
            string json = PlayerPrefs.GetString(Key, "");
            if (json != "") { try { map.LoadBindingOverridesFromJson(json); } catch { } }
        }

        public void Save()
        {
            PlayerPrefs.SetString(Key, map.SaveBindingOverridesAsJson());
            PlayerPrefs.Save();
        }

        public void ResetAll()
        {
            map.RemoveAllBindingOverrides();
            Save();
        }
    }

    /// <summary>軸の調整(反転・遊び)。PlayerPrefs に保存</summary>
    public static class AxisTuning
    {
        public static bool Invert(string id, bool fallback = false) => PlayerPrefs.GetInt("ISA.Axis." + id + ".inv", fallback ? 1 : 0) == 1;
        public static void SetInvert(string id, bool on) { PlayerPrefs.SetInt("ISA.Axis." + id + ".inv", on ? 1 : 0); PlayerPrefs.Save(); }
        public static float Dead(string id) => PlayerPrefs.GetFloat("ISA.Axis." + id + ".dead", 0.04f);
        public static void SetDead(string id, float v) { PlayerPrefs.SetFloat("ISA.Axis." + id + ".dead", v); PlayerPrefs.Save(); }

        /// <summary>-1〜1 の生の値に反転と遊びをかける</summary>
        public static float Apply(string id, float raw, bool invertDefault = false)
        {
            if (Invert(id, invertDefault)) raw = -raw;
            float d = Dead(id), m = Mathf.Abs(raw);
            if (m <= d) return 0f;
            return Mathf.Sign(raw) * (m - d) / (1f - d);
        }
    }

    public static class Controls
    {
        public static readonly List<ControlSet> Sets = new List<ControlSet>();

        /// <summary>メニューを開いている間 true(ゲームの操作を止める)</summary>
        public static bool MenuOpen;
        /// <summary>地図を開いている間 true</summary>
        public static bool MapOpen;
        /// <summary>無線のパネルを開いている間 true</summary>
        public static bool PanelOpen;
        /// <summary>ゲームの操作を止める(メニュー・地図・無線のパネル)</summary>
        public static bool Blocked => MenuOpen || MapOpen || PanelOpen;

        public static void Register(ControlSet set)
        {
            Sets.RemoveAll(s => s.id == set.id);
            Sets.Add(set);
            set.Load();
        }

        /// <summary>割り当ての表示名(例: "W / ↑")</summary>
        public static string Show(InputAction a, int index) =>
            index < a.bindings.Count ? a.GetBindingDisplayString(index) : "";

        static InputActionRebindingExtensions.RebindingOperation running;
        public static bool Rebinding => running != null;

        /// <summary>押したキー(ボタン)をその割り当てにする。Esc で取り消し</summary>
        public static void Rebind(ControlSet set, InputAction a, int index, System.Action done = null)
        {
            running?.Cancel();
            bool was = a.enabled;
            a.Disable();
            var op = a.PerformInteractiveRebinding(index)
                .WithCancelingThrough("<Keyboard>/escape")
                .WithControlsExcluding("<Mouse>/position")
                .WithControlsExcluding("<Mouse>/delta")
                .OnComplete(o => Finish(set, a, was, done))
                .OnCancel(o => Finish(set, a, was, done));
            if (a.type == InputActionType.Value) op.WithExpectedControlType("Axis").OnMatchWaitForAnother(0.2f);
            running = op.Start();
        }

        static void Finish(ControlSet set, InputAction a, bool was, System.Action done)
        {
            running?.Dispose();
            running = null;
            if (was) a.Enable();
            set.Save();
            done?.Invoke();
        }
    }
}
