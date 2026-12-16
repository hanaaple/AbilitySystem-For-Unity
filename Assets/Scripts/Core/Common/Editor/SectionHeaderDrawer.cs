using UnityEditor;
using UnityEngine;

namespace Core.Common.Editor
{
    /// <summary><see cref="SectionHeaderAttribute"/> 제목을 [Header]와 같은 자리·모양으로 그리고, 그 아래를 다음 드로어(체인 뒤 속성·타입 드로어)에 넘긴다.</summary>
    [CustomPropertyDrawer(typeof(SectionHeaderAttribute))]
    public sealed class SectionHeaderDrawer : PropertyDrawer
    {
        // Unity HeaderDrawer와 같은 값 — 1.5줄 높이, 제목은 위 여백 8 아래
        private const float HeaderTopGap = 8f;

        private static float HeaderHeight => EditorGUIUtility.singleLineHeight * 1.5f;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            // 받은 라벨은 Unity 임시 GUIContent일 수 있어, 제목을 그리기 전에 떠 둔다(제목 그리기가 같은 인스턴스를 덮어쓴다)
            var fieldLabel = new GUIContent(label);

            Rect titleRect = new Rect(position.x, position.y + HeaderTopGap, position.width, EditorGUIUtility.singleLineHeight);
            EditorGUI.LabelField(titleRect, ((SectionHeaderAttribute)attribute).Title, EditorStyles.boldLabel);

            Rect fieldRect = new Rect(position.x, position.y + HeaderHeight, position.width, position.height - HeaderHeight);
            EditorGUI.PropertyField(fieldRect, property, fieldLabel, true);
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return HeaderHeight + EditorGUI.GetPropertyHeight(property, label, true);
        }
    }
}
