using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// WeaponSystem の、音源と、銃の操作音・覗き込みの音
/// </summary>
public partial class WeaponSystem
{
    /// <summary>耳元で鳴らす音源(位置なし)。子に作り、音の種類の音量に合わせる</summary>
    private AudioSource CreateEarSource(string name, SoundCategory category)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var src = go.AddComponent<AudioSource>();
        src.spatialBlend = 0f;
        src.playOnAwake = false;
        var channel = go.AddComponent<SoundChannel>();
        channel.category = category;
        channel.occlusion = false;
        return src;
    }

    /// <summary>
    /// 銃の位置から鳴らす音源(覗き込みの音)。毎フレーム、銃の握り(Socket_Hand_Right。無ければ銃)の位置へ動かす。
    /// すぐ近くの音なので、距離ではほとんど小さくならない。ほかの人には、銃の位置から聞こえる(壁の向こうではこもる)
    /// </summary>
    private AudioSource CreateGunSource(string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var src = go.AddComponent<AudioSource>();
        src.playOnAwake = false;
        src.spatialBlend = 0.7f;
        src.spread = 60f;   // 近くの音は、一点からではなく、少し広がって聞こえる
        src.dopplerLevel = 0f;
        src.rolloffMode = AudioRolloffMode.Logarithmic;
        src.minDistance = 0.5f;   // 耳から 50cm までは小さくならない(銃は頬のすぐ横)
        src.maxDistance = 8f;
        go.AddComponent<SoundChannel>().category = SoundCategory.Foley;
        return src;
    }

    /// <summary>銃の位置から鳴らす音源を、銃の握りの位置へ動かす</summary>
    private void FollowGunSources()
    {
        if (adsSfx == null || WeaponTransform == null) return;
        Transform at = rightGrip != null ? rightGrip : WeaponTransform;
        adsSfx.transform.position = at.position;
    }

    /// <summary>基本の音と、ほかの何種類か(空の欄は除く)から、ランダムに1つ</summary>
    private static AudioClip PickClip(AudioClip main, AudioClip[] others)
    {
        int count = main != null ? 1 : 0;
        if (others != null) foreach (AudioClip c in others) if (c != null) count++;
        if (count == 0) return null;
        int pick = Random.Range(0, count);
        if (main != null && pick-- == 0) return main;
        foreach (AudioClip c in others)
        {
            if (c == null) continue;
            if (pick-- == 0) return c;
        }
        return main;
    }

    /// <summary>銃の操作音を、耳元で鳴らす(AI にも知らせる)</summary>
    private void PlayHandling(AudioClip clip)
    {
        var data = CurrentWeaponData;
        if (data == null) return;
        SoundEvents.Emit(transform.position, data.handlingHearingRadius, gameObject, SoundKind.Handling);
        if (clip != null && sfx != null) sfx.PlayOneShot(clip, data.handlingVolume);
    }

    /// <summary>
    /// 銃の操作音を、名前で鳴らす(アニメーションのイベントから呼ぶ)。
    /// 名前: MagOut / MagIn / BoltRelease / ChargingHandle / BoltLock / DryFire / Selector / Draw / Holster
    /// </summary>
    public void PlayHandlingSound(string name)
    {
        var data = CurrentWeaponData;
        if (data == null) return;
        switch (name)
        {
            // リロード中は、マガジン・薬室の手順も進める(弾の数が変わる)。リロード中でなければ、音と部品の動きだけ
            case "MagOut":
                if (State == WeaponState.Reloading) { if (!reloadMagOutDone) DoMagOut(); }
                else { PlayHandling(data.magOutSound); if (parts != null) parts.OnMagOut(false); }
                break;
            case "MagIn":
                if (State == WeaponState.Reloading) { if (!reloadMagInDone) DoMagIn(); }
                else { PlayHandling(data.magInSound); if (parts != null) parts.OnMagIn(); }
                break;
            case "ChargingHandle":
            case "BoltRelease":
                if (State == WeaponState.Reloading) { if (!reloadChamberDone) DoChamber(); }
                else if (name == "BoltRelease") { PlayHandling(data.boltReleaseSound); if (parts != null) parts.OnBoltRelease(); }
                else if (parts != null) parts.OnChargingHandle();
                break;
            case "BoltLock": PlayHandling(data.boltLockSound); break;
            case "DryFire": PlayHandling(data.dryFireSound); break;
            case "Selector": PlayHandling(data.selectorSound); break;
            case "Draw": PlayHandling(data.drawSound); break;
            case "Holster": PlayHandling(data.holsterSound); break;
            default: Debug.LogWarning($"[WeaponSystem] 操作音の名前が違う: {name}"); break;
        }
    }

    // ============================================================
    // ADS の切り替わり(音とスコープ)
    // ============================================================
    private void HandleAimChange()
    {
        bool aiming = player.IsAiming;
        if (aiming == wasAiming) return;
        wasAiming = aiming;

        var data = CurrentWeaponData;
        AudioClip clip = aiming ? PickClip(data.adsStartSound, data.adsStartVariations) : PickClip(data.adsEndSound, data.adsEndVariations);
        if (clip != null && adsSfx != null)
        {
            // 銃の位置から鳴らす。構えの途中で切り替えたときは、銃を少ししか動かさないので、小さく鳴らす
            float travel = Mathf.Clamp01(aiming ? 1f - aimBlend : aimBlend);
            float volume = data.adsVolume * Mathf.Lerp(data.adsSoundMinTravelVolume, 1f, travel)
                           * Mathf.Pow(10f, Random.Range(-data.adsSoundVolumeVariationDb, data.adsSoundVolumeVariationDb) / 20f);
            FollowGunSources();
            adsSfx.spatialBlend = data.adsSoundSpatialBlend;
            adsSfx.pitch = 1f + Random.Range(-data.adsSoundPitchVariation, data.adsSoundPitchVariation);
            adsSfx.PlayOneShot(clip, Mathf.Clamp01(volume));
        }
        if (scope != null) scope.SetScoped(aiming && data.usePipScope);
    }
}
