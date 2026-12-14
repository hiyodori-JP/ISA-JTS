using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 既存の PlayerAnimator.controller に、左右ストレイフ・しゃがみ・ジャンプを足す。
/// メニュー: Tools / Player / PlayerAnimator に移動を追加する
///
///  - 以前の状態(Idle / Walk / Run / Back Walk)と、その遷移、最初の状態(Idle)は、そのまま残す
///  - Walk の中身を、前・後ろ・左右・斜めを混ぜる 2D ブレンドツリーにする(つながりは変えない)
///  - 追加する状態: CrouchLocomotion(しゃがみ)/ Jump
///  - ストレイフは、Idle・Walk・Run・Back Walk のどこからでも入る(横の動きがあり、前後の動きが小さいとき)
///  - しゃがみ・ジャンプは、どの状態からでも入る(Any State から)
///  - 実行前に PlayerAnimator.backup.controller という名前でバックアップを作る(すでにあれば作らない)
///  - 何度実行しても、追加した状態を作り直すだけで、増えない。前の版で作った Locomotion も消す
///
/// MoveX(右+)/ MoveZ(前+)は FpsPlayer が毎フレーム渡す。値 = 体から見た移動速度 ÷ sprintSpeed(-1〜1)。
/// 下の速さは、シーンの FpsPlayer の値に合わせる。
/// </summary>
public static class BuildPlayerAnimator
{
    // FpsPlayer(シーン)の値。違うときは、ここを直してから実行し直す
    private const float WalkSpeed = 1.5f;
    private const float CrouchSpeed = 1.0f;
    private const float SprintSpeed = 3.5f;
    private const float StrafeMultiplier = 0.8f;
    private const float BackwardMultiplier = 0.6f;

    private const string ClipFolder = "Assets/Military/Animations/";
    private const string ControllerPath = "Assets/ISA/Animations/PlayerAnimator.controller";
    private const string BackupPath = "Assets/ISA/Animations/PlayerAnimator.backup.controller";

    // 追加する(作り直す)状態の名前。前の版が作った Locomotion も含める
    private const string WalkBlendName = "WalkBlend";
    private static readonly string[] OurStates = { "Strafe_R", "Strafe_L", "CrouchLocomotion", "Jump", "Locomotion" };

    [MenuItem("Tools/Player/PlayerAnimator に移動を追加する")]
    public static void Build()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            Debug.LogError("BuildPlayerAnimator: " + ControllerPath + " が見つかりません。");
            return;
        }

        // 左ストレイフは、右ストレイフの左右反転(Mirror)で代用する(体が Humanoid のため)。Strafe_L.FBX は使わない
        AnimationClip strafeR = Clip("Strafe_R.FBX");
        AnimationClip crouch = Clip("Crouch.FBX");
        AnimationClip jump = Clip("Jump.FBX");
        if (strafeR == null)
        {
            Debug.LogError("BuildPlayerAnimator: " + ClipFolder + " にストレイフのクリップが見つかりません。");
            return;
        }

        if (AssetDatabase.LoadAssetAtPath<AnimatorController>(BackupPath) == null)
            AssetDatabase.CopyAsset(ControllerPath, BackupPath);

        EnsureParameter(controller, "MoveX", AnimatorControllerParameterType.Float);
        EnsureParameter(controller, "MoveZ", AnimatorControllerParameterType.Float);
        EnsureParameter(controller, "Speed", AnimatorControllerParameterType.Float);
        EnsureParameter(controller, "IsCrouching", AnimatorControllerParameterType.Bool);
        EnsureParameter(controller, "IsJumping", AnimatorControllerParameterType.Bool);
        EnsureParameter(controller, "IsProne", AnimatorControllerParameterType.Bool);

        AnimatorStateMachine sm = controller.layers[0].stateMachine;
        RemoveOurStates(sm);

        // 以前の状態(これらは触らない)
        // 名前は、Unity で付け替えられていることがあるので、よくある名前も探す(Idle / Idle 0、Back Walk / Walk_B など)
        AnimatorState idle = Find(sm, "Idle", "Idle 0");
        AnimatorState walk = Find(sm, "Walk", "Walk_F", "Walk 0");
        AnimatorState run = Find(sm, "Run", "Run 0");
        AnimatorState backWalk = Find(sm, "Back Walk", "Walk_B", "Walk_B 0");
        if (idle == null)
        {
            Debug.LogError("BuildPlayerAnimator: Idle の状態が見つかりません(名前が Idle / Idle 0 のどちらでもない)。状態の名前を確認してください。バックアップ: " + BackupPath);
            return;
        }
        sm.defaultState = idle;   // 以前の最初の状態に戻す
        AnimatorState[] groundStates = { idle, walk, run, backWalk };

        // ---- 歩きの中身を、2D ブレンドツリーにする(前・後ろ・左右・斜めを混ぜる) ----
        // Walk の状態の「つながり」は、そのまま。状態の中で再生するものだけを、クリップ1つからブレンドツリーに差し替える。
        // ストレイフ・斜め歩きも、この中で混ぜて作る(専用の状態は作らない)。
        if (walk == null)
        {
            Debug.LogError("BuildPlayerAnimator: Walk の状態が見つかりません。");
            return;
        }
        if (walk.motion is BlendTree oldTree && oldTree.name == WalkBlendName)
            Object.DestroyImmediate(oldTree, true);   // 前回作ったものを消して作り直す

        var walkTree = new BlendTree { name = WalkBlendName, hideFlags = HideFlags.HideInHierarchy };
        walkTree.blendType = BlendTreeType.FreeformDirectional2D;   // 向き(角度)で混ぜる。斜めは、前と横が角度に応じて混ざる
        walkTree.blendParameter = "MoveX";
        walkTree.blendParameterY = "MoveZ";
        walkTree.useAutomaticThresholds = false;
        AssetDatabase.AddObjectToAsset(walkTree, controller);

        float walkZ = WalkSpeed / SprintSpeed;
        float backZ = -WalkSpeed * BackwardMultiplier / SprintSpeed;
        float strafeX = WalkSpeed * StrafeMultiplier / SprintSpeed;
        AnimationClip idleClip = Clip("Idle.fbx");
        AnimationClip walkClip = Clip("Walk_F.FBX");
        if (idleClip != null) walkTree.AddChild(idleClip, new Vector2(0f, 0f));
        walkTree.AddChild(walkClip, new Vector2(0f, walkZ));
        walkTree.AddChild(walkClip, new Vector2(0f, backZ));       // 後ろ歩き: 前歩きの逆再生
        walkTree.AddChild(strafeR, new Vector2(strafeX, 0f));
        walkTree.AddChild(strafeR, new Vector2(-strafeX, 0f));     // 左ストレイフ: 右の左右反転
        var walkKids = walkTree.children;
        int backIndex = idleClip != null ? 2 : 1;
        walkKids[backIndex].timeScale = -1f;
        walkKids[backIndex + 2].mirror = true;
        walkTree.children = walkKids;
        walk.motion = walkTree;
        if (backWalk != null)
        {
            // 単独の後ろ歩きの状態も、Walk_B ではなく、前歩きの逆再生にする
            backWalk.motion = walkClip;
            backWalk.speed = -1f;
        }

        // ---- 後ろ歩き(Walk_B)と Walk の行き来 ----
        // 真後ろ(Speed < 0)は後ろ歩き、斜め後ろ(Speed > 0)は Walk の中のブレンドで混ぜる。
        // この2つの間を、Idle を経由せずに、直接行き来できるようにする(以前の遷移は消さない。足すだけ)
        if (backWalk != null)
        {
            RemoveTransitionsBetween(walk, backWalk);
            RemoveTransitionsBetween(backWalk, walk);
            AddFirst(backWalk, walk, 0.12f, C(AnimatorConditionMode.Greater, "Speed", 0.1f));
            AddFirst(walk, backWalk, 0.12f, C(AnimatorConditionMode.Less, "Speed", -0.1f));
        }

        // ---- しゃがみ(Crouch.FBX は「しゃがんで前へ歩く」クリップ。待機・後ろ・横の専用クリップはない) ----
        //  待機: 最初のポーズで止める(再生速度 0)/ 前: 再生 / 後ろ: 逆再生(-1)/ 横: 前歩きを流用
        AnimatorState crouchState = null;
        if (crouch != null)
        {
            crouchState = controller.CreateBlendTreeInController("CrouchLocomotion", out BlendTree crouchTree, 0);
            crouchTree.blendType = BlendTreeType.FreeformCartesian2D;
            crouchTree.blendParameter = "MoveX";
            crouchTree.blendParameterY = "MoveZ";
            crouchTree.useAutomaticThresholds = false;

            float cFwd = CrouchSpeed / SprintSpeed;
            float cBack = -CrouchSpeed * BackwardMultiplier / SprintSpeed;
            float cSide = CrouchSpeed * StrafeMultiplier / SprintSpeed;
            crouchTree.AddChild(crouch, new Vector2(0f, 0f));
            crouchTree.AddChild(crouch, new Vector2(0f, cFwd));
            crouchTree.AddChild(crouch, new Vector2(0f, cBack));
            crouchTree.AddChild(crouch, new Vector2(cSide, 0f));
            crouchTree.AddChild(crouch, new Vector2(-cSide, 0f));
            var kids = crouchTree.children;
            kids[0].timeScale = 0f;
            kids[1].timeScale = 1f;
            kids[2].timeScale = -1f;
            kids[3].timeScale = 1f;
            kids[4].timeScale = 1f;
            crouchTree.children = kids;

            AnimatorStateTransition enter = sm.AddAnyStateTransition(crouchState);
            Setup(enter, 0.2f, C(AnimatorConditionMode.If, "IsCrouching", 0f));
            enter.canTransitionToSelf = false;
            Add(crouchState, idle, 0.2f, C(AnimatorConditionMode.IfNot, "IsCrouching", 0f));
        }

        // ---- ジャンプ ----
        if (jump != null)
        {
            AnimatorState jumpState = sm.AddState("Jump", new Vector3(560f, 160f, 0f));
            jumpState.motion = jump;
            AnimatorStateTransition enter = sm.AddAnyStateTransition(jumpState);
            Setup(enter, 0.1f, C(AnimatorConditionMode.If, "IsJumping", 0f));
            enter.canTransitionToSelf = false;
            Add(jumpState, idle, 0.15f, C(AnimatorConditionMode.IfNot, "IsJumping", 0f));
        }

        // ---- 以前の遷移(Idle / Walk / Run / 後ろ歩き の間)の調整 ----
        // 遷移に 0.33 秒かかり、途中で割り込めないと、ちょい押しでは、遷移が終わる前に条件が戻って、ほぼ反応しない。
        // 時間を 0.15 秒までに短くし、途中で割り込めるようにする。遷移のつながり(どこからどこへ)は変えない
        foreach (AnimatorState state in groundStates)
        {
            if (state == null) continue;
            foreach (AnimatorStateTransition t in state.transitions)
            {
                if (System.Array.IndexOf(groundStates, t.destinationState) < 0) continue;
                t.hasFixedDuration = true;
                if (t.duration > 0.15f) t.duration = 0.15f;
                t.interruptionSource = TransitionInterruptionSource.Source;
            }
        }

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Selection.activeObject = controller;
        Debug.Log("PlayerAnimator に、ストレイフ・しゃがみ・ジャンプを追加しました(以前の状態と接続はそのまま)。\n" +
                  "バックアップ: " + BackupPath);
    }

    // ---------------- 部品 ----------------
    private struct Cond
    {
        public AnimatorConditionMode mode;
        public string parameter;
        public float threshold;
    }

    private static Cond C(AnimatorConditionMode mode, string parameter, float threshold)
    {
        return new Cond { mode = mode, parameter = parameter, threshold = threshold };
    }

    private static void Setup(AnimatorStateTransition t, float duration, params Cond[] conditions)
    {
        t.hasExitTime = false;
        t.hasFixedDuration = true;
        t.duration = duration;
        t.interruptionSource = TransitionInterruptionSource.Source;   // 途中で割り込める
        foreach (Cond c in conditions) t.AddCondition(c.mode, c.threshold, c.parameter);
    }

    private static void Add(AnimatorState from, AnimatorState to, float duration, params Cond[] conditions)
    {
        Setup(from.AddTransition(to), duration, conditions);
    }

    /// <summary>遷移を、既存の遷移より先に判定される位置(先頭)に足す</summary>
    private static void AddFirst(AnimatorState from, AnimatorState to, float duration, params Cond[] conditions)
    {
        AnimatorStateTransition t = from.AddTransition(to);
        Setup(t, duration, conditions);
        var list = new List<AnimatorStateTransition>(from.transitions);
        list.Remove(t);
        list.Insert(0, t);
        from.transitions = list.ToArray();
    }

    private static void RemoveTransitionsBetween(AnimatorState from, AnimatorState to)
    {
        foreach (AnimatorStateTransition t in from.transitions)
            if (t.destinationState == to && t.conditions.Length == 1 && t.conditions[0].parameter == "Speed" && t.duration <= 0.12f + 1e-4f)
                from.RemoveTransition(t);   // 前回この処理で足した遷移だけを消す(重複させない)
    }

    private static AnimatorState Find(AnimatorStateMachine sm, params string[] names)
    {
        foreach (string name in names)
            foreach (ChildAnimatorState child in sm.states)
                if (child.state.name == name) return child.state;
        return null;
    }

    private static void RemoveOurStates(AnimatorStateMachine sm)
    {
        // 以前に実行して作った状態を消す(ブレンドツリーの部品も一緒に消す)。
        // 以前の状態から、消す状態へ向かっていた遷移は、状態を消すと一緒に消える
        foreach (ChildAnimatorState child in sm.states)
        {
            if (System.Array.IndexOf(OurStates, child.state.name) < 0) continue;
            Motion motion = child.state.motion;
            sm.RemoveState(child.state);
            if (motion is BlendTree) Object.DestroyImmediate(motion, true);
        }
    }

    private static void EnsureParameter(AnimatorController controller, string name, AnimatorControllerParameterType type)
    {
        foreach (AnimatorControllerParameter p in controller.parameters)
            if (p.name == name) return;
        controller.AddParameter(name, type);
    }

    private static AnimationClip Clip(string fileName)
    {
        foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(ClipFolder + fileName))
            if (asset is AnimationClip clip && !clip.name.StartsWith("__preview__"))
                return clip;
        return null;
    }
}
