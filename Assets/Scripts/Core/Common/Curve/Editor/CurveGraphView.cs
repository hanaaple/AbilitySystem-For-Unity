using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Core.Common.Curve.Editor
{
    /// <summary>커브 테이블의 행들을 한 그래프에 겹쳐 그리고, 마우스·키보드로 키를 편집하는 뷰.</summary>
    internal sealed class CurveGraphView
    {
        private const float KeySize = 7f;
        private const float SelectedKeySize = 9f;
        private const float PickRadius = 7f;
        private const float MinGridSpacing = 64f;
        private const float ZoomSpeed = 0.05f;
        private const float FramePadding = 0.1f;

        // 스냅을 껐을 때 이웃 키와 시간이 겹치지 않게 두는 최소 간격
        private const float UnsnappedMinKeyGap = 0.001f;

        private static readonly int ControlHint = "CurveGraphView".GetHashCode();
        private static readonly Color BackgroundColor = new(0.17f, 0.17f, 0.17f);
        private static readonly Color GridColor = new(1f, 1f, 1f, 0.07f);
        private static readonly Color AxisColor = new(1f, 1f, 1f, 0.22f);
        private static readonly Color LabelColor = new(1f, 1f, 1f, 0.45f);

        private static GUIStyle CachedLabelStyle;
        private static GUIStyle CachedValueLabelStyle;
        private static GUIStyle CachedHintStyle;

        // x·width = 시간(레벨), y·height = 값
        private Rect _viewRange = new(0f, 0f, 10f, 1f);
        private Rect _graphRect;
        private DragMode _dragMode;
        private Vector2 _keyDragOffset;
        private bool _frameRequested = true;

        private enum DragMode
        {
            None,
            Key,
            Pan,
        }

        public int SelectedRow { get; set; } = -1;
        public int SelectedKey { get; private set; } = -1;
        public bool SnapTime { get; set; } = true;

        private static GUIStyle LabelStyle => CachedLabelStyle ??= new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = LabelColor } };
        private static GUIStyle ValueLabelStyle => CachedValueLabelStyle ??= new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = Color.white } };
        private static GUIStyle HintStyle => CachedHintStyle ??= new GUIStyle(LabelStyle) { alignment = TextAnchor.UpperRight };

        /// <summary>행 순서마다 겹치지 않게 도는 색 — 행 목록의 색 표시와 같이 쓴다.</summary>
        public static Color GetCurveColor(int rowIndex)
        {
            // 황금비 간격으로 색상을 돌리면 이웃 행끼리 색이 멀어진다
            float hue = (rowIndex * 0.618034f + 0.05f) % 1f;
            return Color.HSVToRGB(hue, 0.55f, 0.95f);
        }

        /// <summary>다음 그리기에서 보이는 키 전체가 들어오게 화면을 맞춘다.</summary>
        public void RequestFrame()
        {
            _frameRequested = true;
        }

        public void ClearKeySelection()
        {
            SelectedKey = -1;
        }

        public bool TryGetSelectedKey(CurveTable table, out SimpleCurveKey key)
        {
            key = default;
            if (!IsKeySelectionValid(table))
            {
                return false;
            }

            key = table.Rows[SelectedRow].Curve.Keys[SelectedKey];
            return true;
        }

        public void SetSelectedKey(CurveTable table, float time, float value)
        {
            if (!IsKeySelectionValid(table))
            {
                return;
            }

            Undo.RecordObject(table, "Edit Curve Key");
            SimpleCurve curve = table.Rows[SelectedRow].Curve;
            SelectedKey = curve.SetKey(SelectedKey, SnapTime ? SnapLevel(time) : time, value);
            EditorUtility.SetDirty(table);
        }

        /// <summary>그래프의 control ID를 잡는다. 창 OnGUI 맨 앞에서 불러야 한다.</summary>
        /// <remarks>ID는 OnGUI 안 호출 순서로 매겨지므로, 앞에 그려지는 UI의 칸 수가 바뀌면(키 선택 등) 드래그 도중 ID가 바뀌어 hotControl을 잃는다.</remarks>
        public static int GetControlId()
        {
            return GUIUtility.GetControlID(ControlHint, FocusType.Keyboard);
        }

        public void OnGUI(Rect rect, int controlId, CurveTable table, IReadOnlyList<bool> rowVisible)
        {
            ValidateSelection(table);

            GUI.BeginClip(rect);
            _graphRect = new Rect(0f, 0f, rect.width, rect.height);

            if (_frameRequested && _graphRect.width > 1f && _graphRect.height > 1f)
            {
                _frameRequested = false;
                Frame(table, rowVisible, false);
            }

            HandleEvent(controlId, table, rowVisible);

            if (Event.current.type == EventType.Repaint)
            {
                Draw(table, rowVisible);
            }

            GUI.EndClip();
        }

        private void HandleEvent(int controlId, CurveTable table, IReadOnlyList<bool> rowVisible)
        {
            Event evt = Event.current;
            Vector2 mouse = evt.mousePosition;

            switch (evt.GetTypeForControl(controlId))
            {
                case EventType.MouseDown:
                {
                    if (!_graphRect.Contains(mouse))
                    {
                        break;
                    }

                    GUIUtility.keyboardControl = controlId;

                    if (evt.button == 2 || (evt.button == 0 && (evt.alt || evt.control)))
                    {
                        _dragMode = DragMode.Pan;
                        GUIUtility.hotControl = controlId;
                        evt.Use();
                        break;
                    }

                    if (evt.button == 1)
                    {
                        ShowContextMenu(table, rowVisible, mouse);
                        evt.Use();
                        break;
                    }

                    if (evt.button != 0)
                    {
                        break;
                    }

                    if (TryPickKey(table, rowVisible, mouse, out int pickedRow, out int pickedKey))
                    {
                        SelectedRow = pickedRow;
                        SelectedKey = pickedKey;
                        SimpleCurveKey key = table.Rows[pickedRow].Curve.Keys[pickedKey];
                        _keyDragOffset = mouse - CurveToGui(key.Time, key.Value);
                        _dragMode = DragMode.Key;
                        GUIUtility.hotControl = controlId;
                    }
                    else if (evt.clickCount == 2)
                    {
                        AddKeyAt(table, mouse);
                    }
                    else
                    {
                        SelectedKey = -1;
                        if (TryPickCurve(table, rowVisible, mouse, out int curveRow))
                        {
                            SelectedRow = curveRow;
                        }
                    }

                    evt.Use();
                    break;
                }

                case EventType.MouseDrag:
                {
                    if (GUIUtility.hotControl != controlId)
                    {
                        break;
                    }

                    if (_dragMode == DragMode.Key)
                    {
                        DragSelectedKey(table, mouse);
                    }
                    else if (_dragMode == DragMode.Pan)
                    {
                        _viewRange.x -= evt.delta.x / _graphRect.width * _viewRange.width;
                        _viewRange.y += evt.delta.y / _graphRect.height * _viewRange.height;
                    }

                    evt.Use();
                    break;
                }

                case EventType.MouseUp:
                {
                    if (GUIUtility.hotControl != controlId)
                    {
                        break;
                    }

                    GUIUtility.hotControl = 0;
                    _dragMode = DragMode.None;
                    evt.Use();
                    break;
                }

                case EventType.ScrollWheel:
                {
                    if (!_graphRect.Contains(mouse))
                    {
                        break;
                    }

                    // Shift+휠은 플랫폼에 따라 가로 스크롤(delta.x)로 들어온다
                    float delta = Mathf.Abs(evt.delta.y) > Mathf.Abs(evt.delta.x) ? evt.delta.y : evt.delta.x;
                    Zoom(mouse, 1f + delta * ZoomSpeed, !evt.shift, !evt.control);
                    evt.Use();
                    break;
                }

                case EventType.KeyDown:
                {
                    if (GUIUtility.keyboardControl != controlId)
                    {
                        break;
                    }

                    if (evt.keyCode == KeyCode.Delete || evt.keyCode == KeyCode.Backspace)
                    {
                        DeleteSelectedKey(table);
                        evt.Use();
                    }
                    else if (evt.keyCode == KeyCode.F)
                    {
                        Frame(table, rowVisible, true);
                        evt.Use();
                    }

                    break;
                }
            }
        }

        private void DragSelectedKey(CurveTable table, Vector2 mouse)
        {
            if (!IsKeySelectionValid(table))
            {
                return;
            }

            SimpleCurve curve = table.Rows[SelectedRow].Curve;
            IReadOnlyList<SimpleCurveKey> keys = curve.Keys;
            Vector2 target = GuiToCurve(mouse - _keyDragOffset);
            float time = SnapTime ? SnapLevel(target.x) : target.x;

            // 드래그 중엔 이웃 키를 넘지 않게 막아 키 순서(=인덱스)를 유지한다
            float minGap = SnapTime ? 1f : UnsnappedMinKeyGap;
            float currentTime = keys[SelectedKey].Time;
            if (SelectedKey > 0)
            {
                time = Mathf.Max(time, Mathf.Min(currentTime, keys[SelectedKey - 1].Time + minGap));
            }

            if (SelectedKey < keys.Count - 1)
            {
                time = Mathf.Min(time, Mathf.Max(currentTime, keys[SelectedKey + 1].Time - minGap));
            }

            Undo.RecordObject(table, "Move Curve Key");
            SelectedKey = curve.SetKey(SelectedKey, time, target.y);
            EditorUtility.SetDirty(table);
        }

        private void AddKeyAt(CurveTable table, Vector2 mouse)
        {
            if (SelectedRow < 0 || SelectedRow >= table.Rows.Count)
            {
                return;
            }

            Vector2 point = GuiToCurve(mouse);
            float time = SnapTime ? SnapLevel(point.x) : point.x;

            Undo.RecordObject(table, "Add Curve Key");
            SelectedKey = table.Rows[SelectedRow].Curve.UpdateOrAddKey(time, point.y);
            EditorUtility.SetDirty(table);
        }

        private void DeleteSelectedKey(CurveTable table)
        {
            if (!IsKeySelectionValid(table))
            {
                return;
            }

            Undo.RecordObject(table, "Delete Curve Key");
            table.Rows[SelectedRow].Curve.RemoveKeyAt(SelectedKey);
            EditorUtility.SetDirty(table);
            SelectedKey = -1;
        }

        private void ShowContextMenu(CurveTable table, IReadOnlyList<bool> rowVisible, Vector2 mouse)
        {
            var menu = new GenericMenu();

            if (TryPickKey(table, rowVisible, mouse, out int pickedRow, out int pickedKey))
            {
                menu.AddItem(new GUIContent("Delete Key"), false, () =>
                {
                    SelectedRow = pickedRow;
                    SelectedKey = pickedKey;
                    DeleteSelectedKey(table);
                });
            }
            else if (SelectedRow >= 0 && SelectedRow < table.Rows.Count)
            {
                menu.AddItem(new GUIContent($"Add Key to '{table.Rows[SelectedRow].RowName}'"), false, () => AddKeyAt(table, mouse));
            }
            else
            {
                menu.AddDisabledItem(new GUIContent("Add Key (select a row first)"));
            }

            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent("Frame All"), false, () => Frame(table, rowVisible, false));
            menu.ShowAsContext();
        }

        private void Zoom(Vector2 pivotGui, float factor, bool zoomTime, bool zoomValue)
        {
            Vector2 pivot = GuiToCurve(pivotGui);

            if (zoomTime)
            {
                float xMin = pivot.x - (pivot.x - _viewRange.xMin) * factor;
                _viewRange.width *= factor;
                _viewRange.x = xMin;
            }

            if (zoomValue)
            {
                float yMin = pivot.y - (pivot.y - _viewRange.yMin) * factor;
                _viewRange.height *= factor;
                _viewRange.y = yMin;
            }
        }

        /// <param name="preferSelectedRow">true면 선택한 행에 키가 있을 때 그 행만 맞춘다.</param>
        private void Frame(CurveTable table, IReadOnlyList<bool> rowVisible, bool preferSelectedRow)
        {
            bool hasKey = false;
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);

            bool onlySelected = preferSelectedRow && SelectedRow >= 0 && SelectedRow < table.Rows.Count && table.Rows[SelectedRow].Curve.Keys.Count > 0;

            for (int row = 0; row < table.Rows.Count; row++)
            {
                if (onlySelected ? row != SelectedRow : !IsVisible(rowVisible, row))
                {
                    continue;
                }

                IReadOnlyList<SimpleCurveKey> keys = table.Rows[row].Curve.Keys;
                foreach (SimpleCurveKey key in keys)
                {
                    hasKey = true;
                    min = Vector2.Min(min, new Vector2(key.Time, key.Value));
                    max = Vector2.Max(max, new Vector2(key.Time, key.Value));
                }
            }

            if (!hasKey)
            {
                _viewRange = new Rect(0f, 0f, 10f, 1f);
                return;
            }

            Vector2 size = max - min;
            if (size.x <= 0f)
            {
                min.x -= 1f;
                size.x = 2f;
            }

            if (size.y <= 0f)
            {
                float half = Mathf.Max(1f, Mathf.Abs(min.y) * 0.1f);
                min.y -= half;
                size.y = half * 2f;
            }

            _viewRange = new Rect(min.x - size.x * FramePadding, min.y - size.y * FramePadding, size.x * (1f + FramePadding * 2f), size.y * (1f + FramePadding * 2f));
        }

        private bool TryPickKey(CurveTable table, IReadOnlyList<bool> rowVisible, Vector2 mouse, out int pickedRow, out int pickedKey)
        {
            pickedRow = -1;
            pickedKey = -1;

            // 여러 행의 키가 겹쳐 있으면 선택한 행의 키를 먼저 잡는다
            if (SelectedRow >= 0 && SelectedRow < table.Rows.Count && IsVisible(rowVisible, SelectedRow))
            {
                pickedKey = FindNearestKey(table.Rows[SelectedRow].Curve, mouse);
                if (pickedKey >= 0)
                {
                    pickedRow = SelectedRow;
                    return true;
                }
            }

            for (int row = 0; row < table.Rows.Count; row++)
            {
                if (row == SelectedRow || !IsVisible(rowVisible, row))
                {
                    continue;
                }

                int key = FindNearestKey(table.Rows[row].Curve, mouse);
                if (key >= 0)
                {
                    pickedRow = row;
                    pickedKey = key;
                    return true;
                }
            }

            return false;
        }

        /// <returns>PickRadius 안에서 가장 가까운 키의 인덱스, 없으면 -1.</returns>
        private int FindNearestKey(SimpleCurve curve, Vector2 mouse)
        {
            int nearest = -1;
            float bestDistance = PickRadius;
            IReadOnlyList<SimpleCurveKey> keys = curve.Keys;

            for (int i = 0; i < keys.Count; i++)
            {
                float distance = Vector2.Distance(mouse, CurveToGui(keys[i].Time, keys[i].Value));
                if (distance <= bestDistance)
                {
                    bestDistance = distance;
                    nearest = i;
                }
            }

            return nearest;
        }

        private bool TryPickCurve(CurveTable table, IReadOnlyList<bool> rowVisible, Vector2 mouse, out int pickedRow)
        {
            pickedRow = -1;
            float bestDistance = PickRadius;
            float time = GuiToCurve(mouse).x;

            for (int row = 0; row < table.Rows.Count; row++)
            {
                SimpleCurve curve = table.Rows[row].Curve;
                if (!IsVisible(rowVisible, row) || curve.Keys.Count == 0)
                {
                    continue;
                }

                float distance = Mathf.Abs(CurveToGui(time, curve.Evaluate(time)).y - mouse.y);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    pickedRow = row;
                }
            }

            return pickedRow >= 0;
        }

        private void Draw(CurveTable table, IReadOnlyList<bool> rowVisible)
        {
            EditorGUI.DrawRect(_graphRect, BackgroundColor);
            DrawGrid();

            for (int row = 0; row < table.Rows.Count; row++)
            {
                if (row != SelectedRow && IsVisible(rowVisible, row))
                {
                    DrawCurve(table.Rows[row].Curve, GetCurveColor(row), false);
                }
            }

            // 선택한 행은 다른 커브에 가리지 않게 마지막에 그린다
            if (SelectedRow >= 0 && SelectedRow < table.Rows.Count && IsVisible(rowVisible, SelectedRow))
            {
                DrawCurve(table.Rows[SelectedRow].Curve, GetCurveColor(SelectedRow), true);
            }

            DrawSelectedKeyLabel(table);
            DrawHint();
        }

        private void DrawGrid()
        {
            float timeStep = GetGridStep(_viewRange.width, _graphRect.width);
            float valueStep = GetGridStep(_viewRange.height, _graphRect.height);
            string timeFormat = GetLabelFormat(timeStep);
            string valueFormat = GetLabelFormat(valueStep);

            for (float time = Mathf.Ceil(_viewRange.xMin / timeStep) * timeStep; time <= _viewRange.xMax; time += timeStep)
            {
                float x = CurveToGui(time, 0f).x;
                bool isAxis = Mathf.Abs(time) < timeStep * 0.5f;
                EditorGUI.DrawRect(new Rect(x, 0f, 1f, _graphRect.height), isAxis ? AxisColor : GridColor);
                GUI.Label(new Rect(x + 2f, _graphRect.height - 16f, 60f, 16f), time.ToString(timeFormat), LabelStyle);
            }

            for (float value = Mathf.Ceil(_viewRange.yMin / valueStep) * valueStep; value <= _viewRange.yMax; value += valueStep)
            {
                float y = CurveToGui(0f, value).y;
                bool isAxis = Mathf.Abs(value) < valueStep * 0.5f;
                EditorGUI.DrawRect(new Rect(0f, y, _graphRect.width, 1f), isAxis ? AxisColor : GridColor);
                GUI.Label(new Rect(2f, y - 15f, 80f, 16f), value.ToString(valueFormat), LabelStyle);
            }
        }

        private void DrawCurve(SimpleCurve curve, Color color, bool isSelected)
        {
            IReadOnlyList<SimpleCurveKey> keys = curve.Keys;
            if (keys.Count == 0)
            {
                return;
            }

            var points = new List<Vector3>(keys.Count * 2 + 2);

            // 키 범위 밖은 양 끝 키 값을 유지하므로(Evaluate와 같게) 화면 끝까지 수평으로 잇는다
            points.Add(CurveToGui(Mathf.Min(_viewRange.xMin, keys[0].Time), keys[0].Value));
            for (int i = 0; i < keys.Count; i++)
            {
                points.Add(CurveToGui(keys[i].Time, keys[i].Value));
                if (curve.InterpMode == CurveInterpMode.Constant && i + 1 < keys.Count)
                {
                    points.Add(CurveToGui(keys[i + 1].Time, keys[i].Value));
                }
            }

            points.Add(CurveToGui(Mathf.Max(_viewRange.xMax, keys[keys.Count - 1].Time), keys[keys.Count - 1].Value));

            Color lineColor = isSelected ? color : new Color(color.r, color.g, color.b, 0.55f);
            Handles.color = lineColor;
            Handles.DrawAAPolyLine(isSelected ? 3f : 2f, points.ToArray());
            Handles.color = Color.white;

            for (int i = 0; i < keys.Count; i++)
            {
                bool isSelectedKey = isSelected && i == SelectedKey;
                DrawKey(CurveToGui(keys[i].Time, keys[i].Value), isSelectedKey ? Color.white : lineColor, isSelectedKey ? SelectedKeySize : KeySize);
            }
        }

        private static void DrawKey(Vector2 center, Color fill, float size)
        {
            var outer = new Rect(center.x - size * 0.5f - 1f, center.y - size * 0.5f - 1f, size + 2f, size + 2f);
            EditorGUI.DrawRect(outer, Color.black);
            EditorGUI.DrawRect(new Rect(outer.x + 1f, outer.y + 1f, size, size), fill);
        }

        private void DrawSelectedKeyLabel(CurveTable table)
        {
            if (!TryGetSelectedKey(table, out SimpleCurveKey key))
            {
                return;
            }

            Vector2 position = CurveToGui(key.Time, key.Value);
            string text = $"({key.Time:0.###}, {key.Value:0.###})";
            Vector2 size = ValueLabelStyle.CalcSize(new GUIContent(text));
            var labelRect = new Rect(position.x + 8f, position.y - size.y - 6f, size.x + 6f, size.y);
            EditorGUI.DrawRect(labelRect, new Color(0f, 0f, 0f, 0.6f));
            GUI.Label(new Rect(labelRect.x + 3f, labelRect.y, size.x, size.y), text, ValueLabelStyle);
        }

        private void DrawHint()
        {
            const string Hint = "Double-click: add key · Drag: move · Del: delete · Wheel: zoom (Ctrl: level, Shift: value) · Middle/Ctrl/Alt+drag: pan · F: frame";
            var rect = new Rect(_graphRect.width - 640f, 4f, 636f, 16f);
            GUI.Label(rect, Hint, HintStyle);
        }

        private void ValidateSelection(CurveTable table)
        {
            if (SelectedRow >= table.Rows.Count)
            {
                SelectedRow = -1;
            }

            if (SelectedRow < 0 || SelectedKey >= table.Rows[SelectedRow].Curve.Keys.Count)
            {
                SelectedKey = -1;
            }
        }

        private bool IsKeySelectionValid(CurveTable table)
        {
            return SelectedRow >= 0 && SelectedRow < table.Rows.Count && SelectedKey >= 0 && SelectedKey < table.Rows[SelectedRow].Curve.Keys.Count;
        }

        private static bool IsVisible(IReadOnlyList<bool> rowVisible, int row)
        {
            return row >= rowVisible.Count || rowVisible[row];
        }

        private Vector2 CurveToGui(float time, float value)
        {
            float x = _graphRect.x + (time - _viewRange.xMin) / _viewRange.width * _graphRect.width;
            float y = _graphRect.yMax - (value - _viewRange.yMin) / _viewRange.height * _graphRect.height;
            return new Vector2(x, y);
        }

        private Vector2 GuiToCurve(Vector2 gui)
        {
            float time = _viewRange.xMin + (gui.x - _graphRect.x) / _graphRect.width * _viewRange.width;
            float value = _viewRange.yMin + (_graphRect.yMax - gui.y) / _graphRect.height * _viewRange.height;
            return new Vector2(time, value);
        }

        // Mathf.Round는 .5를 짝수 쪽으로 보내(4.5→4, 5.5→6) 스냅 방향이 들쭉날쭉하므로 항상 올림 쪽으로 반올림한다
        private static float SnapLevel(float time)
        {
            return Mathf.Floor(time + 0.5f);
        }

        /// <summary>격자선 간격이 화면에서 MinGridSpacing 이상이 되는 1·2·5 × 10^n 단위.</summary>
        private static float GetGridStep(float range, float pixels)
        {
            float rawStep = range * MinGridSpacing / Mathf.Max(pixels, 1f);
            float magnitude = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(rawStep)));
            float residual = rawStep / magnitude;

            if (residual <= 1f)
            {
                return magnitude;
            }

            if (residual <= 2f)
            {
                return 2f * magnitude;
            }

            if (residual <= 5f)
            {
                return 5f * magnitude;
            }

            return 10f * magnitude;
        }

        private static string GetLabelFormat(float step)
        {
            int decimals = Mathf.Max(0, Mathf.CeilToInt(-Mathf.Log10(step)));
            return "F" + decimals;
        }
    }
}
