using System.Reflection;
using UnityEngine;

/// <summary>
/// ボットに、設定データ(BotDef)を反映する。BotDef の項目を、BotBrain / BotPerception / BotFear / BotWeapon の、
/// 同じ名前・同じ型の項目へ、まとめてコピーする(再生の開始時と、データを編集したとき)。
/// 他のボットのスクリプトより先に動く(Awake が、先に設定を入れる)。参照が空の項目は、コピーしない。
/// データを入れ替えれば、兵種(新兵・精鋭など)を変えられる。強さ(1〜10)は、BotDef の Skill Level で決める。
/// </summary>
[DefaultExecutionOrder(-200)]
public class BotSettings : MonoBehaviour
{
    [Tooltip("ボットの設定データ(BotData)。空なら、エディタでは自動で探す。空のままなら、各コンポーネントの値をそのまま使う")]
    public BotDef def;

    private int appliedVersion = -1;

    void Awake()
    {
#if UNITY_EDITOR
        if (def == null && UnityEditor.AssetDatabase.FindAssets("t:BotDef").Length > 0) def = BotDef.Find();
#endif
        Apply();
    }

    /// <summary>データの値を、ボットのコンポーネントへ、名前で対応づけて、コピーする</summary>
    public void Apply()
    {
        if (def == null) return;
        Component[] targets =
        {
            GetComponent<BotBrain>(), GetComponent<BotPerception>(), GetComponent<BotFear>(), GetComponent<BotWeapon>(),
        };
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        foreach (FieldInfo f in typeof(BotDef).GetFields(flags))
        {
            if (f.Name == "version") continue;
            object value = f.GetValue(def);
            if (value is Object unityObject && unityObject == null) continue;   // 参照が空なら、コピーしない
            foreach (Component c in targets)
            {
                if (c == null) continue;
                FieldInfo target = c.GetType().GetField(f.Name, flags);
                if (target != null && target.FieldType == f.FieldType) target.SetValue(c, value);
            }
        }
        appliedVersion = def.version;
    }

#if UNITY_EDITOR
    void OnValidate() { appliedVersion = -1; }

    void Update()
    {
        // 再生中にデータを編集したら、すぐ反映する(強さの値も、決め直す)
        if (def == null || def.version == appliedVersion) return;
        Apply();
        var brain = GetComponent<BotBrain>();
        if (brain != null) brain.ApplyAbilities();
    }
#endif
}
