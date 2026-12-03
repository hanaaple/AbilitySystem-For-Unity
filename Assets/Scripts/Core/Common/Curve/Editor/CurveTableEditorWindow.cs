using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Core.Common.Curve.Editor
{
    /// <summary>커브 테이블 편집 창 — 커브 그래프·표 보기. 편집은 사본에 하고 Ctrl+S 때 에셋에 반영한다.</summary>
    internal sealed class CurveTableEditorWindow : EditorWindow
    {
        private enum ViewMode
        {
            Curve,
            Grid,
        }

        private const float RowListWidth = 260f;
        private const float RowHeight = 20f;
        private const float InterpPopupWidth = 72f;
        private const string NewRowName = "NewRow";
        private const float ScrollWheelStep = 20f;

        private static readonly string[] ViewModeLabels = { "Curve", "Grid" };
        private static readonly Color SelectedRowColor = new(0.24f, 0.48f, 0.9f, 0.45f);
        private static readonly Color SelectedRowAccentColor = new(0.35f, 0.6f, 1f);
        private static readonly Color SeparatorColor = new(0f, 0f, 0f, 0.35f);

        [SerializeField] private CurveTable _asset;

        // 편집은 에셋의 사본에 하고 저장(Ctrl+S) 때만 에셋에 덮어써서, 저장 전 변경이 Play·다른 참조에 새지 않게 한다
        [SerializeField] private CurveTable _table;

        // 사본의 dirty 횟수가 마지막 저장·되읽기 때와 다르면 저장 안 된 변경이 있다. 편집 코드는 SetDirty만 부르면 된다
        [SerializeField] private int _savedDirtyCount;

        [SerializeField] private ViewMode _viewMode;

        // 창에만 필요한 보기 상태라 에셋에 저장하지 않는다. 행 추가·삭제·Undo로 수가 어긋나면 SyncRowVisible이 맞춘다
        [SerializeField] private List<bool> _rowVisible = new();

        private readonly CurveGraphView _graph = new();
        private CurveGridView _grid;
        private Vector2 _rowListScroll;

        private void OnEnable()
        {
            _grid = new CurveGridView(this);
            saveChangesMessage = "저장하지 않은 커브 테이블 변경이 있다. 저장할까?";
            Undo.undoRedoPerformed += OnUndoRedo;
            EnsureWorkingCopy();
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedo;
        }

        private void OnFocus()
        {
            // 저장 안 된 변경이 없으면, 창 밖(인스펙터·VCS)에서 바뀐 에셋을 다시 읽는다.
            // hasUnsavedChanges는 OnGUI 끝에서만 갱신돼 직전 편집(ExitGUI로 끝난 GUI 등)을 놓칠 수 있어 먼저 맞춘다
            UpdateUnsavedState();
            if (_asset != null && _table != null && !hasUnsavedChanges)
            {
                CopyTable(_asset, _table);
                _savedDirtyCount = EditorUtility.GetDirtyCount(_table);
            }
        }

        // 창이 열린 채 에셋 파일 이름이 바뀌면 제목을 따라 바꾼다
        private void OnProjectChange()
        {
            RefreshTitle();
        }

        private void OnDestroy()
        {
            if (_table != null)
            {
                DestroyImmediate(_table);
            }
        }

        private void OnGUI()
        {
            if (_table == null)
            {
                EditorGUILayout.HelpBox("Curve Table 에셋을 더블클릭하면 열린다.", MessageType.Info);
                return;
            }

            int graphControlId = CurveGraphView.GetControlId();

            SyncRowVisible();
            DrawToolbar();

            if (_viewMode == ViewMode.Curve)
            {
                EditorGUILayout.BeginHorizontal();
                DrawRowList();
                Rect graphRect = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                _graph.OnGUI(graphRect, graphControlId, _table, _rowVisible);
                EditorGUILayout.EndHorizontal();
            }
            else
            {
                DrawGridView();
            }

            UpdateUnsavedState();
        }

        public override void SaveChanges()
        {
            if (_asset == null || _table == null)
            {
                return;
            }

            CopyTable(_table, _asset);
            EditorUtility.SetDirty(_asset);
            AssetDatabase.SaveAssetIfDirty(_asset);
            _savedDirtyCount = EditorUtility.GetDirtyCount(_table);
            base.SaveChanges();
        }

        public override void DiscardChanges()
        {
            if (_asset != null && _table != null)
            {
                CopyTable(_asset, _table);
                _savedDirtyCount = EditorUtility.GetDirtyCount(_table);
            }

            base.DiscardChanges();
        }

        public static void Open(CurveTable table)
        {
            var window = GetWindow<CurveTableEditorWindow>();
            if (window._asset != table)
            {
                if (window.hasUnsavedChanges && !window.ResolveUnsavedChanges())
                {
                    return;
                }

                window.SetAsset(table);
            }

            window.Show();
        }

        [OnOpenAsset]
        private static bool OnOpenAsset(EntityId entityId, int line)
        {
            if (EditorUtility.EntityIdToObject(entityId) is not CurveTable table)
            {
                return false;
            }

            Open(table);
            return true;
        }

        // 창 OnGUI의 키 처리로는 전역 Ctrl+S(씬 저장)가 먼저 가져간다. 창 문맥 단축키는 창에 포커스가 있을 때 전역보다 앞선다
        [Shortcut("Curve Table Editor/Save", typeof(CurveTableEditorWindow), KeyCode.S, ShortcutModifiers.Action)]
        private static void SaveShortcut(ShortcutArguments args)
        {
            ((CurveTableEditorWindow)args.context).SaveChanges();
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            EditorGUI.BeginChangeCheck();
            _viewMode = (ViewMode)GUILayout.Toolbar((int)_viewMode, ViewModeLabels, EditorStyles.toolbarButton, GUILayout.Width(110f));
            if (EditorGUI.EndChangeCheck())
            {
                // 표에서 키를 넣고 지우면 그래프가 들고 있던 키 인덱스가 다른 키를 가리킬 수 있다
                _graph.ClearKeySelection();
                GUIUtility.keyboardControl = 0;
            }

            if (_viewMode == ViewMode.Curve)
            {
                GUILayout.Space(12f);
                if (GUILayout.Button("Frame All", EditorStyles.toolbarButton, GUILayout.Width(70f)))
                {
                    _graph.RequestFrame();
                }

                _graph.SnapTime = GUILayout.Toggle(_graph.SnapTime, new GUIContent("Snap Level", "키의 시간(레벨)을 정수로 맞춘다."), EditorStyles.toolbarButton, GUILayout.Width(76f));

                GUILayout.Space(12f);
                DrawSelectedKeyFields();
            }

            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawSelectedKeyFields()
        {
            // 선택이 없어도 칸을 숨기지 않고 비활성으로 둬, 키를 고를 때마다 툴바가 들썩이지 않게 한다
            bool hasKey = _graph.TryGetSelectedKey(_table, out SimpleCurveKey key);

            float previousLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 38f;
            EditorGUI.BeginDisabledGroup(!hasKey);
            EditorGUI.BeginChangeCheck();
            float time = EditorGUILayout.DelayedFloatField("Level", key.Time, GUILayout.Width(110f));
            float value = EditorGUILayout.DelayedFloatField("Value", key.Value, GUILayout.Width(110f));
            bool changed = EditorGUI.EndChangeCheck();
            EditorGUI.EndDisabledGroup();
            EditorGUIUtility.labelWidth = previousLabelWidth;

            if (changed && hasKey)
            {
                _graph.SetSelectedKey(_table, time, value);
            }
        }

        private void DrawRowList()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(RowListWidth));
            _rowListScroll = EditorGUILayout.BeginScrollView(_rowListScroll);

            IReadOnlyList<CurveTableRow> rows = _table.Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                Rect rowRect = EditorGUILayout.GetControlRect(false, RowHeight);
                if (DrawRow(rowRect, i, rows[i], true))
                {
                    // 행을 지우면 남은 목록이 이번 레이아웃과 어긋나므로 이 GUI를 끝낸다
                    GUIUtility.ExitGUI();
                }
            }

            EditorGUILayout.EndScrollView();

            if (GUILayout.Button("+ Add Row"))
            {
                AddRow();
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawGridView()
        {
            Rect bodyRect = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            var rowHeaderRect = new Rect(bodyRect.x, bodyRect.y, RowListWidth, bodyRect.height);
            var gridRect = new Rect(rowHeaderRect.xMax, bodyRect.y, bodyRect.width - RowListWidth, bodyRect.height);

            int selectedRow = _grid.OnGUI(gridRect, _table, _graph.SelectedRow);
            if (selectedRow != _graph.SelectedRow)
            {
                _graph.SelectedRow = selectedRow;
                Repaint();
            }

            DrawGridRowHeaders(rowHeaderRect);

            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(new Rect(rowHeaderRect.xMax - 1f, bodyRect.y, 1f, bodyRect.height), SeparatorColor);
            }
        }

        // 표 왼쪽에 고정된 행 이름 열. 세로 스크롤은 표를 따라간다
        private void DrawGridRowHeaders(Rect rect)
        {
            var cornerRect = new Rect(rect.x, rect.y, rect.width, CurveGridView.HeaderHeight);
            var viewportRect = new Rect(rect.x, cornerRect.yMax, rect.width, rect.height - CurveGridView.HeaderHeight);

            GUI.Label(cornerRect, "Row  /  Level", EditorStyles.miniBoldLabel);

            if (Event.current.type == EventType.ScrollWheel && viewportRect.Contains(Event.current.mousePosition))
            {
                _grid.ScrollBy(Event.current.delta.y * ScrollWheelStep);
                Event.current.Use();
            }

            GUI.BeginClip(viewportRect);
            float scrollY = _grid.ScrollY;
            IReadOnlyList<CurveTableRow> rows = _table.Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                var rowRect = new Rect(0f, i * CurveGridView.RowHeight - scrollY, viewportRect.width, CurveGridView.RowHeight);
                if (DrawRow(rowRect, i, rows[i], false))
                {
                    GUI.EndClip();
                    GUIUtility.ExitGUI();
                }
            }

            var addRect = new Rect(2f, rows.Count * CurveGridView.RowHeight - scrollY + 1f, viewportRect.width - 4f, CurveGridView.RowHeight - 2f);
            if (GUI.Button(addRect, "+ Add Row"))
            {
                AddRow();
            }

            GUI.EndClip();
        }

        /// <param name="showVisibility">그래프에만 의미가 있는 보이기 토글을 그릴지.</param>
        /// <returns>행을 지웠으면 true.</returns>
        private bool DrawRow(Rect rect, int index, CurveTableRow row, bool showVisibility)
        {
            bool isSelected = index == _graph.SelectedRow;

            if (Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition) && !isSelected)
            {
                // 이름 칸을 눌러도 행이 선택되도록 이벤트를 소비하지 않는다
                _graph.SelectedRow = index;
                _graph.ClearKeySelection();
                Repaint();
            }

            if (isSelected)
            {
                EditorGUI.DrawRect(rect, SelectedRowColor);
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, 3f, rect.height), SelectedRowAccentColor);
            }

            var visibleRect = new Rect(rect.x + 2f, rect.y + 2f, 16f, rect.height - 4f);
            float colorX = showVisibility ? visibleRect.xMax + 2f : rect.x + 6f;
            var colorRect = new Rect(colorX, rect.y + 5f, 10f, rect.height - 10f);
            var deleteRect = new Rect(rect.xMax - 20f, rect.y + 1f, 20f, rect.height - 2f);
            var interpRect = new Rect(deleteRect.x - InterpPopupWidth - 2f, rect.y + 1f, InterpPopupWidth, rect.height - 2f);
            var nameRect = new Rect(colorRect.xMax + 6f, rect.y + 1f, interpRect.x - colorRect.xMax - 10f, rect.height - 2f);

            if (showVisibility)
            {
                _rowVisible[index] = EditorGUI.Toggle(visibleRect, _rowVisible[index]);
            }

            EditorGUI.DrawRect(colorRect, CurveGraphView.GetCurveColor(index));

            EditorGUI.BeginChangeCheck();
            string newName = EditorGUI.DelayedTextField(nameRect, row.RowName);
            if (EditorGUI.EndChangeCheck())
            {
                RenameRow(row, newName);
            }

            EditorGUI.BeginChangeCheck();
            var interpMode = (CurveInterpMode)EditorGUI.EnumPopup(interpRect, row.Curve.InterpMode);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(_table, "Change Curve Interp Mode");
                row.Curve.SetInterpMode(interpMode);
                EditorUtility.SetDirty(_table);
            }

            if (GUI.Button(deleteRect, new GUIContent("×", "행 삭제"), EditorStyles.miniButton))
            {
                DeleteRow(index);
                return true;
            }

            return false;
        }

        private void AddRow()
        {
            Undo.RecordObject(_table, "Add Curve Row");
            _table.AddRow(MakeUniqueRowName(NewRowName));
            EditorUtility.SetDirty(_table);
            _rowVisible.Add(true);
            _graph.SelectedRow = _table.Rows.Count - 1;
            _graph.ClearKeySelection();
        }

        private void DeleteRow(int index)
        {
            Undo.RecordObject(_table, "Delete Curve Row");
            _table.RemoveRowAt(index);
            EditorUtility.SetDirty(_table);
            _rowVisible.RemoveAt(index);

            if (_graph.SelectedRow >= index)
            {
                _graph.SelectedRow = Mathf.Min(_graph.SelectedRow, _table.Rows.Count - 1);
            }

            _graph.ClearKeySelection();
        }

        private void RenameRow(CurveTableRow row, string newName)
        {
            newName = newName.Trim();
            if (newName == row.RowName)
            {
                return;
            }

            // 행 이름이 조회 키라 비거나 겹치면 받지 않는다
            if (string.IsNullOrEmpty(newName) || FindRow(newName) != null)
            {
                ShowNotification(new GUIContent(string.IsNullOrEmpty(newName) ? "행 이름이 비었다" : $"'{newName}' 행이 이미 있다"));
                return;
            }

            Undo.RecordObject(_table, "Rename Curve Row");
            row.SetRowName(newName);
            EditorUtility.SetDirty(_table);
        }

        private string MakeUniqueRowName(string baseName)
        {
            string name = baseName;
            for (int suffix = 1; FindRow(name) != null; suffix++)
            {
                name = $"{baseName}_{suffix}";
            }

            return name;
        }

        private CurveTableRow FindRow(string rowName)
        {
            foreach (CurveTableRow row in _table.Rows)
            {
                if (row.RowName == rowName)
                {
                    return row;
                }
            }

            return null;
        }

        private void SetAsset(CurveTable asset)
        {
            if (_table != null)
            {
                DestroyImmediate(_table);
            }

            _asset = asset;
            _table = CreateWorkingCopy(asset);
            _savedDirtyCount = EditorUtility.GetDirtyCount(_table);
            hasUnsavedChanges = false;

            RefreshTitle();
            _rowVisible.Clear();
            _graph.SelectedRow = asset.Rows.Count > 0 ? 0 : -1;
            _graph.ClearKeySelection();
            _graph.RequestFrame();
            _grid.Reset();
        }

        private void EnsureWorkingCopy()
        {
            // 사본 도입 전에 열린 창은 _table에 에셋 자체를 들고 있다
            if (_asset == null && _table != null && EditorUtility.IsPersistent(_table))
            {
                _asset = _table;
                _table = null;
            }

            if (_asset != null && _table == null)
            {
                _table = CreateWorkingCopy(_asset);
                _savedDirtyCount = EditorUtility.GetDirtyCount(_table);
            }
        }

        /// <returns>다른 테이블로 넘어가도 되면 true(저장했거나 버림), 취소면 false.</returns>
        private bool ResolveUnsavedChanges()
        {
            int choice = EditorUtility.DisplayDialogComplex(
                "저장하지 않은 변경",
                $"'{_asset.name}'에 저장하지 않은 변경이 있다.",
                "Save",
                "Cancel",
                "Discard");

            switch (choice)
            {
                case 0:
                    SaveChanges();
                    return true;
                case 2:
                    DiscardChanges();
                    return true;
                default:
                    return false;
            }
        }

        private void RefreshTitle()
        {
            if (_asset != null && titleContent.text != _asset.name)
            {
                titleContent = new GUIContent(_asset.name);
            }
        }

        private void UpdateUnsavedState()
        {
            bool dirty = _table != null && EditorUtility.GetDirtyCount(_table) != _savedDirtyCount;
            if (dirty != hasUnsavedChanges)
            {
                hasUnsavedChanges = dirty;
                Repaint();
            }
        }

        private static CurveTable CreateWorkingCopy(CurveTable asset)
        {
            CurveTable copy = Instantiate(asset);
            copy.name = asset.name;
            copy.hideFlags = HideFlags.HideAndDontSave;
            return copy;
        }

        private static void CopyTable(CurveTable source, CurveTable destination)
        {
            // 직렬화 복사는 hideFlags·이름까지 덮는다. hideFlags가 덮이면 에셋이 저장 안 됨 상태가 되거나 사본이 씬 저장에 끼고,
            // 이름이 덮이면 창이 열린 뒤 바뀐 에셋 파일 이름이 저장 때 옛 이름으로 돌아가 파일 이름과 어긋난다
            HideFlags hideFlags = destination.hideFlags;
            string objectName = destination.name;
            EditorUtility.CopySerialized(source, destination);
            destination.hideFlags = hideFlags;
            destination.name = objectName;
        }

        private void OnUndoRedo()
        {
            UpdateUnsavedState();
            Repaint();
        }

        private void SyncRowVisible()
        {
            int rowCount = _table.Rows.Count;
            while (_rowVisible.Count < rowCount)
            {
                _rowVisible.Add(true);
            }

            if (_rowVisible.Count > rowCount)
            {
                _rowVisible.RemoveRange(rowCount, _rowVisible.Count - rowCount);
            }
        }
    }
}
