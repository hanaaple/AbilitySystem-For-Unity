using UnityEditor;
using UnityEngine;

namespace Core.Common.Editor
{
    /// <summary><see cref="IndentAttribute"/> 칸만큼 indentLevel을 올리고 다음 드로어(체인 뒤 속성·타입 드로어)에 그리기를 넘긴다.</summary>
    [CustomPropertyDrawer(typeof(IndentAttribute))]
    public sealed class IndentDrawer : PropertyDrawer
    {
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            int level = ((IndentAttribute)attribute).Level;
            EditorGUI.indentLevel += level;
            EditorGUI.PropertyField(position, property, label, true);
            EditorGUI.indentLevel -= level;
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return EditorGUI.GetPropertyHeight(property, label, true);
        }
    }
}
