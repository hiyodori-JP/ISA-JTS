using UnityEngine;

/// <summary>排出された薬莢。床や壁に当たると、跳ねるたびに小さくなる音を鳴らす。</summary>
public class ShellCasing : MonoBehaviour
{
    public AudioClip[] dropClips;
    public float volume = 0.4f;

    private int bounces;

    void OnEnable()
    {
        bounces = 0;   // 薬莢は使い回す(Pool)ので、出すたびに数え直す
    }

    void OnCollisionEnter(Collision collision)
    {
        if (dropClips == null || dropClips.Length == 0 || bounces >= 3) return;
        float speed = collision.relativeVelocity.magnitude;
        if (speed < 0.4f) return;

        // 1回目が一番大きく、跳ねるたびに小さく
        float v = volume * Mathf.Clamp01(speed / 3f) / (1 + bounces);
        AudioClip clip = dropClips[Random.Range(0, dropClips.Length)];
        if (clip != null) AudioSource.PlayClipAtPoint(clip, transform.position, v);
        bounces++;
    }
}
