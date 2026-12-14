using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ボットの状態を、Animator のパラメータへ渡す橋渡し。アニメーションの中身(コントローラー・クリップ)は、まだ無くてよい。
/// パラメータ名は、プレイヤー(FpsPlayer.Animation)と同じ。後で、プレイヤーのコントローラーを流用してもよいし、ボット用を作ってもよい。
/// コントローラーに無いパラメータは、何もしない(警告も出ない)。Animator が無ければ、何もしない。
///
///   Float   Speed / SpeedNormalized(0〜1。走る速さが 1) / MoveX(右 +) / MoveZ(前 +)(体から見た、動く向き。-1〜1)
///   Int     Stance(0 立ち / 1 しゃがみ / 2 伏せ)
///   Bool    IsMoving / IsSprinting / IsAiming / IsCrouching / IsProne / IsGrounded / IsDead
///   Trigger Fire / Reload
/// </summary>
[RequireComponent(typeof(BotBrain))]
public class BotAnimation : MonoBehaviour
{
    [Tooltip("動かす Animator。空なら、子から探す")]
    public Animator animator;
    [Tooltip("動きの向きの値のなめらかさ(秒)")]
    public float moveSmoothTime = 0.1f;

    private BotBrain brain;
    private BotWeapon weapon;
    private Health health;
    private readonly HashSet<string> parameters = new HashSet<string>();
    private float moveX, moveZ, velX, velZ;
    private bool deadSent;

    void Awake()
    {
        brain = GetComponent<BotBrain>();
        weapon = GetComponent<BotWeapon>();
        health = GetComponent<Health>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        CacheParameters();
    }

    void OnEnable()
    {
        if (weapon != null) { weapon.Fired += OnFired; weapon.ReloadStarted += OnReload; }
    }

    void OnDisable()
    {
        if (weapon != null) { weapon.Fired -= OnFired; weapon.ReloadStarted -= OnReload; }
    }

    private void CacheParameters()
    {
        parameters.Clear();
        if (animator == null || animator.runtimeAnimatorController == null) return;
        foreach (AnimatorControllerParameter p in animator.parameters) parameters.Add(p.name);
    }

    void Update()
    {
        if (animator == null || !animator.enabled) return;   // ラグドール中は、アニメーターが止まる
        if (parameters.Count == 0) CacheParameters();

        float runSpeed = Mathf.Max(brain.runSpeed, 0.1f);
        Vector3 lv = brain.LocalVelocity / runSpeed;
        moveX = Mathf.SmoothDamp(moveX, Mathf.Clamp(lv.x, -1f, 1f), ref velX, moveSmoothTime);
        moveZ = Mathf.SmoothDamp(moveZ, Mathf.Clamp(lv.z, -1f, 1f), ref velZ, moveSmoothTime);

        SetFloat("Speed", brain.PlanarSpeed);
        SetFloat("SpeedNormalized", Mathf.Clamp01(brain.PlanarSpeed / runSpeed));
        SetFloat("MoveX", moveX);
        SetFloat("MoveZ", moveZ);
        SetInt("Stance", brain.Stance);
        SetBool("IsCrouching", brain.Stance == 1);
        SetBool("IsProne", brain.Stance == 2);
        SetBool("IsMoving", brain.PlanarSpeed > 0.1f);
        SetBool("IsSprinting", brain.IsSprinting);
        SetBool("IsAiming", brain.IsAiming);
        SetBool("IsGrounded", true);
        SetBool("IsTreating", brain.IsTreating);
        SetFloat("Fear", brain.FearLevel);                 // 0〜1。震え・おびえた構え用
        SetBool("IsPanicked", brain.FearLevel >= 0.85f);
        SetBool("IsRetreating", brain.IsRetreating);
        SetBool("IsBlindFiring", brain.IsBlindFiring);
        SetBool("IsDead", brain.IsDead);
        if (brain.IsDead && !deadSent) { deadSent = true; Trigger("Dead"); }
    }

    private void OnFired() { Trigger("Fire"); }
    private void OnReload() { Trigger("Reload"); }

    private void Trigger(string name) { if (animator != null && animator.enabled && parameters.Contains(name)) animator.SetTrigger(name); }
    private void SetFloat(string name, float v) { if (parameters.Contains(name)) animator.SetFloat(name, v); }
    private void SetBool(string name, bool v) { if (parameters.Contains(name)) animator.SetBool(name, v); }
    private void SetInt(string name, int v) { if (parameters.Contains(name)) animator.SetInteger(name, v); }
}
