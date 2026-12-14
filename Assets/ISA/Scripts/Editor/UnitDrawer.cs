using UnityEditor;
using UnityEngine;

/// <summary>
/// [Unit] の付いた値を、cm や mm などの単位で表示・入力する。
/// 保存値は元の単位(m など)のまま。入力して変えたときだけ、表示値 ÷ scale を保存する。
/// </summary>
[CustomPropertyDrawer(typeof(UnitAttribute))]
public class UnitDrawer : PropertyDrawer
{
    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        return EditorGUI.GetPropertyHeight(property.propertyType == SerializedPropertyType.Vector3 ||
                                           property.propertyType == SerializedPropertyType.Vector2
                                           ? property.propertyType : SerializedPropertyType.Float, label);
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        var attr = (UnitAttribute)attribute;
        float s = attr.scale == 0f ? 1f : attr.scale;
        var shown = new GUIContent(label.text + " (" + attr.unit + ")", label.tooltip);

        EditorGUI.BeginProperty(position, label, property);
        switch (property.propertyType)
        {
            case SerializedPropertyType.Float:
            {
                EditorGUI.BeginChangeCheck();
                float v = EditorGUI.FloatField(position, shown, property.floatValue * s);
                if (EditorGUI.EndChangeCheck()) property.floatValue = v / s;
                break;
            }
            case SerializedPropertyType.Vector2:
            {
                EditorGUI.BeginChangeCheck();
                Vector2 v = EditorGUI.Vector2Field(position, shown, property.vector2Value * s);
                if (EditorGUI.EndChangeCheck()) property.vector2Value = v / s;
                break;
            }
            case SerializedPropertyType.Vector3:
            {
                EditorGUI.BeginChangeCheck();
                Vector3 v = EditorGUI.Vector3Field(position, shown, property.vector3Value * s);
                if (EditorGUI.EndChangeCheck()) property.vector3Value = v / s;
                break;
            }
            default:
                EditorGUI.PropertyField(position, property, label);
                break;
        }
        EditorGUI.EndProperty();
    }
}
