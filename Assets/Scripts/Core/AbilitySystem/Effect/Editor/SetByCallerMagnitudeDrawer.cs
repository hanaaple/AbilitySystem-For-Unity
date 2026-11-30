using UnityEditor;
using UnityEngine;

namespace Core.AbilitySystem.Effect.Editor
{
    /// <summary>SetByCallerMagnitude를 접기 없이 Data Tag 한 줄로 그린다 — 필드가 태그 하나뿐이라 struct 접기는 단계만 늘린다.</summary>
    [CustomPropertyDrawer(typeof(SetByCallerMagnitude))]
    public sealed class SetByCallerMagnitudeDrawer : PropertyDrawer
    {
        private const string DataTagName = "_dataTag";

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return EditorGUI.GetPropertyHeight(property.FindPropertyRelative(DataTagName), true);
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.PropertyField(position, property.FindPropertyRelative(DataTagName), true);
        }
    }
}
