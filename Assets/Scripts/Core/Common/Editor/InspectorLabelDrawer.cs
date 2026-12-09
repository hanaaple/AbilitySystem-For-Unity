using UnityEditor;
using UnityEngine;

namespace Core.Common.Editor
{
    /// <summary><see cref="InspectorLabelAttribute"/> 글로 라벨을 바꿔 다음 드로어(체인 뒤 속성·타입 드로어)에 그리기를 넘긴다.</summary>
    [CustomPropertyDrawer(typeof(InspectorLabelAttribute))]
    public sealed class InspectorLabelDrawer : PropertyDrawer
    {
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.PropertyField(position, property, CreateLabel(label), true);
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return EditorGUI.GetPropertyHeight(property, CreateLabel(label), true);
        }

        private GUIContent CreateLabel(GUIContent label)
        {
            return new GUIContent(((InspectorLabelAttribute)attribute).Text, label.tooltip);
        }
    }
}
