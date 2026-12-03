using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Core.Common.Editor
{
    /// <summary>
    /// 접기 제목 한 줄 + 그 아래 들여쓴 필드 행들로 된 묶음을 그리는 정적 헬퍼. 접으면 제목 옆에 요약만 남는다.
    /// 높이와 그리기가 같은 행 목록을 받으므로 어긋나지 않는다. 들여쓴 만큼 라벨 폭을 줄여 값 열은 묶음 밖 행들과 같은 x에 둔다.
    /// </summary>
    public static class FoldoutRows
    {
        // 부모 인스펙터의 다른 접기와 화살표 자리를 맞춘다.
        private const float Indent = 10f;
        private const float RowGap = 2f;

        /// <summary>묶음 안 한 행 — 그릴 필드와 라벨. 라벨이 null이면 필드의 이름·툴팁을 쓴다.</summary>
        public readonly struct Row
        {
            public readonly SerializedProperty Property;
            public readonly GUIContent Label;

            public Row(SerializedProperty property, GUIContent label = null)
            {
                Property = property;
                Label = label;
            }
        }

        public static float GetHeight(SerializedProperty property, IReadOnlyList<Row> rows)
        {
            float height = EditorGUIUtility.singleLineHeight;
            if (!property.isExpanded)
            {
                return height;
            }

            foreach (Row row in rows)
            {
                height += RowGap + EditorGUI.GetPropertyHeight(row.Property, true);
            }

            return height;
        }

        /// <param name="summary">접었을 때 제목 옆에 붙는 한 줄 요약.</param>
        public static void Draw(Rect position, SerializedProperty property, string title, string summary, IReadOnlyList<Row> rows)
        {
            float lineH = EditorGUIUtility.singleLineHeight;

            string shownTitle = property.isExpanded ? title : $"{title}   —   {summary}";
            var foldoutRect = new Rect(position.x + Indent, position.y, position.width - Indent, lineH);
            property.isExpanded = EditorGUI.Foldout(foldoutRect, property.isExpanded, shownTitle, true);

            if (!property.isExpanded)
            {
                return;
            }

            float prevLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = prevLabelWidth - Indent;

            float y = position.y + lineH;
            foreach (Row row in rows)
            {
                float rowH = EditorGUI.GetPropertyHeight(row.Property, true);
                y += RowGap;

                GUIContent label = row.Label ?? new GUIContent(row.Property.displayName, row.Property.tooltip);
                EditorGUI.PropertyField(new Rect(position.x + Indent, y, position.width - Indent, rowH), row.Property, label, true);
                y += rowH;
            }

            EditorGUIUtility.labelWidth = prevLabelWidth;
        }
    }
}
