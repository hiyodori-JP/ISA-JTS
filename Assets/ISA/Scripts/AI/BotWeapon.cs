using System;
using UnityEngine;

/// <summary>
/// ボットの銃。プレイヤーの WeaponSystem(入力とカメラに結びついている)とは別に、発射・弾数・リロードだけを持つ。
/// 弾・銃声・音の知らせは、プレイヤーと同じもの(Projectile / AmmoLevel / GunshotAcoustics / SoundEvents)を使うので、
/// 弾の物理・傷の重さ・跳弾・サプレッション・聞こえ方は、プレイヤーの撃つ弾と同じになる。
/// 武器の見た目(モデル・構えのアニメーション)は、まだ持たない。
/// </summary>
public class BotWeapon : MonoBehaviour
{
    [Tooltip("使う武器のデータ(プレイヤーと同じ WeaponDef)")]
    public WeaponDef weapon;
    [Tooltip("銃口。空なら、体の前・胸の高さから撃つ(武器のモデルを付けたら、銃口の Transform を入れる)")]
    public Transform muzzle;
    [Tooltip("銃口が無いときの、胸の高さ(足元から m)と、体の前への距離(m)")]
    public float fallbackHeight = 1.35f;
    public float fallbackForward = 0.6f;
    [Tooltip("マガジンの弾数の上限(武器データの magazineSize が、これより大きければ、こちらを使う。テスト用に 1000 発になっているため)")]
    public int magazineCap = 30;
    [Tooltip("予備のマガジンの数。-1 なら、武器データの startingMagazines")]
    public int spareMagazines = -1;

    public int AmmoInMagazine { get; private set; }
    public int SpareMagazines { get; private set; }
    public bool IsReloading => Time.time < reloadEndTime;
    public bool HasAmmo => AmmoInMagazine > 0;
    public bool OutOfAmmo => AmmoInMagazine <= 0 && SpareMagazines <= 0;
    public bool CanFire => weapon != null && !IsReloading && HasAmmo && Time.time >= nextFireTime;
    public int MagazineSize => weapon == null ? 0 : Mathf.Min(weapon.magazineSize, magazineCap);

    public event Action Fired;
    public event Action ReloadStarted;

    private float nextFireTime;
    private float reloadEndTime = -1f;
    private int tracerCounter;
    private Collider[] ownColliders;

    [Tooltip("武器のモデルを持たせる場所(手の骨など)。空なら、胸の前に、自動で置く")]
    public Transform hold;
    [Tooltip("武器のモデルを見せる(武器データの weaponPrefab)")]
    public bool showModel = true;
    [Tooltip("hold が空のとき、胸の前の位置(体から見て)")]
    public Vector3 fallbackHoldPosition = new Vector3(0.12f, 1.3f, 0.25f);

    private GameObject model;

    void Awake()
    {
#if UNITY_EDITOR
        // 武器が空なら、エディタでは M4A1 を使う(ゲームを書き出すときは、必ず weapon を入れる)
        if (weapon == null) weapon = UnityEditor.AssetDatabase.LoadAssetAtPath<WeaponDef>("Assets/ISA/Data/WeaponsData/M4A1_Data.asset");
#endif
        BuildModel();
        ownColliders = GetComponentsInChildren<Collider>(true);
        if (weapon != null)
        {
            AmmoInMagazine = MagazineSize;
            SpareMagazines = spareMagazines >= 0 ? spareMagazines : Mathf.Max(weapon.startingMagazines - 1, 0);
        }
    }

    /// <summary>武器のモデルを作って持たせる。銃口は、モデルの FirePoint(無ければ、自動の位置)</summary>
    private void BuildModel()
    {
        if (!showModel || weapon == null || weapon.weaponPrefab == null || model != null) return;
        if (hold == null)
        {
            var h = new GameObject("WeaponHold");
            h.transform.SetParent(transform, false);
            h.transform.localPosition = fallbackHoldPosition;
            hold = h.transform;
        }
        model = Instantiate(weapon.weaponPrefab, hold);
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        model.transform.localScale = Vector3.one * weapon.weaponScale;
        foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) c.enabled = false;   // 見た目だけ(当たり判定は、体の部位のコライダー)
        if (muzzle == null) muzzle = FindDeep(model.transform, "FirePoint");
    }

    private static Transform FindDeep(Transform root, string name)
    {
        if (string.Equals(root.name, name, StringComparison.OrdinalIgnoreCase)) return root;
        foreach (Transform child in root)
        {
            Transform found = FindDeep(child, name);
            if (found != null) return found;
        }
        return null;
    }

    void Update()
    {
        // リロードが終わったら、弾を入れる
        if (reloadEndTime > 0f && Time.time >= reloadEndTime)
        {
            reloadEndTime = -1f;
            AmmoInMagazine = MagazineSize;
        }
    }

    public Vector3 MuzzlePosition => muzzle != null ? muzzle.position : transform.position + Vector3.up * fallbackHeight + transform.forward * fallbackForward;

    /// <summary>リロードを始める。始められたら true(予備が無い・もう始めているときは false)</summary>
    public bool Reload()
    {
        if (weapon == null || IsReloading || SpareMagazines <= 0 || AmmoInMagazine >= MagazineSize) return false;
        SpareMagazines--;
        // 弾が残っていれば短い(薬室に 1 発残る)
        reloadEndTime = Time.time + (AmmoInMagazine > 0 ? weapon.tacticalReloadTime : weapon.reloadTime);
        // リロード中は撃てない。弾は、終わるまで、入っていない扱い(残りの弾は捨てる)
        AmmoInMagazine = 0;
        ReloadStarted?.Invoke();
        return true;
    }

    /// <summary>
    /// target(撃つ点)に向けて、1 発撃つ。inaccuracyDeg = 狙いのばらつき(度。円錐の半径)。
    /// 弾の落下は、飛ぶ時間から見込んで、あらかじめ上へ向ける。撃てなければ false
    /// </summary>
    public bool Fire(Vector3 target, float inaccuracyDeg)
    {
        if (!CanFire) return false;
        var data = weapon;
        nextFireTime = Time.time + data.FireInterval;
        AmmoInMagazine--;

        Vector3 pos = MuzzlePosition;
        Vector3 toTarget = target - pos;
        float distance = Mathf.Max(toTarget.magnitude, 1f);

        // 落下の見込み: 飛ぶ時間 t = 距離 ÷ 平均の速さ、落ちる量 = g t² / 2
        float g = -Physics.gravity.y * data.bulletGravityMultiplier;
        float t = distance / Mathf.Max(data.AverageBulletSpeed(distance), 1f);
        Vector3 aimAt = target + Vector3.up * (0.5f * g * t * t);

        Vector3 dir = (aimAt - pos).normalized;
        if (inaccuracyDeg > 0f)
        {
            // 円の中で一様にばらつかせる
            Vector2 r = UnityEngine.Random.insideUnitCircle * inaccuracyDeg;
            dir = Quaternion.AngleAxis(r.x, Vector3.up) * Quaternion.AngleAxis(r.y, Vector3.Cross(dir, Vector3.up).normalized) * dir;
        }
        Quaternion rot = Quaternion.LookRotation(dir);

        SpawnBullet(pos, rot, dir);
        PlayEffects(pos, dir);
        Fired?.Invoke();
        return true;
    }

    private void SpawnBullet(Vector3 pos, Quaternion rot, Vector3 dir)
    {
        var data = weapon;
        if (data.bulletPrefab == null) return;
        GameObject bullet = Pool.Spawn(data.bulletPrefab, pos, rot, data.bulletLifeTime);

        // 自分の体とは、ぶつからない
        if (ownColliders != null)
            foreach (Collider bulletCol in bullet.GetComponentsInChildren<Collider>())
                foreach (Collider own in ownColliders)
                    if (own != null) Physics.IgnoreCollision(bulletCol, own);

        var rb = bullet.GetComponent<Rigidbody>();
        if (rb != null) rb.linearVelocity = dir * data.bulletSpeed;

        var projectile = bullet.GetComponent<Projectile>();
        if (projectile != null)
        {
            projectile.severity = AmmoLevel.Severity(data.ammoLevel);
            projectile.gravityMultiplier = data.bulletGravityMultiplier;
            projectile.dragPerMeter = data.BulletDragPerMeter;
            projectile.owner = gameObject;
            projectile.crackSound = data.crackSound;
            projectile.weapon = data;
        }

        var tracer = bullet.GetComponent<BulletTracer>();
        tracerCounter++;
        bool isTracer = data.tracer && (data.tracerInterval <= 1 || tracerCounter % data.tracerInterval == 0);
        if (isTracer)
        {
            if (tracer == null) tracer = bullet.AddComponent<BulletTracer>();
            tracer.Init(pos, data);
        }
        else if (tracer != null) tracer.Hide();
    }

    private void PlayEffects(Vector3 pos, Vector3 dir)
    {
        var data = weapon;
        if (data.muzzleFlash != null)
            Pool.Spawn(data.muzzleFlash.gameObject, pos, Quaternion.LookRotation(dir));
        // 銃声は、プレイヤーの耳には、位置・遅れ・こだまつきで届く(isLocal = false)
        GunshotAcoustics.Play(pos, dir, data, false);
        // ほかのボットに聞こえる音の知らせ(プレイヤーの射撃と同じ)
        SoundEvents.Emit(pos, data.gunshotHearingRadius * data.hearingLoudness, gameObject, SoundKind.Gunshot);
    }
}
