using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// GunshotAcoustics の、残響を鳴らす(撃った方向から・部屋の広さで混ぜる)
/// </summary>
public partial class GunshotAcoustics
{
    /// <summary>
    /// 残響を鳴らす(start が先なら、音が届くまで待つ)。directional の割合だけ、撃った方向(toShot)の隣り合う 2 つの音源から、
    /// 残りは周り全体(位置なし)から鳴らす。大きさの合計(エネルギー)は変わらない
    /// </summary>
    private void PlayTail(AudioClip clip, float volume, int band, double start, Vector3 toShot, float directional)
    {
        if (clip == null || volume <= 0.001f) return;
        directional = Mathf.Clamp01(directional);
        toShot.y = 0f;
        if (toShot.sqrMagnitude < 0.01f) directional = 0f;
        QueueTail(tailBands[band], clip, volume * Mathf.Sqrt(1f - directional), start);
        if (directional <= 0.001f) return;

        float yaw = Mathf.Atan2(toShot.x, toShot.z) * Mathf.Rad2Deg;
        if (yaw < 0f) yaw += 360f;
        float slot = yaw / (360f / TailDirections);
        int i0 = Mathf.FloorToInt(slot) % TailDirections;
        int i1 = (i0 + 1) % TailDirections;
        float f = slot - Mathf.Floor(slot);
        float dirVol = volume * Mathf.Sqrt(directional);
        QueueTail(tailDirSources[i0 * 3 + band], clip, dirVol * Mathf.Cos(f * Mathf.PI * 0.5f), start);
        QueueTail(tailDirSources[i1 * 3 + band], clip, dirVol * Mathf.Sin(f * Mathf.PI * 0.5f), start);
    }

    private void QueueTail(AudioSource source, AudioClip clip, float volume, double start)
    {
        if (source == null || volume <= 0.001f) return;
        if (start <= AudioSettings.dspTime) source.PlayOneShot(clip, volume);
        else pendingTails.Add(new PendingTail { start = start, clip = clip, volume = volume, source = source });
    }

    /// <summary>部屋の広さ(壁・天井までの平均の距離)に近い 2 段階と、混ぜる割合 w(0 = small だけ、1 = large だけ)</summary>
    private void RoomSizeBlend(float roomSize, out int small, out int large, out float w)
    {
        float scale = Mathf.Clamp(roomSize / Mathf.Max(roomReferenceSize, 0.1f), RoomSizeScale[0], RoomSizeScale[RoomSizeScale.Length - 1]);
        float level = Mathf.Log(scale, 2f);   // -1(半分)〜 0(目安)〜 1(倍)
        if (level <= 0f) { small = 0; large = 1; w = level + 1f; }
        else { small = 1; large = 2; w = level; }
    }

    /// <summary>狭い部屋ほど、残響を大きく(壁が近いほど、響きが逃げにくい)</summary>
    private float RoomLevel(float roomSize)
    {
        if (!roomSizeAffectsLevel) return 1f;
        return Mathf.Clamp(Mathf.Sqrt(Mathf.Max(roomReferenceSize, 0.1f) / Mathf.Max(roomSize, 0.1f)), 0.7f, 1.4f);
    }
}
