using UnityEngine;

/// <summary>
/// WeaponSystem の、動作(リロード・アタッチメントの付け外し)の進行。
/// 動作は ActionDef(時間と手順)で表し、ActionRunner が時間で進める。手順の時刻が来たときだけ、銃の状態(WeaponInstance)や持ち物が変わる。
/// 動作は、途中で中断できる(持ち替え・ダッシュ)。そのとき、実行済みの手順の結果は残る
/// (例: マガジンを抜いたところで止めれば、マガジンが抜けたまま。もう一度リロードすると、差すところから続く)。
/// </summary>
public partial class WeaponSystem
{
    private enum ActionKind { None, Reload, Attach }

    private readonly ActionRunner runner = new ActionRunner();
    private ActionKind actionKind;

    /// <summary>今の動作の進み具合(0〜1)。動作中でなければ 0</summary>
    public float ActionProgress => runner.Progress(Time.time);
    /// <summary>リロード・付け外しなど、動作の途中か</summary>
    public bool IsActing => runner.Running;

    private void InitActions()
    {
        runner.StepReached += OnActionStep;
        runner.Finished += OnActionFinished;
        runner.Interrupted += OnActionInterrupted;
    }

    /// <summary>動作を始める。構えは解かれ、動作中は構えられない</summary>
    private void BeginAction(ActionKind kind, ActionDef plan, bool timedSteps)
    {
        runner.Begin(plan, Time.time, timedSteps);   // 動いている動作があれば、先に中断される
        actionKind = kind;
        State = kind == ActionKind.Reload ? WeaponState.Reloading : WeaponState.Attaching;
        burstRemaining = 0;
        player.ForceStopAiming();
        player.AimLocked = true;
    }

    /// <summary>動作を中断する(していなければ false)。持ち替え・ダッシュ・リロードのやり直しなどで呼ぶ</summary>
    public bool InterruptAction() => runner.Interrupt();

    /// <summary>毎フレーム: ダッシュで中断し、時間を進める</summary>
    private void UpdateActions()
    {
        if (runner.Running && player.State == FpsPlayer.PlayerState.Sprint) runner.Interrupt();
        runner.Tick(Time.time);
    }

    private void OnActionStep(ActionDef def, ActionStep step)
    {
        switch (step.kind)
        {
            case ActionStepKind.MagOut: DoMagOut(); break;
            case ActionStepKind.MagIn: DoMagIn(); break;
            case ActionStepKind.Chamber: DoChamber(); break;
            case ActionStepKind.AttachApply: ApplyPendingAttachment(); break;
        }
    }

    private void OnActionFinished(ActionDef def)
    {
        if (actionKind == ActionKind.Reload) FinishReload();
        else if (actionKind == ActionKind.Attach) ApplyPendingAttachment();   // 手順が来ていなければ、ここで済ませる
        EndAction();
    }

    private void OnActionInterrupted(ActionDef def)
    {
        if (actionKind == ActionKind.Attach) pendingAttachActive = false;   // まだ付け外しの手順に届いていなければ、何も変わらない
        EndAction();
    }

    private void EndAction()
    {
        actionKind = ActionKind.None;
        if (State == WeaponState.Reloading || State == WeaponState.Attaching) State = WeaponState.Idle;
        if (player != null) player.AimLocked = false;
    }

    // ============================================================
    // アタッチメントの付け外し
    // ============================================================
    private AttachmentSlot pendingAttachSlot;
    private AttachmentDef pendingAttachDef;
    private bool pendingAttachActive;

    /// <summary>アタッチメントが付け外しされた回数(画面が、立体の銃を作り直すために見る)</summary>
    public int AttachmentVersion { get; private set; }

    /// <summary>付け外しできない理由(できるなら空)</summary>
    public string ModifyBlockedReason =>
        State == WeaponState.Reloading ? "リロード中は変更できません"
        : State == WeaponState.Attaching ? "付け外しの途中です"
        : State == WeaponState.Switching || pendingIndex >= 0 ? "持ち替え中は変更できません"
        : "";

    /// <summary>
    /// その場所にアタッチメントを付ける(def = null なら外す)。時間のかかる動作として始める(Attach Time 秒)。
    /// 動作の途中で持ち替えなどをすると、中断され、まだ何も変わっていなければ元のまま。動作を始められたら true
    /// </summary>
    public bool SetAttachment(AttachmentSlot slot, AttachmentDef def)
    {
        if (loadouts == null || !CanModify || !CurrentSlotAvailable(slot)) return false;
        if (def != null && def.slot != slot) return false;
        WeaponLoadout lo = loadouts[CurrentIndex];
        AttachmentDef current = lo.Get(slot);
        if (current == def) return true;
        if (def != null && Inventory.Count(def) <= 0) return false;   // 持っていない

        AttachmentDef worked = def != null ? def : current;   // 付ける物(外すときは、外す物)
        float time = worked != null ? worked.attachTime : 0f;
        if (time <= 0f)
        {
            ApplyAttachmentChange(slot, def);
            return true;
        }
        pendingAttachSlot = slot;
        pendingAttachDef = def;
        pendingAttachActive = true;
        BeginAction(ActionKind.Attach, new ActionDef("Attach_" + slot, time).Add(ActionStepKind.AttachApply, 0.6f), true);
        PlayHandling(def != null ? worked.attachSound : worked.detachSound);
        return true;
    }

    private void ApplyPendingAttachment()
    {
        if (!pendingAttachActive) return;
        pendingAttachActive = false;
        ApplyAttachmentChange(pendingAttachSlot, pendingAttachDef);
    }

    /// <summary>持ち物と銃の状態を、実際に書き換える(前に付いていたものは、インベントリに戻る)</summary>
    private bool ApplyAttachmentChange(AttachmentSlot slot, AttachmentDef def)
    {
        WeaponLoadout lo = loadouts[CurrentIndex];
        if (def != null && !Inventory.Remove(def)) return false;   // 持っていない
        AttachmentDef old = lo.Get(slot);
        if (old != null) Inventory.Add(old);
        lo.Set(slot, def);
        if (slot == AttachmentSlot.TopRail) lo.railPosition = -1f;   // 新しく付けたものは、初めの位置
        RebuildCurrentWeapon();
        AttachmentVersion++;
        return true;
    }
}
