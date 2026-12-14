using UnityEngine;

/// <summary>
/// FpsPlayer の、体の音(足音・ジャンプ・着地・装備・息)と、足元の材質
/// </summary>
public partial class FpsPlayer
{
    /// <summary>
    /// 体の音の音源。無ければ、parent の子に作る(子にすると、ほかの人の足音を、壁の向こうでこもらせられる)。
    /// 音の種類の音量と、壁の向こうのこもりは、SoundChannel が合わせる(インスペクターで入れた音源が、体のルートにあるときは付けない)
    /// </summary>
    private AudioSource SetupAudioSource(AudioSource existing, string name, Transform parent, Vector3 localPosition, float maxDistance, SoundCategory category)
    {
        AudioSource src = existing;
        if (src == null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 1f;
            src.maxDistance = maxDistance;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
        }
        if (src.gameObject != gameObject && src.GetComponent<SoundChannel>() == null)
            src.gameObject.AddComponent<SoundChannel>().category = category;
        return src;
    }

    private void PlayFootstep()
    {
        float pitch = Random.Range(footstepPitchMin, footstepPitchMax);
        float volume = footstepVolume * Random.Range(0.85f, 1f);
        if (State == PlayerState.Crouch) volume *= 0.6f;
        else if (State == PlayerState.Prone) volume *= 0.3f;

        if (State == PlayerState.Sprint)
            PlaySurfaceClip(footstepAudioSource, volume, pitch,
                sprintConcreteClips, sprintGrassClips, sprintWoodClips, sprintMetalClips, sprintDefaultClips, walkDefaultClips);
        else
            PlaySurfaceClip(footstepAudioSource, volume, pitch,
                walkConcreteClips, walkGrassClips, walkWoodClips, walkMetalClips, walkDefaultClips);

        float loud = volume / Mathf.Max(footstepVolume, 0.01f) * (State == PlayerState.Sprint ? 2f : 1f);   // 立って歩くと 1
        PlayGear(State == PlayerState.Sprint ? gearSprintMultiplier : State == PlayerState.Crouch ? 0.6f : State == PlayerState.Prone ? 0.3f : 1f);
        SoundEvents.Emit(transform.position, footstepHearingRadius * loud, gameObject, SoundKind.Footstep);
    }

    // ---------------- 装備の音・息の音 ----------------

    /// <summary>装備の音を、少し遅れて鳴らす(scale = 大きさの倍率)</summary>
    private void PlayGear(float scale)
    {
        if (gearClips == null || gearClips.Length == 0 || scale <= 0f) return;
        gearPlayTime = Time.time + gearDelay;
        gearPlayVolume = gearVolume * scale * Random.Range(0.8f, 1f);
    }

    private void UpdateGearAndBreath()
    {
        if (gearPlayTime >= 0f && Time.time >= gearPlayTime)
        {
            gearPlayTime = -1f;
            AudioClip clip = gearClips != null && gearClips.Length > 0 ? gearClips[Random.Range(0, gearClips.Length)] : null;
            if (clip != null && gearAudioSource != null)
            {
                gearAudioSource.pitch = Random.Range(0.93f, 1.07f);
                gearAudioSource.PlayOneShot(clip, Mathf.Clamp01(gearPlayVolume));
            }
        }

        // 息: スタミナが減るほど、速く・大きく。吸う・吐くを交互に
        float tired = Mathf.InverseLerp(breathStartStamina, 0f, StaminaRatio);   // 0 = 聞こえない、1 = スタミナ 0
        if (tired <= 0f || breathAudioSource == null) { breathInNext = true; return; }
        if (Time.time < nextBreathTime) return;
        AudioClip[] list = breathInNext ? breathInClips : breathOutClips;
        if (list == null || list.Length == 0) list = breathInNext ? breathOutClips : breathInClips;
        breathInNext = !breathInNext;
        nextBreathTime = Time.time + Mathf.Lerp(breathCycle.y, breathCycle.x, tired) * 0.5f * Random.Range(0.9f, 1.1f);
        if (list == null || list.Length == 0) return;
        AudioClip breath = list[Random.Range(0, list.Length)];
        if (breath == null) return;
        float vol = breathVolume * Mathf.Lerp(0.4f, 1f, tired) * (IsAiming ? breathAdsScale : 1f);
        breathAudioSource.PlayOneShot(breath, Mathf.Clamp01(vol));
    }

    // ============================================================
    // 着地音 / 地面判定
    // ============================================================
    private enum Surface { Default, Concrete, Grass, Wood, Metal }

    private void PlayLandSound(float impactSpeed)
    {
        float t = Mathf.Clamp01((impactSpeed - 0.5f) / 9.5f);
        float stanceScale = stance == PlayerState.Crouch ? 0.6f : stance == PlayerState.Prone ? 0.3f : 1f;
        float volume = Mathf.Lerp(0.3f, 1f, t) * landVolume * stanceScale;
        PlaySurfaceClip(landAudioSource, volume, Mathf.Lerp(1.1f, 0.85f, t),
            landConcreteClips, landGrassClips, landWoodClips, landMetalClips, landDefaultClips);
        PlayGear(Mathf.Lerp(0.6f, 1.8f, t) * stanceScale);
        SoundEvents.Emit(transform.position, footstepHearingRadius * Mathf.Lerp(1f, 2.5f, t) * stanceScale, gameObject, SoundKind.Landing);
    }

    private void PlaySurfaceClip(AudioSource source, float volume, float pitch,
        AudioClip[] concrete, AudioClip[] grass, AudioClip[] wood, AudioClip[] metal, AudioClip[] fallback,
        AudioClip[] lastResort = null)
    {
        if (source == null) return;

        AudioClip[] clips;
        switch (DetectSurface())
        {
            case Surface.Concrete: clips = concrete; break;
            case Surface.Grass: clips = grass; break;
            case Surface.Wood: clips = wood; break;
            case Surface.Metal: clips = metal; break;
            default: clips = fallback; break;
        }
        if (clips == null || clips.Length == 0) clips = fallback;
        if (clips == null || clips.Length == 0) clips = lastResort;
        if (clips == null || clips.Length == 0) return;

        source.pitch = pitch;
        source.PlayOneShot(clips[Random.Range(0, clips.Length)], Mathf.Clamp01(volume));
    }

    /// <summary>足元のコライダーのタグ → なければマテリアル名 で地面の種類を判定。</summary>
    private Surface DetectSurface()
    {
        if (!Physics.Raycast(transform.position + Vector3.up * 0.1f, Vector3.down, out RaycastHit hit, 0.25f))
            return Surface.Default;

        // タグ → 物理マテリアルの名前 → 地形のレイヤーの名前 の順に調べる(着弾音と同じ調べ方)。土などは、Default の足音
        switch (Surfaces.Of(hit.collider, hit.point))
        {
            case SurfaceKind.Concrete: return Surface.Concrete;
            case SurfaceKind.Grass: return Surface.Grass;
            case SurfaceKind.Wood: return Surface.Wood;
            case SurfaceKind.Metal: return Surface.Metal;
            default: return Surface.Default;
        }
    }
}
