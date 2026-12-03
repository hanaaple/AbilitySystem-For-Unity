using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Core.Common.Curve;
using UnityEditor;
using UnityEngine;

namespace Test.Editor
{
    // 클릭 한 번으로 커브 테이블 편집 창의 저장 흐름·표 편집·그래프 이동을 검증하는 에디터 전용 셀프체크.
    // W: 사본 편집·저장·버림 / X: 창 밖 변경·이름 변경 / Y: 표 편집 / Z: 그래프 이동·Undo·정리
    // 창이 Core.Editor의 internal이라 리플렉션으로 부른다. 유저가 연 창은 건드리지 않게 자기 창 인스턴스를 따로 만든다.
    public static class CurveTableEditorSelfCheck
    {
        private const string WindowTypeName = "Core.Common.Curve.Editor.CurveTableEditorWindow, Core.Editor";
        private const string TempFolder = "Assets/_Test";
        private const string AssetPath = TempFolder + "/CT_QA_EditorCheck.asset";
        private const string OtherAssetPath = TempFolder + "/CT_QA_EditorCheck_Other.asset";
        private const string RenamedName = "CT_QA_EditorCheck_Renamed";
        private const string RenamedAssetPath = TempFolder + "/" + RenamedName + ".asset";

        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        [MenuItem("Tools/Ability System/Run Curve Table Editor Self-Check")]
        public static void Run()
        {
            int passed = 0;
            int failed = 0;

            void Check(string label, bool condition)
            {
                if (condition)
                {
                    passed++;
                    Debug.Log($"[CurveTableEditor PASS] {label}");
                }
                else
                {
                    failed++;
                    Debug.LogError($"[CurveTableEditor FAIL] {label}");
                }
            }

            Type windowType = Type.GetType(WindowTypeName);
            if (windowType == null)
            {
                Check($"창 타입 {WindowTypeName} 찾기", false);
                Debug.Log($"[CurveTableEditor Self-Check] passed {passed} / failed {failed}");
                return;
            }

            int leakedBefore = CountWorkingCopies();
            var created = new List<UnityEngine.Object>();
            EditorWindow window = null;
            try
            {
                CurveTable asset = CreateTableAsset(AssetPath);
                CurveTable other = CreateTableAsset(OtherAssetPath);
                window = (EditorWindow)ScriptableObject.CreateInstance(windowType);
                Invoke(window, "SetAsset", asset);

                RunSaveFlowChecks(window, asset, Check);
                RunExternalChangeChecks(window, asset, Check);
                RunRenameChecks(window, asset, Check);
                RunRowNameChecks(window, Check);
                RunGridChecks(window, Check);
                RunUndoChecks(window, Check);
                RunPanChecks(window, Check);
                RunSwitchAndCloseChecks(ref window, other, leakedBefore, Check);
            }
            catch (Exception e)
            {
                Exception inner = e is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : e;
                Check($"검사 중 예외: {inner.GetType().Name} — {inner.Message}", false);
            }
            finally
            {
                if (window != null)
                {
                    ClearWindowUndo(window);
                    Invoke(window, "DiscardChanges");
                    window.Close();
                }

                // 검사가 이름 변경 직전·직후 어디서 멈췄든 남지 않게 두 이름을 모두 지운다
                AssetDatabase.DeleteAsset(AssetPath);
                AssetDatabase.DeleteAsset(RenamedAssetPath);
                AssetDatabase.DeleteAsset(OtherAssetPath);
            }

            Debug.Log($"[CurveTableEditor Self-Check] passed {passed} / failed {failed}");
        }

        // ── W. 편집은 사본에, 저장 때만 에셋에 ──
        private static void RunSaveFlowChecks(EditorWindow window, CurveTable asset, Action<string, bool> check)
        {
            CurveTable copy = GetCopy(window);
            check("W-1 열면 사본은 에셋과 다른 저장 안 되는 객체", copy != null && copy != asset && !EditorUtility.IsPersistent(copy) && copy.hideFlags == HideFlags.HideAndDontSave);
            check("W-2 열자마자 저장 안 된 변경 없음, 제목 = 에셋 이름", !IsDirty(window) && window.titleContent.text == asset.name);

            Invoke(window, "AddRow");
            check("W-3 행 추가 → 저장 안 된 변경 있음, 에셋은 그대로 2행", IsDirty(window) && asset.Rows.Count == 2 && copy.Rows.Count == 3);

            Invoke(window, "SaveChanges");
            string fileText = File.ReadAllText(AssetDatabase.GetAssetPath(asset));
            check("W-4 저장 → 에셋 3행, 디스크에도 기록, 저장 안 된 변경 없음", asset.Rows.Count == 3 && fileText.Contains("NewRow") && !IsDirty(window) && !EditorUtility.IsDirty(asset));
            check("W-5 저장 뒤 에셋 hideFlags 그대로", asset.hideFlags == HideFlags.None && copy.hideFlags == HideFlags.HideAndDontSave);

            Invoke(window, "AddRow");
            Invoke(window, "DiscardChanges");
            check("W-6 행 추가 뒤 버림 → 사본이 에셋(3행)으로 돌아감, 저장 안 된 변경 없음", copy.Rows.Count == 3 && !IsDirty(window));
        }

        // ── X. 창 밖에서 에셋이 바뀔 때 ──
        private static void RunExternalChangeChecks(EditorWindow window, CurveTable asset, Action<string, bool> check)
        {
            CurveTable copy = GetCopy(window);

            SetRowName(asset, 0, "A_External");
            Invoke(window, "OnFocus");
            check("X-1 저장 안 된 변경 없을 때 밖에서 바뀜 → 포커스 때 사본이 다시 읽음", copy.Rows[0].RowName == "A_External" && !IsDirty(window));

            Invoke(window, "AddRow");
            SetRowName(asset, 0, "A_External2");
            Invoke(window, "OnFocus");
            check("X-2 저장 안 된 변경 있을 때 밖에서 바뀜 → 사본(유저 편집) 유지", copy.Rows.Count == 4 && copy.Rows[0].RowName == "A_External" && IsDirty(window));
            Invoke(window, "DiscardChanges");
        }

        // ── X. 창이 열린 채 에셋 파일 이름이 바뀔 때 ──
        private static void RunRenameChecks(EditorWindow window, CurveTable asset, Action<string, bool> check)
        {
            AssetDatabase.RenameAsset(AssetPath, RenamedName);

            Invoke(window, "AddRow");
            Invoke(window, "SaveChanges");
            check("X-3 이름 바뀐 뒤 저장 → 에셋 이름이 파일 이름과 같음", asset.name == RenamedName);

            Invoke(window, "OnProjectChange");
            check("X-4 이름 바뀐 뒤 프로젝트 변경 알림 → 창 제목도 새 이름", window.titleContent.text == RenamedName);
        }

        // ── X. 행 이름 바꾸기 ──
        private static void RunRowNameChecks(EditorWindow window, Action<string, bool> check)
        {
            CurveTable copy = GetCopy(window);
            CurveTableRow row = copy.Rows[0];
            string original = row.RowName;
            string otherName = copy.Rows[1].RowName;

            Invoke(window, "RenameRow", row, otherName);
            Invoke(window, "RenameRow", row, "   ");
            check("X-5 겹치는 이름·빈 이름 → 거부", row.RowName == original);

            Invoke(window, "RenameRow", row, "  Trimmed  ");
            check("X-6 앞뒤 공백 → 잘라서 받음", row.RowName == "Trimmed");
            Invoke(window, "DiscardChanges");
        }

        // ── Y. 표 편집 ──
        private static void RunGridChecks(EditorWindow window, Action<string, bool> check)
        {
            CurveTable copy = GetCopy(window);
            object grid = GetField(window, "_grid");
            SimpleCurve curve = copy.Rows[0].Curve; // A: (1,1)(2,2)(3,3)

            void Apply(float time, string text)
            {
                Invoke(grid, "ApplyCell", copy, curve, time, KeyIndex(curve, time), text);
            }

            Apply(5f, "7");
            check("Y-1 빈 칸에 숫자 → 키 추가", KeyIndex(curve, 5f) >= 0 && Mathf.Approximately(curve.Keys[KeyIndex(curve, 5f)].Value, 7f));
            Apply(2f, "1.5");
            check("Y-2 키 칸 수정 → 값 바뀜", Mathf.Approximately(curve.Keys[KeyIndex(curve, 2f)].Value, 1.5f));
            Apply(3f, "1e2");
            check("Y-3 지수 표기 → 100", Mathf.Approximately(curve.Keys[KeyIndex(curve, 3f)].Value, 100f));

            int keyCount = curve.Keys.Count;
            Apply(2f, "abc");
            Apply(2f, "NaN");
            Apply(2f, "Infinity");
            Apply(2f, "1,5");
            check("Y-4 숫자 아님·NaN·무한·쉼표 소수 → 거부, 값 그대로", curve.Keys.Count == keyCount && Mathf.Approximately(curve.Keys[KeyIndex(curve, 2f)].Value, 1.5f));

            Apply(5f, "");
            var pending = (IList)GetField(grid, "_pendingColumns");
            check("Y-5 키를 비우면 지움, 그 레벨에 남은 키가 없으면 빈 열로 남김", KeyIndex(curve, 5f) < 0 && pending.Contains(5f));
            Apply(4f, "");
            check("Y-6 키 없는 칸 비우기 → 아무 일 없음", curve.Keys.Count == keyCount - 1);

            Invoke(grid, "BuildColumns", copy);
            Invoke(grid, "MoveColumn", copy, 1f, 10f);
            SimpleCurve rowB = copy.Rows[1].Curve; // B: (1,10)
            check("Y-7 열 이동 1 → 10 → 모든 행의 키가 옮겨지고 시간 순서 유지", KeyIndex(curve, 1f) < 0 && KeyIndex(curve, 10f) == curve.Keys.Count - 1 && KeyIndex(rowB, 10f) >= 0);

            Invoke(grid, "BuildColumns", copy);
            Invoke(grid, "MoveColumn", copy, 10f, 2f);
            check("Y-8 이미 있는 레벨로 열 이동 → 거부", KeyIndex(curve, 10f) >= 0 && KeyIndex(rowB, 10f) >= 0);

            Invoke(grid, "DeleteColumn", copy, 10f);
            check("Y-9 열 삭제 → 모든 행에서 그 레벨 키 제거", KeyIndex(curve, 10f) < 0 && KeyIndex(rowB, 10f) < 0);
            Invoke(window, "DiscardChanges");
        }

        // ── Z. 사본 편집이 Undo에 기록되는지 ──
        // 유저 Undo 기록을 건드리지 않게, 이 검사가 연 그룹부터만 되돌린다(PerformUndo는 맨 위 그룹을 되돌려 남의 기록일 수 있다)
        private static void RunUndoChecks(EditorWindow window, Action<string, bool> check)
        {
            CurveTable copy = GetCopy(window);
            int rowCount = copy.Rows.Count;

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Invoke(window, "AddRow");
            bool added = copy.Rows.Count == rowCount + 1;
            Undo.RevertAllDownToGroup(group);
            check("Z-1 행 추가가 Undo에 기록돼 되돌릴 수 있음", added && copy.Rows.Count == rowCount);

            Undo.IncrementCurrentGroup();
            group = Undo.GetCurrentGroup();
            object grid = GetField(window, "_grid");
            SimpleCurve curve = copy.Rows[0].Curve;
            int keyCount = curve.Keys.Count;
            Invoke(grid, "ApplyCell", copy, curve, 50f, -1, "5");
            Undo.RevertAllDownToGroup(group);
            check("Z-2 표에서 넣은 키도 Undo로 되돌릴 수 있음", curve.Keys.Count == keyCount);
            Invoke(window, "DiscardChanges");
        }

        // ── Z. 그래프 이동(가운데 버튼·Ctrl·Alt+드래그) ──
        private static void RunPanChecks(EditorWindow window, Action<string, bool> check)
        {
            window.ShowUtility();
            window.position = new Rect(120f, 120f, 900f, 500f);
            object graph = GetField(window, "_graph");
            var start = new Vector2(600f, 260f);

            // 처음 그리는 이벤트에서 화면 맞춤(Frame)이 한 번 일어나 범위가 바뀌므로, 이동 없는 가운데 클릭으로 먼저 흘려보낸다
            window.SendEvent(new Event { type = EventType.MouseDown, button = 2, mousePosition = start, clickCount = 1 });
            window.SendEvent(new Event { type = EventType.MouseUp, button = 2, mousePosition = start });
            if ((bool)GetField(graph, "_frameRequested"))
            {
                check("Z-pre 화면 맞춤이 끝나지 않아 이동 검사 건너뜀", false);
                return;
            }

            float PanBy(int button, EventModifiers modifiers)
            {
                var before = (Rect)GetField(graph, "_viewRange");
                window.SendEvent(new Event { type = EventType.MouseDown, button = button, modifiers = modifiers, mousePosition = start, clickCount = 1 });
                window.SendEvent(new Event { type = EventType.MouseDrag, button = button, modifiers = modifiers, mousePosition = start + new Vector2(100f, 0f), delta = new Vector2(100f, 0f) });
                window.SendEvent(new Event { type = EventType.MouseUp, button = button, modifiers = modifiers, mousePosition = start + new Vector2(100f, 0f) });
                var after = (Rect)GetField(graph, "_viewRange");
                return after.x - before.x;
            }

            check("Z-3 Ctrl+왼쪽 드래그 → 오른쪽으로 끌면 보이는 범위가 왼쪽으로", PanBy(0, EventModifiers.Control) < 0f);
            check("Z-4 Alt+왼쪽 드래그 → 이동", PanBy(0, EventModifiers.Alt) < 0f);
            check("Z-5 가운데 버튼 드래그 → 이동", PanBy(2, EventModifiers.None) < 0f);
            check("Z-6 그냥 왼쪽 드래그(빈 곳) → 이동 안 함", Mathf.Approximately(PanBy(0, EventModifiers.None), 0f));
            Invoke(window, "DiscardChanges");
        }

        // ── Z. 다른 테이블로 바꾸거나 닫으면 사본을 치우는지 ──
        private static void RunSwitchAndCloseChecks(ref EditorWindow window, CurveTable other, int leakedBefore, Action<string, bool> check)
        {
            CurveTable oldCopy = GetCopy(window);
            ClearWindowUndo(window);
            Invoke(window, "SetAsset", other);
            check("Z-7 다른 테이블로 바꾸면 이전 사본 파괴", oldCopy == null && GetCopy(window) != null && window.titleContent.text == other.name);

            ClearWindowUndo(window);
            window.Close();
            window = null;
            check("Z-8 창을 닫으면 사본이 남지 않음", CountWorkingCopies() == leakedBefore);
        }

        private static CurveTable CreateTableAsset(string path)
        {
            if (!AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.CreateFolder("Assets", "_Test");
            }

            AssetDatabase.DeleteAsset(path);
            CurveTable table = ScriptableObject.CreateInstance<CurveTable>();
            AssetDatabase.CreateAsset(table, path);

            var so = new SerializedObject(table);
            SerializedProperty rows = so.FindProperty("_rows");
            AddRow(rows, "A", new Vector2(1f, 1f), new Vector2(2f, 2f), new Vector2(3f, 3f));
            AddRow(rows, "B", new Vector2(1f, 10f));
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(table);
            return table;
        }

        private static void AddRow(SerializedProperty rows, string rowName, params Vector2[] keys)
        {
            rows.arraySize++;
            SerializedProperty row = rows.GetArrayElementAtIndex(rows.arraySize - 1);
            row.FindPropertyRelative("_rowName").stringValue = rowName;
            SerializedProperty keysProperty = row.FindPropertyRelative("_curve._keys");
            keysProperty.arraySize = keys.Length;
            for (int i = 0; i < keys.Length; i++)
            {
                SerializedProperty key = keysProperty.GetArrayElementAtIndex(i);
                key.FindPropertyRelative("_time").floatValue = keys[i].x;
                key.FindPropertyRelative("_value").floatValue = keys[i].y;
            }
        }

        // SimpleCurve.FindKeyIndex는 Core internal이라 같은 근사 비교로 찾는다
        private static int KeyIndex(SimpleCurve curve, float time)
        {
            for (int i = 0; i < curve.Keys.Count; i++)
            {
                if (Mathf.Approximately(curve.Keys[i].Time, time))
                {
                    return i;
                }
            }

            return -1;
        }

        private static void SetRowName(CurveTable table, int index, string rowName)
        {
            var so = new SerializedObject(table);
            so.FindProperty("_rows").GetArrayElementAtIndex(index).FindPropertyRelative("_rowName").stringValue = rowName;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static bool IsDirty(EditorWindow window)
        {
            Invoke(window, "UpdateUnsavedState");
            return window.hasUnsavedChanges;
        }

        private static CurveTable GetCopy(EditorWindow window)
        {
            return (CurveTable)GetField(window, "_table");
        }

        private static int CountWorkingCopies()
        {
            int count = 0;
            foreach (CurveTable table in Resources.FindObjectsOfTypeAll<CurveTable>())
            {
                if (!EditorUtility.IsPersistent(table))
                {
                    count++;
                }
            }

            return count;
        }

        // 검사가 사본에 남긴 Undo 기록이 유저의 Ctrl+Z에 섞이지 않게 사본 것만 지운다(유저 기록은 그대로)
        private static void ClearWindowUndo(EditorWindow window)
        {
            CurveTable copy = GetCopy(window);
            if (copy != null)
            {
                Undo.ClearUndo(copy);
            }
        }

        private static object GetField(object target, string name)
        {
            FieldInfo field = target.GetType().GetField(name, Instance);
            if (field == null)
            {
                throw new InvalidOperationException($"필드 '{name}'을 {target.GetType().Name}에서 찾지 못함.");
            }

            return field.GetValue(target);
        }

        private static object Invoke(object target, string name, params object[] args)
        {
            MethodInfo method = target.GetType().GetMethod(name, Instance);
            if (method == null)
            {
                throw new InvalidOperationException($"메서드 '{name}'을 {target.GetType().Name}에서 찾지 못함.");
            }

            return method.Invoke(target, args);
        }
    }
}
