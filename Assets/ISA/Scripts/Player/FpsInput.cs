using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 入力をまとめた窓口(新 Input System)。キーボード/マウスとゲームパッドの両方に対応。
/// 各スクリプトはここだけを見るので、キー配置を変えるときはこのファイルだけ直せばよい。
/// </summary>
public static class FpsInput
{
    // ---------------- 感度の換算 ----------------
    /// <summary>マウスの移動量(ピクセル)を、旧 Input Manager の "Mouse X/Y" と同じくらいの値にする係数</summary>
    public static float MouseScale = 0.1f;
    /// <summary>ゲームパッドの右スティックを倒しきったときの視点の速さ(1秒あたり、感度1のとき)</summary>
    public static float GamepadLookSpeed = 60f;

    /// <summary>
    /// ゲームの操作を止める(インベントリなどの画面を開いている間 true)。止めている間は、移動・視点・射撃などの入力が、全部「押していない」になる。
    /// インベントリを開く・閉じるキーだけは効く
    /// </summary>
    public static bool Blocked;

    /// <summary>意識が無い・死亡している(Health が設定する)。この間は、インベントリも含めて、すべての操作が効かない</summary>
    public static bool Unconscious;

    /// <summary>ゲームの操作が効かない(画面を開いている、または意識が無い)</summary>
    public static bool Disabled => Blocked || Unconscious || ISA.Core.Controls.Blocked;

    /// <summary>設定画面に組を出すため、ゲームの始めに呼ぶ</summary>
    public static void Ensure() => Init();

    /// <summary>インベントリ(銃の画面)を開く・閉じる(Tab)。止めている間も効く</summary>
    public static bool InventoryPressed { get { Init(); return !Unconscious && inventory.WasPressedThisFrame(); } }

    // ---------------- 状態 ----------------
    public static Vector2 Move { get { Init(); return Disabled ? Vector2.zero : Vector2.ClampMagnitude(move.ReadValue<Vector2>(), 1f); } }

    /// <summary>このフレームの視点の移動量(マウス + スティック)</summary>
    public static Vector2 Look
    {
        get
        {
            Init();
            if (Disabled) return Vector2.zero;
            return lookMouse.ReadValue<Vector2>() * MouseScale
                 + lookStick.ReadValue<Vector2>() * (GamepadLookSpeed * Time.deltaTime);
        }
    }

    public static bool FireHeld { get { Init(); return !Disabled && fire.IsPressed(); } }
    public static bool FirePressed { get { Init(); return !Disabled && fire.WasPressedThisFrame(); } }
    public static bool AimPressed { get { Init(); return !Disabled && aim.WasPressedThisFrame(); } }
    public static bool JumpPressed { get { Init(); return !Disabled && jump.WasPressedThisFrame(); } }
    public static bool SprintHeld { get { Init(); return !Disabled && sprint.IsPressed(); } }
    public static bool CrouchPressed { get { Init(); return !Disabled && crouch.WasPressedThisFrame(); } }
    public static bool PronePressed { get { Init(); return !Disabled && prone.WasPressedThisFrame(); } }
    public static bool LeanLeftHeld { get { Init(); return !Disabled && leanLeft.IsPressed(); } }
    public static bool LeanRightHeld { get { Init(); return !Disabled && leanRight.IsPressed(); } }
    public static bool ReloadPressed { get { Init(); return !Disabled && reload.WasPressedThisFrame(); } }
    public static bool FireModePressed { get { Init(); return !Disabled && fireMode.WasPressedThisFrame(); } }
    public static bool NextWeaponPressed { get { Init(); return !Disabled && nextWeapon.WasPressedThisFrame(); } }
    public static bool DebugTogglePressed { get { Init(); return !Disabled && debugToggle.WasPressedThisFrame(); } }
    public static bool DebugShotPressed { get { Init(); return !Disabled && debugShot.WasPressedThisFrame(); } }
    /// <summary>気絶した人を起こす(F 長押し)。押している間 true</summary>
    public static bool InteractHeld { get { Init(); return !Disabled && interact.IsPressed(); } }
    /// <summary>アイテムを拾う(F)。押した瞬間だけ true</summary>
    public static bool InteractPressed { get { Init(); return !Disabled && interact.WasPressedThisFrame(); } }
    /// <summary>包帯を使う(H)</summary>
    public static bool BandagePressed { get { Init(); return !Disabled && bandage.WasPressedThisFrame(); } }
    /// <summary>ADS の銃の前後の位置(Ads Forward Position Offset)を、遠ざける(PageUp)/ 近づける(PageDown)。押している間 true</summary>
    public static bool SightDistanceUpHeld { get { Init(); return !Disabled && sightUp.IsPressed(); } }
    public static bool SightDistanceDownHeld { get { Init(); return !Disabled && sightDown.IsPressed(); } }

    /// <summary>数字キー(1〜9)で押された武器スロット。押されていなければ -1</summary>
    public static int WeaponSlotPressed
    {
        get
        {
            Init();
            if (Disabled) return -1;
            for (int i = 0; i < weaponSlots.Length; i++)
                if (weaponSlots[i].WasPressedThisFrame()) return i;
            return -1;
        }
    }

    // ---------------- アクション定義 ----------------
    private static InputActionMap map;
    private static InputAction move, lookMouse, lookStick;
    private static InputAction fire, aim, jump, sprint, crouch, prone, leanLeft, leanRight;
    private static InputAction reload, fireMode, nextWeapon, debugToggle, debugShot, sightUp, sightDown, bandage, inventory, interact;
    private static InputAction[] weaponSlots;

    // ドメインリロードを切っていても再生ごとに作り直す
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetOnPlay()
    {
        if (map != null) { map.Disable(); map.Dispose(); }
        map = null;
        Blocked = false;
        Unconscious = false;
    }

    private static void Init()
    {
        if (map != null) return;
        map = new InputActionMap("FPS");

        move = map.AddAction("Move", InputActionType.Value);
        move.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
            .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
        move.AddBinding("<Gamepad>/leftStick");

        lookMouse = map.AddAction("LookMouse", InputActionType.Value, "<Mouse>/delta");
        lookStick = map.AddAction("LookStick", InputActionType.Value, "<Gamepad>/rightStick");

        fire = Button("Fire", "<Mouse>/leftButton", "<Gamepad>/rightTrigger");
        aim = Button("Aim", "<Mouse>/rightButton", "<Gamepad>/leftTrigger");
        jump = Button("Jump", "<Keyboard>/space", "<Gamepad>/buttonSouth");
        sprint = Button("Sprint", "<Keyboard>/leftShift", "<Gamepad>/leftStickPress");
        crouch = Button("Crouch", "<Keyboard>/c", "<Gamepad>/buttonEast");
        prone = Button("Prone", "<Keyboard>/z", "<Gamepad>/dpad/down");
        leanLeft = Button("LeanLeft", "<Keyboard>/q", "<Gamepad>/leftShoulder");
        leanRight = Button("LeanRight", "<Keyboard>/e", "<Gamepad>/rightShoulder");
        reload = Button("Reload", "<Keyboard>/r", "<Gamepad>/buttonWest");
        fireMode = Button("FireMode", "<Keyboard>/b", "<Gamepad>/dpad/up");
        nextWeapon = Button("NextWeapon", null, "<Gamepad>/buttonNorth");
        debugToggle = Button("DebugToggle", "<Keyboard>/f3", "<Gamepad>/select");
        debugShot = Button("DebugShot", "<Keyboard>/f4", null);
        bandage = Button("Bandage", "<Keyboard>/h", "<Gamepad>/dpad/left");
        sightUp = Button("SightDistanceUp", "<Keyboard>/pageUp", null);
        sightDown = Button("SightDistanceDown", "<Keyboard>/pageDown", null);
        inventory = Button("Inventory", "<Keyboard>/tab", "<Gamepad>/start");
        interact = Button("Interact", "<Keyboard>/f", "<Gamepad>/dpad/right");

        weaponSlots = new InputAction[9];
        for (int i = 0; i < weaponSlots.Length; i++)
            weaponSlots[i] = Button("Weapon" + (i + 1), "<Keyboard>/" + (i + 1), null);

        // 設定画面で割り当てを変えられるようにする
        var set = new ISA.Core.ControlSet("infantry", "歩兵", map);
        foreach (var (id, label) in new[] {
            ("Move:1", "前へ"), ("Move:2", "後ろへ"), ("Move:3", "左へ"), ("Move:4", "右へ"), ("Fire", "撃つ"), ("Aim", "覗く(ADS)"), ("Jump", "ジャンプ"), ("Sprint", "走る"), ("Crouch", "しゃがむ"), ("Prone", "伏せる"),
            ("LeanLeft", "左に傾く"), ("LeanRight", "右に傾く"), ("Reload", "リロード"), ("FireMode", "射撃モード"), ("Interact", "使う・拾う・乗る"),
            ("Bandage", "包帯"), ("Inventory", "インベントリ"), ("SightDistanceUp", "照準を遠ざける"), ("SightDistanceDown", "照準を近づける") })
            set.entries.Add((id, label));
        for (int i = 0; i < 4; i++) set.entries.Add(("Weapon" + (i + 1), "武器 " + (i + 1)));
        ISA.Core.Controls.Register(set);

        map.Enable();
    }

    private static InputAction Button(string name, string keyboardMouse, string gamepad)
    {
        var action = map.AddAction(name, InputActionType.Button);
        if (keyboardMouse != null) action.AddBinding(keyboardMouse);
        if (gamepad != null) action.AddBinding(gamepad);
        return action;
    }
}
