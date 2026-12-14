using UnityEngine;

/// <summary>AI が聞く音の種類</summary>
public enum SoundKind { Gunshot, Impact, Footstep, Landing, Handling }

/// <summary>AI が聞く音。position で鳴り、radius(m)以内なら聞こえる(間に壁があれば、半分の距離まで)</summary>
public struct HeardSound
{
    public Vector3 position;
    public float radius;
    public GameObject source;   // 音を出した人(撃った人・歩いた人)。わからなければ null
    public SoundKind kind;
    public float time;
}

/// <summary>
/// AI が聞く音の知らせ。銃声・着弾・足音・着地・銃の操作の音が鳴ると、Emitted で知らせる。
/// ボットは Emitted に登録して、CanHear で聞こえたかを確かめ、音のした方を向く・警戒する、などに使う
/// (耳に聞こえる音とは別。音のファイルが無くても知らせる)。
/// </summary>
public static class SoundEvents
{
    public static event System.Action<HeardSound> Emitted;

    public static void Emit(Vector3 position, float radius, GameObject source, SoundKind kind)
    {
        // 撃った人は、銃口の閃光で、見つかりやすくなる(音が聞こえるかどうかに関係なく)
        if (kind == SoundKind.Gunshot && source != null)
        {
            Team shooter = source.GetComponentInParent<Team>();
            if (shooter != null) shooter.MarkFired();
        }
        if (radius <= 0f || Emitted == null) return;
        Emitted(new HeardSound { position = position, radius = radius, source = source, kind = kind, time = Time.time });
    }

    /// <summary>ear の位置で、この音が聞こえるか。間に壁や丘があれば、聞こえる距離が半分になる</summary>
    public static bool CanHear(in HeardSound sound, Vector3 ear)
    {
        float distance = Vector3.Distance(sound.position, ear);
        if (distance > sound.radius) return false;
        if (distance <= sound.radius * 0.5f) return true;
        return !GunshotAcoustics.Occluded(ear, sound.position);
    }
}
