using System;
using System.Collections.Generic;

/// <summary>動作の中の 1 つの手順の種類</summary>
public enum ActionStepKind
{
    MagOut,        // マガジンを抜く
    MagIn,         // マガジンを差す
    Chamber,       // 薬室へ弾を送る(ボルトが止まっていればボルトリリース、そうでなければチャージングハンドル)
    AttachApply,   // アタッチメントを付ける・外す(ここで、持ち物と銃の状態が変わる)
}

/// <summary>動作の手順 1 つ。at = 動作の始め(0)から終わり(1)のどこで起きるか</summary>
[Serializable]
public struct ActionStep
{
    public ActionStepKind kind;
    public float at;
    public ActionStep(ActionStepKind kind, float at) { this.kind = kind; this.at = at; }
}

/// <summary>
/// 動作(リロード・アタッチメントの付け外し)の設計。かかる時間と、手順の列。
/// 手順を実行したときだけ、銃の状態(WeaponInstance)が変わる。だから、途中で止めても、そこまでの状態は正しく残り、あとから続きができる
/// </summary>
[Serializable]
public class ActionDef
{
    public string actionName;
    public float duration = 1f;
    public bool interruptible = true;
    public List<ActionStep> steps = new List<ActionStep>();

    public ActionDef(string name, float duration, bool interruptible = true)
    {
        actionName = name;
        this.duration = duration;
        this.interruptible = interruptible;
    }

    public ActionDef Add(ActionStepKind kind, float at)
    {
        steps.Add(new ActionStep(kind, at));
        steps.Sort((a, b) => a.at.CompareTo(b.at));
        return this;
    }
}

/// <summary>
/// 動作を時間で進める状態機械(Unity には関わらない。時間 now を渡して使う)。
/// 手順の時刻になったら StepReached を呼び、終わったら Finished、途中で止めたら Interrupted を呼ぶ。
/// timed = false なら、時刻では手順を進めない(アニメのイベントが進める)。その場合も、終わりの時刻に Finished が来る
/// </summary>
public class ActionRunner
{
    public ActionDef Def { get; private set; }
    public bool Running { get; private set; }
    public float StartTime { get; private set; }
    public int NextStep { get; private set; }
    private bool timed = true;

    public event Action<ActionDef, ActionStep> StepReached;
    public event Action<ActionDef> Finished;
    public event Action<ActionDef> Interrupted;

    /// <summary>始める。いま動いている動作があれば、中断する</summary>
    public void Begin(ActionDef def, float now, bool timedSteps = true)
    {
        if (Running) Interrupt();
        Def = def;
        StartTime = now;
        NextStep = 0;
        timed = timedSteps;
        Running = true;
    }

    /// <summary>進み具合(0〜1)</summary>
    public float Progress(float now) => Running && Def != null ? Mathf01((now - StartTime) / Math.Max(Def.duration, 0.001f)) : 0f;

    /// <summary>毎フレーム呼ぶ</summary>
    public void Tick(float now)
    {
        if (!Running) return;
        float p = Progress(now);
        if (timed)
        {
            while (Running && NextStep < Def.steps.Count && Def.steps[NextStep].at <= p)
            {
                ActionStep s = Def.steps[NextStep++];
                StepReached?.Invoke(Def, s);
            }
        }
        if (Running && p >= 1f)
        {
            ActionDef d = Def;
            Running = false;
            Finished?.Invoke(d);
        }
    }

    /// <summary>途中で止める(これまでに実行した手順の結果は、そのまま残る)。止められない動作なら false</summary>
    public bool Interrupt()
    {
        if (!Running) return false;
        if (Def != null && !Def.interruptible) return false;
        ActionDef d = Def;
        Running = false;
        Interrupted?.Invoke(d);
        return true;
    }

    private static float Mathf01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
}
