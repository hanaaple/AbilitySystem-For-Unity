using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Core.Common.Curve.Editor
{
    /// <summary>CurveTableRowHandle을 한 줄로 그린다 — 커브 테이블 | 행. 테이블이 없으면 행 칸은 숨긴다.</summary>
    [CustomPropertyDrawer(typeof(CurveTableRowHandle))]
    public sealed class CurveTableRowHandleDrawer : PropertyDrawer
    {
        private const string CurveTableName = "_curveTable";
        private const string RowNameName = "_rowName";

        private const float Gap = 2f;
        private const string NoRowLabel = "(Row 없음)";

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
            DrawFields(content, property);
            EditorGUI.indentLevel = previousIndent;

            EditorGUI.EndProperty();
        }

        /// <summary>라벨 없이 테이블 | 행 칸만 그린다 — 다른 드로어가 한 줄 안에 끼워 쓴다. 테이블이 없으면 테이블 칸이 폭을 다 쓴다.</summary>
        public static void DrawFields(Rect rect, SerializedProperty curveTableRowHandle)
        {
            SerializedProperty curveTable = curveTableRowHandle.FindPropertyRelative(CurveTableName);
            SerializedProperty rowName = curveTableRowHandle.FindPropertyRelative(RowNameName);

            var table = curveTable.objectReferenceValue as CurveTable;
            float tableWidth = table != null ? (rect.width - Gap) * 0.5f : rect.width;
            var tableRect = new Rect(rect.x, rect.y, tableWidth, rect.height);
            EditorGUI.PropertyField(tableRect, curveTable, GUIContent.none);

            if (table != null)
            {
                var rowRect = new Rect(tableRect.xMax + Gap, rect.y, rect.xMax - tableRect.xMax - Gap, rect.height);
                DrawRowPopup(rowRect, table, rowName);
            }
        }

        private static void DrawRowPopup(Rect rect, CurveTable table, SerializedProperty rowName)
        {
            var options = new List<GUIContent> { new(NoRowLabel) };
            int selected = 0;
            IReadOnlyList<CurveTableRow> rows = table.Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                options.Add(new GUIContent(rows[i].RowName));
                if (rows[i].RowName == rowName.stringValue)
                {
                    selected = i + 1;
                }
            }

            // 테이블에 없는 이름(행 이름 변경·삭제)은 지우지 않고 그대로 보여, 고칠 곳을 알 수 있게 한다
            bool missing = selected == 0 && !string.IsNullOrEmpty(rowName.stringValue);
            if (missing)
            {
                options.Add(new GUIContent($"{rowName.stringValue} (없음)"));
                selected = options.Count - 1;
            }

            Color previousColor = GUI.color;
            if (missing || selected == 0)
            {
                GUI.color = new Color(1f, 0.6f, 0.5f);
            }

            EditorGUI.BeginChangeCheck();
            int newSelected = EditorGUI.Popup(rect, selected, options.ToArray());
            GUI.color = previousColor;
            if (!EditorGUI.EndChangeCheck() || newSelected == selected)
            {
                return;
            }

            if (newSelected == 0)
            {
                rowName.stringValue = string.Empty;
            }
            else if (newSelected <= rows.Count)
            {
                rowName.stringValue = rows[newSelected - 1].RowName;
            }
        }
    }
}
