using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace Core.Common.Curve.Editor
{
    /// <summary>커브 테이블 표 보기 — 행마다 커브, 열마다 레벨(모든 행 키 시간의 합집합). 왼쪽 행 이름 열은 창이 그린다.</summary>
    /// <remarks>UE: FCurveTableEditor의 Grid 보기</remarks>
    internal sealed class CurveGridView
    {
        public const float HeaderHeight = 20f;
        public const float RowHeight = 20f;
        private const float ColumnWidth = 64f;
        private const float AddColumnButtonWidth = 26f;
        private const float ScrollbarWidth = 16f;

        private static readonly Color HeaderBackgroundColor = new(0f, 0f, 0f, 0.15f);
        private static readonly Color SelectedRowColor = new(0.24f, 0.48f, 0.9f, 0.25f);

        private readonly EditorWindow _owner;
        private readonly List<float> _columns = new();

        // 열은 키 시간에서 나오므로 키가 하나도 없는 열은 사라진다. 새로 추가했거나 마지막 값을 지운 열은 여기서 붙잡아 둔다
        private readonly List<float> _pendingColumns = new();

        private Vector2 _scroll;
        private bool _scrollToLastColumn;

        public float ScrollY => _scroll.y;

        public CurveGridView(EditorWindow owner)
        {
            _owner = owner;
        }

        public void Reset()
        {
            _pendingColumns.Clear();
            _scroll = Vector2.zero;
        }

        public void ScrollBy(float deltaY)
        {
            // 위쪽 한계는 다음 BeginScrollView가 내용 크기에 맞춰 자른다
            _scroll.y = Mathf.Max(0f, _scroll.y + deltaY);
        }

        /// <returns>이번 입력으로 고른 행. 고르지 않았으면 selectedRow 그대로.</returns>
        public int OnGUI(Rect rect, CurveTable table, int selectedRow)
        {
            BuildColumns(table);
            IReadOnlyList<CurveTableRow> rows = table.Rows;

            var headerRect = new Rect(rect.x, rect.y, rect.width, HeaderHeight);
            var bodyRect = new Rect(rect.x, headerRect.yMax, rect.width, rect.height - HeaderHeight);
            float cellsWidth = _columns.Count * ColumnWidth;

            // 행 이름 열의 "+ Add Row" 자리만큼 한 줄을 더 둬서, 마지막 행까지 행 이름 열과 같은 높이로 스크롤되게 한다
            var contentRect = new Rect(0f, 0f, cellsWidth + AddColumnButtonWidth, (rows.Count + 1) * RowHeight);

            if (_scrollToLastColumn && Event.current.type != EventType.Layout)
            {
                _scroll.x = Mathf.Max(0f, contentRect.width - bodyRect.width + ScrollbarWidth);
                _scrollToLastColumn = false;
            }

            // 헤더를 본문보다 먼저 그려, 헤더 밑으로 반쯤 가려진 칸보다 헤더가 클릭을 먼저 받게 한다
            DrawColumnHeaders(headerRect, table);

            _scroll = GUI.BeginScrollView(bodyRect, _scroll, contentRect);
            for (int r = 0; r < rows.Count; r++)
            {
                var rowRect = new Rect(0f, r * RowHeight, cellsWidth, RowHeight);
                if (Event.current.type == EventType.MouseDown && rowRect.Contains(Event.current.mousePosition))
                {
                    // 칸 입력이 클릭을 받아야 하므로 이벤트는 소비하지 않는다
                    selectedRow = r;
                }

                if (r == selectedRow && Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(rowRect, SelectedRowColor);
                }

                for (int c = 0; c < _columns.Count; c++)
                {
                    var cellRect = new Rect(c * ColumnWidth, r * RowHeight, ColumnWidth, RowHeight);
                    DrawCell(cellRect, table, rows[r], _columns[c]);
                }
            }

            GUI.EndScrollView();
            return selectedRow;
        }

        private void DrawColumnHeaders(Rect rect, CurveTable table)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, HeaderBackgroundColor);
            }

            GUI.BeginClip(rect);
            for (int c = 0; c < _columns.Count; c++)
            {
                var columnRect = new Rect(c * ColumnWidth - _scroll.x, 0f, ColumnWidth, HeaderHeight);
                DrawColumnHeader(columnRect, table, _columns[c]);
            }

            var addRect = new Rect(_columns.Count * ColumnWidth - _scroll.x + 2f, 1f, AddColumnButtonWidth - 4f, HeaderHeight - 2f);
            if (GUI.Button(addRect, new GUIContent("+", "레벨 열 추가"), EditorStyles.miniButton))
            {
                AddColumn();
            }

            GUI.EndClip();
        }

        private void DrawColumnHeader(Rect rect, CurveTable table, float time)
        {
            if (Event.current.type == EventType.ContextClick && rect.Contains(Event.current.mousePosition))
            {
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent($"Delete Column '{FormatNumber(time)}'"), false, () => DeleteColumn(table, time));
                menu.ShowAsContext();
                Event.current.Use();
            }

            EditorGUI.BeginChangeCheck();
            float newTime = EditorGUI.DelayedFloatField(Inset(rect), time, EditorStyles.boldLabel);
            if (EditorGUI.EndChangeCheck())
            {
                MoveColumn(table, time, newTime);

                // 열 순서가 바뀌면 같은 자리의 입력 칸이 다른 열을 가리키게 되므로 포커스를 놓는다
                GUIUtility.keyboardControl = 0;
            }
        }

        private void DrawCell(Rect rect, CurveTable table, CurveTableRow row, float time)
        {
            SimpleCurve curve = row.Curve;
            int keyIndex = curve.FindKeyIndex(time);
            string text = keyIndex >= 0 ? FormatNumber(curve.Keys[keyIndex].Value) : string.Empty;

            EditorGUI.BeginChangeCheck();
            string newText = EditorGUI.DelayedTextField(Inset(rect), text);
            if (EditorGUI.EndChangeCheck())
            {
                ApplyCell(table, curve, time, keyIndex, newText);
            }
        }

        private void ApplyCell(CurveTable table, SimpleCurve curve, float time, int keyIndex, string text)
        {
            text = text.Trim();
            if (text.Length == 0)
            {
                if (keyIndex < 0)
                {
                    return;
                }

                Undo.RecordObject(table, "Delete Curve Key");
                curve.RemoveKeyAt(keyIndex);
                EditorUtility.SetDirty(table);

                if (!HasAnyKeyAt(table, time))
                {
                    _pendingColumns.Add(time);
                }

                return;
            }

            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || float.IsNaN(value) || float.IsInfinity(value))
            {
                _owner.ShowNotification(new GUIContent($"'{text}'은(는) 숫자가 아니다"));
                return;
            }

            Undo.RecordObject(table, keyIndex >= 0 ? "Set Curve Key Value" : "Add Curve Key");
            curve.UpdateOrAddKey(time, value);
            EditorUtility.SetDirty(table);
        }

        private void AddColumn()
        {
            float last = _columns.Count > 0 ? _columns[^1] : 0f;
            _pendingColumns.Add(Mathf.Floor(last) + 1f);
            _scrollToLastColumn = true;
        }

        private void MoveColumn(CurveTable table, float from, float to)
        {
            if (Mathf.Approximately(from, to))
            {
                return;
            }

            if (IndexOf(_columns, to) >= 0)
            {
                _owner.ShowNotification(new GUIContent($"레벨 {FormatNumber(to)} 열이 이미 있다"));
                return;
            }

            int pendingIndex = IndexOf(_pendingColumns, from);
            if (pendingIndex >= 0)
            {
                _pendingColumns[pendingIndex] = to;
                return;
            }

            Undo.RecordObject(table, "Move Curve Table Column");
            foreach (CurveTableRow row in table.Rows)
            {
                SimpleCurve curve = row.Curve;
                int keyIndex = curve.FindKeyIndex(from);
                if (keyIndex >= 0)
                {
                    curve.SetKey(keyIndex, to, curve.Keys[keyIndex].Value);
                }
            }

            EditorUtility.SetDirty(table);
        }

        private void DeleteColumn(CurveTable table, float time)
        {
            int pendingIndex = IndexOf(_pendingColumns, time);
            if (pendingIndex >= 0)
            {
                _pendingColumns.RemoveAt(pendingIndex);
            }

            Undo.RecordObject(table, "Delete Curve Table Column");
            foreach (CurveTableRow row in table.Rows)
            {
                int keyIndex = row.Curve.FindKeyIndex(time);
                if (keyIndex >= 0)
                {
                    row.Curve.RemoveKeyAt(keyIndex);
                }
            }

            EditorUtility.SetDirty(table);
            _owner.Repaint();
        }

        private void BuildColumns(CurveTable table)
        {
            _columns.Clear();
            foreach (CurveTableRow row in table.Rows)
            {
                foreach (SimpleCurveKey key in row.Curve.Keys)
                {
                    if (IndexOf(_columns, key.Time) < 0)
                    {
                        _columns.Add(key.Time);
                    }
                }
            }

            for (int i = _pendingColumns.Count - 1; i >= 0; i--)
            {
                // 값이 들어가 키 시간에서 열이 나오게 됐으면 더 붙잡아 둘 필요가 없다
                if (IndexOf(_columns, _pendingColumns[i]) >= 0)
                {
                    _pendingColumns.RemoveAt(i);
                }
            }

            _columns.AddRange(_pendingColumns);
            _columns.Sort();
        }

        private static bool HasAnyKeyAt(CurveTable table, float time)
        {
            foreach (CurveTableRow row in table.Rows)
            {
                if (row.Curve.FindKeyIndex(time) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static int IndexOf(List<float> times, float time)
        {
            for (int i = 0; i < times.Count; i++)
            {
                if (Mathf.Approximately(times[i], time))
                {
                    return i;
                }
            }

            return -1;
        }

        private static string FormatNumber(float value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static Rect Inset(Rect rect)
        {
            return new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f);
        }
    }
}
