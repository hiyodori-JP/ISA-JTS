using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

/// <summary>
/// WeaponSystem の、アタッチメント(付け外し、武器のモデルへの取り付け、性能の反映)。
///  ・付けられる場所は、武器のプレハブにあるソケット(目印)で決まる。ソケットが無い場所は「なし」で、付けられない
///      上のレール: Socket_TopRail_Front(前端)・Socket_TopRail_Back(後端)。10mm ごとの溝のどこに付けるかを選べる
///      銃口: Socket_Muzzle / 下のレール: Socket_UnderRail / 左のレール: Socket_SideRail_Left / 右のレール: Socket_SideRail_Right
///  ・性能は、武器データ(WeaponDef)の写しに、アタッチメントの倍率を掛けて使う(元の武器データは書き換えない)。
///    再生中に元の武器データを書き換えると、写しも作り直す(調整がすぐ効く)
///  ・持っているアタッチメントは、プレイヤーのインベントリ(PlayerInventory)。付けるとインベントリから減り、外すと戻る
/// </summary>
public partial class WeaponSystem
{
    public const string SocketTopRailFront = "Socket_TopRail_Front";
    public const string SocketTopRailBack = "Socket_TopRail_Back";
    public const string SocketMuzzle = "Socket_Muzzle";
    public const string SocketUnderRail = "Socket_UnderRail";
    public const string SocketSideRailLeft = "Socket_SideRail_Left";
    public const string SocketSideRailRight = "Socket_SideRail_Right";
    /// <summary>左手・右手で握る位置</summary>
    public const string SocketLeftHand = "Socket_Hand_Left";
    public const string SocketRightHand = "Socket_Hand_Right";
    public static readonly AttachmentSlot[] AllSlots = (AttachmentSlot[])System.Enum.GetValues(typeof(AttachmentSlot));

    [Header("=== アタッチメント ===")]
    [Tooltip("始めに持っている(まだ付けていない)アタッチメント。始めに、インベントリ(PlayerInventory)へ移す。" +
             "これからは、PlayerInventory の Starting Items に入れるほうがよい")]
    public List<AttachmentDef> attachmentStash = new List<AttachmentDef>();

    private PlayerInventory inventory;
    /// <summary>プレイヤーのインベントリ(無ければ付ける)</summary>
    public PlayerInventory Inventory
    {
        get
        {
            if (inventory == null) inventory = GetComponent<PlayerInventory>();
            if (inventory == null) inventory = gameObject.AddComponent<PlayerInventory>();
            return inventory;
        }
    }

    /// <summary>武器ごとの、付けているアタッチメント</summary>
    private WeaponLoadout[] loadouts;
    private WeaponDef[] effectiveDefs;   // 武器データの写し(アタッチメントの性能を掛けたもの)
    private int[] effectiveVersions;
    private readonly List<GameObject> attachmentInstances = new List<GameObject>();
    private readonly Dictionary<string, bool> warnedSockets = new Dictionary<string, bool>();

    /// <summary>今の武器の、元の武器データ(アタッチメントの性能を掛ける前)</summary>
    public WeaponDef BaseWeaponData => weapons != null && CurrentIndex >= 0 && CurrentIndex < weapons.Length ? weapons[CurrentIndex] : null;

    // ================================================================
    // 準備
    // ================================================================

    private void InitAttachments()
    {
        foreach (AttachmentDef a in attachmentStash) if (a != null) Inventory.Add(a);
        attachmentStash.Clear();

        loadouts = new WeaponLoadout[weapons.Length];
        effectiveDefs = new WeaponDef[weapons.Length];
        effectiveVersions = new int[weapons.Length];
        for (int i = 0; i < weapons.Length; i++)
        {
            loadouts[i] = new WeaponLoadout();
            WeaponDef w = weapons[i];
            if (w == null) continue;
            foreach (AttachmentSlot slot in AllSlots)
            {
                AttachmentDef a = w.DefaultAttachment(slot);
                if (a == null) continue;
                if (a.slot != slot)
                {
                    Debug.LogWarning($"[WeaponSystem] {w.name}: 「{a.displayName}」は {a.slot} 用なので、{slot} には付けない");
                    continue;
                }
                if (SlotAvailable(w, slot)) loadouts[i].attached[(int)slot] = a;
            }
        }
    }

    /// <summary>その武器の、アタッチメントの性能を掛けた武器データ(写し)。無ければ作る</summary>
    private WeaponDef EffectiveData(int index)
    {
        WeaponDef b = weapons[index];
        if (b == null) return null;
        if (effectiveDefs[index] == null)
        {
            effectiveDefs[index] = ScriptableObject.CreateInstance<WeaponDef>();
            effectiveDefs[index].name = b.name + " (アタッチメント込み)";
            effectiveDefs[index].hideFlags = HideFlags.DontSave;
            RefreshEffectiveData(index);
        }
        return effectiveDefs[index];
    }

    /// <summary>写しを、元の武器データの今の値から作り直し、アタッチメントの性能を掛ける</summary>
    private void RefreshEffectiveData(int index)
    {
        WeaponDef b = weapons[index];
        WeaponDef e = effectiveDefs[index];
        if (b == null || e == null) return;
        CopyFields(b, e, SerializedFields);
        ApplyAttachments(e, loadouts[index]);
        effectiveVersions[index] = b.editVersion;
    }

    private int attachmentEditSeen;

    /// <summary>今の銃のアタッチメントのモデルだけを、付け直す(銃のモデルはそのまま)</summary>
    private void ReplaceAttachmentModels()
    {
        if (model == null) return;
        foreach (GameObject go in attachmentInstances)
        {
            if (go == null) continue;
            go.transform.SetParent(null);   // すぐ外す(消えるのはフレームの終わりなので、目印を探すときに残らないように)
            Destroy(go);
        }
        SpawnAttachments(model, loadouts != null ? loadouts[CurrentIndex] : null, attachmentInstances);
        firePoint = FindInAttachments("FirePoint");
        if (firePoint == null) firePoint = FindDeep(WeaponTransform, "FirePoint");
        ResolveSight();
        if (scope != null) scope.Bind(model, CurrentWeaponData);
    }

    void OnDestroyAttachments()
    {
        if (effectiveDefs == null) return;
        foreach (WeaponDef e in effectiveDefs) if (e != null) Destroy(e);
    }

    /// <summary>再生中に、元の武器データが書き換えられたら、写しを作り直す(調整がすぐ効く)</summary>
    private void SyncEffectiveData()
    {
        if (effectiveDefs == null || weapons == null) return;
        if (attachmentEditSeen != AttachmentDef.EditCount)
        {
            // アタッチメントのデータが書き換えられた: 性能と、モデルの位置を作り直す
            attachmentEditSeen = AttachmentDef.EditCount;
            for (int i = 0; i < weapons.Length; i++) if (weapons[i] != null && effectiveDefs[i] != null) RefreshEffectiveData(i);
            ReplaceAttachmentModels();
        }
        for (int i = 0; i < weapons.Length; i++)
            if (weapons[i] != null && effectiveDefs[i] != null && effectiveVersions[i] != weapons[i].editVersion) RefreshEffectiveData(i);
    }

    // ================================================================
    // 性能を掛ける
    // ================================================================

    private static void ApplyAttachments(WeaponDef d, WeaponLoadout loadout)
    {
        // 光学機器の値(PIP スコープなど)は、武器データには持たない。光学機器が無ければ、初めの値(アイアンサイト。FOV と感度は武器の値)
        float baseFov = d.adsFOV, baseSens = d.adsSensitivityMultiplier;
        AttachmentDef.CopyByName(NoOptic, d);
        d.adsFOV = baseFov;
        d.adsSensitivityMultiplier = baseSens;
        if (loadout == null) return;
        foreach (AttachmentDef a in loadout.attached)
        {
            if (a == null) continue;
            d.weaponWeight += a.weight;

            d.recoilPitch *= a.recoilMultiplier; d.recoilYaw *= a.recoilMultiplier; d.recoilBack *= a.recoilMultiplier;

            float t = Mathf.Max(a.adsTimeMultiplier, 0.1f);
            d.adsInTime *= t; d.adsOutTime *= t;
            d.adsSpeedStand /= t; d.adsSpeedCrouch /= t; d.adsSpeedProne /= t;

            float s = a.swayMultiplier;
            d.swayStrength *= s;

            d.bulletSpeed *= a.muzzleVelocityMultiplier;
            d.bulletSpeedAt300m *= a.muzzleVelocityMultiplier;

            d.fireVolume = Mathf.Clamp01(d.fireVolume * a.loudnessMultiplier);
            d.hearingLoudness *= a.loudnessMultiplier;
            d.gunshotHearingRadius *= a.loudnessMultiplier;
            if (a.fireSound != null) d.fireSound = a.fireSound;
            if (a.fireSoundFar != null) d.fireSoundFar = a.fireSoundFar;
            if (a.fireSoundVariations != null && a.fireSoundVariations.Length > 0) d.fireSoundVariations = a.fireSoundVariations;
            if (a.fireSoundFarVariations != null && a.fireSoundFarVariations.Length > 0) d.fireSoundFarVariations = a.fireSoundFarVariations;

            d.muzzleLightLumens *= a.muzzleFlashMultiplier;
            if (a.muzzleFlashMultiplier <= 0f) { d.muzzleLight = false; d.muzzleFlash = null; }

            if (a.Optic != null) AttachmentDef.CopyByName(a.Optic, d);
        }
    }

    // ---- 武器データの値を写す(反射で、保存される値を全部)----
    private static FieldInfo[] serializedFields;

    private static FieldInfo[] SerializedFields
    {
        get
        {
            if (serializedFields != null) return serializedFields;
            var list = new List<FieldInfo>();
            foreach (FieldInfo f in typeof(WeaponDef).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (f.IsNotSerialized || f.IsInitOnly) continue;
                if (!f.IsPublic && f.GetCustomAttribute<SerializeField>() == null) continue;
                list.Add(f);
            }
            serializedFields = list.ToArray();
            return serializedFields;
        }
    }

    private static readonly OpticSettings NoOptic = new OpticSettings { usePipScope = false };

    private static void CopyFields(WeaponDef from, WeaponDef to, FieldInfo[] fields)
    {
        foreach (FieldInfo f in fields) f.SetValue(to, f.GetValue(from));
    }

    // ================================================================
    // モデルに付ける
    // ================================================================

    /// <summary>その場所のソケットが、武器のプレハブにあるか(上のレールは、前端と後端の両方)</summary>
    public static bool SlotAvailable(WeaponDef weapon, AttachmentSlot slot)
    {
        if (weapon == null || weapon.weaponPrefab == null) return false;
        Transform root = weapon.weaponPrefab.transform;
        if (slot == AttachmentSlot.TopRail) return FindDeep(root, SocketTopRailFront) != null && FindDeep(root, SocketTopRailBack) != null;
        return FindDeep(root, SocketName(slot)) != null;
    }

    public static string SocketName(AttachmentSlot slot) => slot switch
    {
        AttachmentSlot.TopRail => SocketTopRailBack,
        AttachmentSlot.Muzzle => SocketMuzzle,
        AttachmentSlot.UnderRail => SocketUnderRail,
        AttachmentSlot.SideRailLeft => SocketSideRailLeft,
        _ => SocketSideRailRight,
    };

    /// <summary>
    /// 武器のモデルに、アタッチメントを付ける。instances に、付けたモデルを入れる。
    /// アタッチメントの付け根(Mount Point Name)を、ソケットに重ねる(上のレールは、選んだ溝の位置)
    /// </summary>
    private void SpawnAttachments(GameObject weaponModel, WeaponLoadout loadout, List<GameObject> instances)
    {
        instances.Clear();
        if (weaponModel == null || loadout == null) return;
        Transform root = weaponModel.transform;
        for (int i = 0; i < AllSlots.Length; i++)
        {
            AttachmentDef a = loadout.attached[i];
            if (a == null || a.prefab == null) continue;
            AttachmentSlot slot = AllSlots[i];

            Vector3 pos;
            Quaternion rot;
            Transform parent;
            if (slot == AttachmentSlot.TopRail)
            {
                Transform front = FindDeep(root, SocketTopRailFront), back = FindDeep(root, SocketTopRailBack);
                if (front == null || back == null) { WarnSocket(slot); continue; }
                float along = Mathf.Clamp(loadout.railPosition >= 0f ? loadout.railPosition : DefaultRailPositionFor(root, a), 0f, RailLength(front, back, root));
                Vector3 dir = (front.position - back.position).normalized;
                pos = back.position + dir * (along * root.lossyScale.x);
                rot = back.rotation;
                parent = back;
            }
            else
            {
                Transform socket = FindDeep(root, SocketName(slot));
                if (socket == null) { WarnSocket(slot); continue; }
                pos = socket.position;
                rot = socket.rotation;
                parent = socket;
            }

            GameObject go = Instantiate(a.prefab, parent);
            go.name = a.prefab.name;
            go.AddComponent<AttachmentInstance>().def = a;
            Transform t = go.transform;
            // 大きさ: 武器のモデルと同じ倍率 × アタッチメントの倍率(ソケットの親の大きさは打ち消す)
            // プレハブの元の大きさ(FBX の単位合わせで 100 倍など)は残して、それに掛ける
            t.localScale = a.prefab.transform.localScale * (a.scale * root.lossyScale.x / Mathf.Max(parent.lossyScale.x, 1e-6f));
            t.SetPositionAndRotation(pos, rot);
            Transform mount = string.IsNullOrEmpty(a.mountPointName) ? null : FindDeep(t, a.mountPointName);
            if (mount != null && mount != t)
            {
                // 付け根の目印が、ソケットの位置・向きに重なるように
                Quaternion mountInObj = Quaternion.Inverse(t.rotation) * mount.rotation;
                t.rotation = rot * Quaternion.Inverse(mountInObj);
                t.position += pos - mount.position;
            }
            // 位置の調整(ソケットから見た向き。大きさは武器に合わせる)
            if (a.rotationOffset != Vector3.zero)
            {
                Quaternion turn = rot * Quaternion.Euler(a.rotationOffset) * Quaternion.Inverse(rot);
                t.rotation = turn * t.rotation;
                t.position = pos + turn * (t.position - pos);
            }
            t.position += rot * (a.positionOffset * root.lossyScale.x);
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            SetLayerRecursive(t, weaponModel.layer);
            instances.Add(go);
        }
    }

    /// <summary>上のレールの溝の数(前端と後端の間。10mm ごと)</summary>
    private static float RailLength(Transform front, Transform back, Transform modelRoot)
    {
        return Vector3.Distance(front.position, back.position) / Mathf.Max(modelRoot.lossyScale.x, 1e-6f);
    }

    /// <summary>その武器のモデルに付けるときの、上のレールの初めの位置(今の武器のデータ。プレビューでも同じ)</summary>
    private float DefaultRailPositionFor(Transform modelRoot, AttachmentDef a)
    {
        WeaponDef w = BaseWeaponData;
        return w != null ? w.DefaultRailPosition(a) : a.defaultRailPosition;
    }

    private void WarnSocket(AttachmentSlot slot)
    {
        string key = (BaseWeaponData != null ? BaseWeaponData.name : "") + slot;
        if (warnedSockets.ContainsKey(key)) return;
        warnedSockets[key] = true;
        Debug.LogWarning($"[WeaponSystem] {BaseWeaponData?.weaponName} に、{slot} のソケットが無いので、アタッチメントを付けられない");
    }

    private static void SetLayerRecursive(Transform t, int layer)
    {
        t.gameObject.layer = layer;
        foreach (Transform c in t) SetLayerRecursive(c, layer);
    }

    /// <summary>付けたアタッチメントの中から、名前で目印を探す(無ければ null)。照準・銃口は、アタッチメントのものを先に使う</summary>
    private Transform FindInAttachments(string name)
    {
        foreach (GameObject go in attachmentInstances)
        {
            if (go == null) continue;
            Transform found = FindDeep(go.transform, name);
            if (found != null) return found;
        }
        return null;
    }

    // ================================================================
    // インベントリ(TAB)から使う
    // ================================================================

    /// <summary>今の武器で、その場所が使えるか(ソケットがあるか)</summary>
    public bool CurrentSlotAvailable(AttachmentSlot slot) => SlotAvailable(BaseWeaponData, slot);

    /// <summary>今の武器の、その場所に付いているアタッチメント(無ければ null)</summary>
    public AttachmentDef GetAttachment(AttachmentSlot slot) => loadouts != null ? loadouts[CurrentIndex].attached[(int)slot] : null;

    /// <summary>付け外しできる状態か(リロード・付け外し・持ち替えの途中はできない)。付け外しは SetAttachment(WeaponSystem.Actions.cs)</summary>
    public bool CanModify => State == WeaponState.Idle && pendingIndex < 0;

    /// <summary>
    /// 今の照準の目印(SightPoint)を持つ照準器(Is Optic / Is Iron)で覗くときの、目から目印までの距離(m)。
    /// 目印が照準器のものでなければ(銃本体の目印など)−1
    /// </summary>
    private float SightEyeDistance
    {
        get
        {
            if (sightMark == null) return -1f;
            AttachmentInstance owner = sightMark.GetComponentInParent<AttachmentInstance>();
            return owner != null && owner.def != null ? owner.def.EyeDistance : -1f;
        }
    }

    /// <summary>上のレールの長さ(m。後端から前端まで。武器の大きさを掛ける前。レールが無ければ 0)</summary>
    public float TopRailLength
    {
        get
        {
            WeaponDef w = BaseWeaponData;
            if (w == null || w.weaponPrefab == null) return 0f;
            Transform root = w.weaponPrefab.transform;
            Transform f = FindDeep(root, SocketTopRailFront), b = FindDeep(root, SocketTopRailBack);
            return f != null && b != null ? RailLength(f, b, root) : 0f;
        }
    }

    /// <summary>上のレールのアタッチメントの位置(後端からの距離 m。位置の調整の前のずれは含まない)</summary>
    public float TopRailPosition
    {
        get
        {
            if (loadouts == null) return 0f;
            WeaponLoadout lo = loadouts[CurrentIndex];
            AttachmentDef a = lo.attached[(int)AttachmentSlot.TopRail];
            float p = lo.railPosition >= 0f ? lo.railPosition : BaseWeaponData != null ? BaseWeaponData.DefaultRailPosition(a) : 0f;
            return Mathf.Clamp(p, 0f, TopRailLength);
        }
    }

    /// <summary>画面に見せる、上のレールのアタッチメントの位置(後端からの距離 m。位置の調整の前のずれも含む)</summary>
    public float TopRailDisplayPosition
    {
        get
        {
            AttachmentDef a = GetAttachment(AttachmentSlot.TopRail);
            return TopRailPosition + (a != null ? a.positionOffset.z : 0f);
        }
    }

    /// <summary>上のレールのアタッチメントの推奨の位置(後端からの距離 m。武器データか、アタッチメントの初めの位置)</summary>
    public float TopRailRecommendedPosition
    {
        get
        {
            AttachmentDef a = GetAttachment(AttachmentSlot.TopRail);
            WeaponDef w = BaseWeaponData;
            return a == null || w == null ? 0f : Mathf.Clamp(w.DefaultRailPosition(a), 0f, TopRailLength);
        }
    }

    /// <summary>画面に見せる、推奨の位置(後端からの距離 m。位置の調整の前のずれも含む)</summary>
    public float TopRailRecommendedDisplayPosition
    {
        get
        {
            AttachmentDef a = GetAttachment(AttachmentSlot.TopRail);
            return TopRailRecommendedPosition + (a != null ? a.positionOffset.z : 0f);
        }
    }

    /// <summary>
    /// 照準の目印が上のレールの照準器のとき、推奨の位置より前に付けた距離(m。後ろなら負)。
    /// 頭の前後は、推奨の位置のときで決めるので、そこからずらした分は、目から遠く(近く)なる
    /// </summary>
    private float SightRailShiftFromRecommended
    {
        get
        {
            if (sightMark == null) return 0f;
            AttachmentInstance owner = sightMark.GetComponentInParent<AttachmentInstance>();
            AttachmentDef top = GetAttachment(AttachmentSlot.TopRail);
            if (owner == null || top == null || owner.def != top) return 0f;
            return (TopRailPosition - TopRailRecommendedPosition) * CurrentWeaponData.weaponScale;
        }
    }

    /// <summary>上のレールのアタッチメントを、後端からの距離 position(m)へ動かす(無段階)。モデルだけ付け直す(性能は同じ)</summary>
    public bool SetTopRailPosition(float position)
    {
        if (loadouts == null || !CanModify || GetAttachment(AttachmentSlot.TopRail) == null) return false;
        float next = Mathf.Clamp(position, 0f, TopRailLength);
        if (Mathf.Abs(next - TopRailPosition) < 0.00001f) return false;
        loadouts[CurrentIndex].railPosition = next;
        ReplaceAttachmentModels();
        return true;
    }

    /// <summary>アタッチメントを変えたあと: 性能を掛け直し、モデルを作り直す(弾・射撃モードはそのまま)</summary>
    private void RebuildCurrentWeapon()
    {
        if (effectiveDefs == null) return;
        EffectiveData(CurrentIndex);
        RefreshEffectiveData(CurrentIndex);
        CurrentWeaponData = effectiveDefs[CurrentIndex];
        if (player != null) player.ForceStopAiming();
        BuildWeaponModel();
    }

    /// <summary>
    /// インベントリの画面に見せる、武器のモデルの複製(アタッチメント付き)を作る。
    /// 当たり判定・カメラ・ライト・音は止める。layer に置く
    /// </summary>
    public GameObject BuildPreviewModel(Transform parent, int layer)
    {
        WeaponDef b = BaseWeaponData;
        if (b == null || b.weaponPrefab == null) return null;
        GameObject go = Instantiate(b.weaponPrefab, parent);
        go.name = "WeaponPreview";
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;
        var list = new List<GameObject>();
        SpawnAttachments(go, loadouts[CurrentIndex], list);
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        foreach (Camera c in go.GetComponentsInChildren<Camera>(true)) c.enabled = false;
        foreach (Light l in go.GetComponentsInChildren<Light>(true)) l.enabled = false;
        foreach (AudioSource a in go.GetComponentsInChildren<AudioSource>(true)) a.enabled = false;
        foreach (Animator a in go.GetComponentsInChildren<Animator>(true)) a.enabled = false;
        // スコープの映像を映す板(ScopeLens)は描かない: 調査用の十字が出ず、レンズは透明に見える
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            if (string.Equals(r.name, "ScopeLens", System.StringComparison.OrdinalIgnoreCase)) r.enabled = false;
        SetLayerRecursive(go.transform, layer);
        return go;
    }
}
