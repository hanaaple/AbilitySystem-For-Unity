using Core.Common.Curve.Editor;
using UnityEditor;
using UnityEngine;

namespace Core.AbilitySystem.Editor
{
    /// <summary>ScalableFloat를 한 줄로 그린다 — 값 | 커브 테이블 | 행. 테이블·행 칸은 <see cref="CurveTableRowHandleDrawer"/>가 그린다.</summary>
    [CustomPropertyDrawer(typeof(ScalableFloat))]
    public sealed class ScalableFloatDrawer : PropertyDrawer
    {
        private const string ValueName = "_value";
        private const string CurveName = "_curve";
        private const string CurveTableName = "_curve._curveTable";
        private const string RowNameName = "_curve._rowName";

        private const float ValueWidth = 64f;
        private const float Gap = 2f;

        private static readonly GUIContent ValueContent = new(string.Empty, "커브가 있으면 이 값 × 커브(GE 레벨), 없으면 이 값.");

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return EditorGUIUtility.singleLineHeight;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            Rect content = EditorGUI.PrefixLabel(position, label);

            // 접두 라벨 뒤 칸들은 들여쓰기를 다시 먹지 않게 한다
            int previousIndent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;

            var valueRect = new Rect(content.x, content.y, ValueWidth, content.height);
            var curveRect = new Rect(valueRect.xMax + Gap, content.y, content.width - ValueWidth - Gap, content.height);
            EditorGUI.PropertyField(valueRect, property.FindPropertyRelative(ValueName), ValueContent);
            CurveTableRowHandleDrawer.DrawFields(curveRect, property.FindPropertyRelative(CurveName));

            EditorGUI.indentLevel = previousIndent;
            EditorGUI.EndProperty();
        }

        /// <summary>접힌 줄 요약용 — "값" 또는 "값 × 행 이름".</summary>
        public static string GetSummary(SerializedProperty property)
        {
            float value = property.FindPropertyRelative(ValueName).floatValue;
            Object table = property.FindPropertyRelative(CurveTableName).objectReferenceValue;
            string rowName = property.FindPropertyRelative(RowNameName).stringValue;
            return table != null ? $"{value:0.###} × {rowName}" : $"{value:0.###}";
        }

        /// <summary>커브 테이블이 걸려 레벨마다 값이 달라지는지.</summary>
        public static bool HasCurve(SerializedProperty property)
        {
            return property.FindPropertyRelative(CurveTableName).objectReferenceValue != null;
        }
    }
}
