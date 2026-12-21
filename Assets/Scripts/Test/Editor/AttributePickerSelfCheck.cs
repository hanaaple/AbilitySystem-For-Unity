using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Core.AbilitySystem.Abilities;
using Core.AbilitySystem.Attribute;
using Core.AbilitySystem.Attribute.Editor;
using Core.AbilitySystem.Effect;
using Core.AbilitySystem.Effect.Editor;
using Core.Common;
using Core.Common.Editor;
using Game.Character;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Test.Editor
{
    // 클릭 한 번으로 어트리뷰트 트리 선택기·서브클래스 팝업·SerializeReference 선택기의 트리 구성·선택·저장을 검증하는 에디터 전용 셀프체크.
    // AP-1~7: 어트리뷰트 팝업 트리·후보 Set·선택 콜백 / AP-17: 어트리뷰트 팝업 검색 결과 표시·구분선 없음·Set 묶음·첫 선택 / AP-8~10: 드로어 저장·Undo·표시 문자열 / AP-13: 서브클래스 팝업 트리 / AP-18: 서브클래스 팝업 검색 / AP-14~16: SerializeReference 교체·None
    // 팝업·드로어 내부가 Core.Editor의 internal·private이라 리플렉션으로 부른다. 팝업 창은 열지 않고 BuildRoot·ItemSelected만 부른다.
    public static class AttributePickerSelfCheck
    {
        private const string AttributeDropdownTypeName = "Core.AbilitySystem.Attribute.Editor.GameplayAttributeAdvancedDropdown, Core.Editor";
        private const string SubclassDropdownTypeName = "Core.Common.Editor.SubclassAdvancedDropdown, Core.Editor";
        private const string CallbackDataSourceTypeName = "UnityEditor.IMGUI.Controls.CallbackDataSource";
        private const string TestAssemblyPrefix = "Test.";
        private const string DefaultFolder = "Default";

        // Unity 구분선 항목 이름은 "SEPARATOR"다. 그 글자 하나와 이름 전체로 검색해 구분선이 결과에 섞이는지 본다.
        private const string SeparatorLetterSearch = "a";

        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        private static readonly string[] SeparatorSearches = { SeparatorLetterSearch, "separator" };

        [MenuItem("Tools/Ability System/Run Attribute Picker Self-Check")]
        public static void Run()
        {
            int passed = 0;
            int failed = 0;

            void Check(string label, bool condition)
            {
                if (condition)
                {
                    passed++;
                    Debug.Log($"[AttributePicker PASS] {label}");
                }
                else
                {
                    failed++;
                    Debug.LogError($"[AttributePicker FAIL] {label}");
                }
            }

            try
            {
                RunAttributeDropdownChecks(Check);
                RunAttributeSearchChecks(Check);
                RunDrawerChecks(Check);
                RunMixedValueChecks(Check);
                RunSubclassDropdownChecks(Check);
                RunSubclassSearchChecks(Check);
                RunSerializeReferenceChecks(Check);
            }
            catch (Exception e)
            {
                Exception inner = e is TargetInvocationException { InnerException: not null } tie ? tie.InnerException : e;
                Check($"검사 중 예외: {inner.GetType().Name} — {inner.Message}", false);
            }

            Debug.Log($"[AttributePicker Self-Check] passed {passed} / failed {failed}");
        }

        // ── AP-1~7. 어트리뷰트 팝업 트리 ──
        private static void RunAttributeDropdownChecks(Action<string, bool> check)
        {
            Type dropdownType = RequireType(AttributeDropdownTypeName);
            var selections = new List<(Type SetType, string FieldName)>();
            Action<Type, string> onSelected = (setType, fieldName) => selections.Add((setType, fieldName));
            var dropdown = (AdvancedDropdown)Activator.CreateInstance(dropdownType, onSelected, new AdvancedDropdownState());
            var root = (AdvancedDropdownItem)Invoke(dropdown, "BuildRoot");
            List<AdvancedDropdownItem> top = root.children.ToList();

            AdvancedDropdownItem none = top.Count > 0 ? top[0] : null;
            bool noneOk = none != null && none.name == "None" && IsAttributeItem(none) && GetItemSetType(none) == null && GetItemFieldName(none) == null;
            bool separatorOk = top.Count > 1 && IsSeparator(top[1]);
            check($"AP-1 루트 첫 항목 None(Set·필드 null), 다음 구분선 (루트 항목 {top.Count}개)", noneOk && separatorOk);

            // 트리에서 Set 노드(자식이 모두 Attribute 항목인 비-Attribute 항목)를 폴더 경로와 함께 모은다
            var actualSets = new List<(string FolderPath, AdvancedDropdownItem Node, Type SetType)>();
            void Walk(AdvancedDropdownItem item, string folderPath)
            {
                foreach (AdvancedDropdownItem child in item.children)
                {
                    if (IsSeparator(child) || IsAttributeItem(child))
                    {
                        continue;
                    }

                    List<AdvancedDropdownItem> grandChildren = child.children.ToList();
                    if (grandChildren.Count > 0 && grandChildren.All(IsAttributeItem))
                    {
                        actualSets.Add((folderPath, child, GetItemSetType(grandChildren[0])));
                    }
                    else
                    {
                        Walk(child, folderPath.Length == 0 ? child.name : folderPath + "/" + child.name);
                    }
                }
            }

            Walk(root, string.Empty);

            List<Type> expectedSets = TypeCache.GetTypesDerivedFrom<AttributeSet>()
                .Where(IsExpectedSelectableSet)
                .ToList();
            var expectedPairs = new HashSet<string>(expectedSets.Select(type => GetExpectedFolderPath(type) + "|" + type.AssemblyQualifiedName));
            var actualPairs = new HashSet<string>(actualSets.Select(entry => entry.FolderPath + "|" + entry.SetType?.AssemblyQualifiedName));
            string missing = string.Join(", ", expectedSets.Where(type => !actualPairs.Contains(GetExpectedFolderPath(type) + "|" + type.AssemblyQualifiedName)).Select(type => type.Name));
            string extra = string.Join(", ", actualSets.Where(entry => !expectedPairs.Contains(entry.FolderPath + "|" + entry.SetType?.AssemblyQualifiedName)).Select(entry => entry.SetType?.Name ?? entry.Node.name));
            check($"AP-2 트리의 Set = public·비추상·생성 가능·asmdef '{TestAssemblyPrefix}' 아님·필드 1개 이상, 각자 SubclassMenu 경로(없으면 {DefaultFolder}) 폴더 아래 (기대 {expectedSets.Count}, 실제 {actualSets.Count}, 빠짐 [{missing}], 더함 [{extra}])", actualSets.Count == expectedSets.Count && missing.Length == 0 && extra.Length == 0);

            bool noTestAssemblySet = actualSets.All(entry => entry.SetType != null && !entry.SetType.Assembly.GetName().Name.StartsWith(TestAssemblyPrefix, StringComparison.Ordinal));
            bool hasTestAssemblyCandidate = TypeCache.GetTypesDerivedFrom<AttributeSet>().Any(type => type.IsVisible && !type.IsAbstract && type.Assembly.GetName().Name.StartsWith(TestAssemblyPrefix, StringComparison.Ordinal));
            check($"AP-2b 테스트 어셈블리 Set은 트리에 없음 (전제: 테스트 어셈블리에 public Set 있음 {hasTestAssemblyCandidate})", hasTestAssemblyCandidate && noTestAssemblySet);

            List<string> leafPaths = actualSets.Select(entry => (entry.FolderPath.Length == 0 ? string.Empty : entry.FolderPath + "/") + entry.Node.name).ToList();
            bool ordered = leafPaths.SequenceEqual(leafPaths.OrderBy(path => path, StringComparer.Ordinal));
            check($"AP-2c Set 순서 = 메뉴 경로 서수순 ([{string.Join(", ", leafPaths)}])", ordered);

            var fieldMismatches = new List<string>();
            foreach ((string _, AdvancedDropdownItem node, Type setType) in actualSets)
            {
                GameplayAttributeHandle[] handles = AttributeSet.GetAttributesFromSetClass(setType).ToArray();
                List<AdvancedDropdownItem> items = node.children.ToList();
                bool nameOk = node.name == ObjectNames.NicifyVariableName(setType.Name);
                bool same = nameOk && items.Count == handles.Length;
                for (int i = 0; same && i < items.Count; i++)
                {
                    same = items[i].name == ObjectNames.NicifyVariableName(handles[i].FieldName) && GetItemSetType(items[i]) == setType && GetItemFieldName(items[i]) == handles[i].FieldName;
                }

                if (!same)
                {
                    fieldMismatches.Add(setType.Name);
                }
            }

            check($"AP-3 각 Set 아래 = GetAttributesFromSetClass 순서·Nicify 이름, 항목의 (Set, 필드) 일치 (어긋남 [{string.Join(", ", fieldMismatches)}])", actualSets.Count > 0 && fieldMismatches.Count == 0);

            List<AdvancedDropdownItem> selectable = CollectAttributeItems(root).ToList();
            List<int> ids = selectable.Select(item => item.id).ToList();
            // id는 AdvancedDropdownItem.AddChild가 (부모 id, 이름)으로 다시 매긴다 — 음수도 나오지만 선택에는 영향이 없다(실제 창에서 음수 id 항목 선택 확인). 그래서 중복만 본다.
            string duplicated = string.Join(", ", selectable.Where(item => ids.Count(id => id == item.id) > 1).Select(item => $"{GetItemSetType(item)?.Name}.{item.name}={item.id}"));
            check($"AP-4 선택 항목 id 중복 없음 ({ids.Count}개, 중복 [{duplicated}])", ids.Count > 1 && ids.Distinct().Count() == ids.Count);

            List<Type> fieldless = TypeCache.GetTypesDerivedFrom<AttributeSet>().Where(type => IsSelectableShape(type) && AttributeSet.GetAttributesFromSetClass(type).Length == 0).ToList();
            bool fieldlessAbsent = fieldless.All(type => actualSets.All(entry => entry.SetType != type) && FindByName(root, ObjectNames.NicifyVariableName(type.Name)) == null);
            check($"AP-5 필드 0개 Set은 트리에 없음 (후보 [{string.Join(", ", fieldless.Select(type => type.Name))}])", fieldlessAbsent);

            List<Type> nestedMenuSets = expectedSets.Where(type => GetMenuFolders(type).Length > 1).ToList();
            bool nestedOk = nestedMenuSets.All(type => actualSets.Any(entry => entry.SetType == type && entry.FolderPath == string.Join("/", GetMenuFolders(type))));
            check($"AP-6 여러 단계 SubclassMenu 경로의 Set은 그 폴더 단계 아래 (해당 Set [{string.Join(", ", nestedMenuSets.Select(type => type.Name))}])", nestedOk);

            AdvancedDropdownItem attributeItem = actualSets.Count > 0 ? actualSets[0].Node.children.First() : null;
            AdvancedDropdownItem setNode = actualSets.Count > 0 ? actualSets[0].Node : null;
            selections.Clear();
            Invoke(dropdown, "ItemSelected", attributeItem);
            Invoke(dropdown, "ItemSelected", none);
            Invoke(dropdown, "ItemSelected", setNode);
            bool selectionOk = attributeItem != null && selections.Count == 2 && selections[0].SetType == GetItemSetType(attributeItem) && selections[0].FieldName == GetItemFieldName(attributeItem) && selections[1].SetType == null && selections[1].FieldName == null;
            check($"AP-7 ItemSelected — Attribute 항목 → (Set, 필드), None → (null, null), Set 항목 → 콜백 없음 (콜백 {selections.Count}회)", selectionOk);
        }

        // ── AP-17. 어트리뷰트 팝업 검색 결과 표시·Set 묶음 ──
        private static void RunAttributeSearchChecks(Action<string, bool> check)
        {
            Type dropdownType = RequireType(AttributeDropdownTypeName);
            var selections = new List<(Type SetType, string FieldName)>();
            Action<Type, string> onSelected = (setType, fieldName) => selections.Add((setType, fieldName));
            var state = new AdvancedDropdownState();
            var dropdown = (AdvancedDropdown)Activator.CreateInstance(dropdownType, onSelected, state);
            Func<string, List<AdvancedDropdownItem>> search = PrepareSearch(dropdown, out AdvancedDropdownItem mainTree);

            List<AdvancedDropdownItem> treeItems = CollectAttributeItems(mainTree).Where(item => GetItemSetType(item) != null).ToList();
            var labelMismatches = new List<string>();
            AdvancedDropdownItem sampleResult = null;
            foreach (AdvancedDropdownItem treeItem in treeItems)
            {
                Type setType = GetItemSetType(treeItem);
                string fieldName = GetItemFieldName(treeItem);
                string expectedName = $"{treeItem.name} ({ObjectNames.NicifyVariableName(setType.Name)})";
                List<AdvancedDropdownItem> results = search(treeItem.name).Where(item => IsAttributeItem(item) && GetItemSetType(item) == setType && GetItemFieldName(item) == fieldName).ToList();
                string label = results.Count == 1 ? GetDisplayName(results[0]) : null;
                if (results.Count != 1 || label == null || label == treeItem.name || label.TrimStart() != treeItem.name || results[0].name != expectedName || results[0].id != treeItem.id)
                {
                    labelMismatches.Add($"{setType.Name}.{fieldName}: 결과 {results.Count}개, 표시 \"{label}\"");
                }

                sampleResult ??= results.Count == 1 ? results[0] : null;
            }

            check($"AP-17a Attribute 이름 검색 → 결과 표시는 들여 쓴 Attribute 이름, 검색 일치용 이름은 \"이름 (Set 이름)\", id는 트리 항목과 같음 ({treeItems.Count}개, 어긋남 [{string.Join(", ", labelMismatches)}])", treeItems.Count > 0 && labelMismatches.Count == 0);

            string[] longTreeLabels = treeItems.Where(item => GetDisplayName(item) != item.name).Select(item => GetDisplayName(item)).ToArray();
            check($"AP-17b 검색 뒤에도 트리 항목 표시는 Attribute 이름만 (다른 표시 [{string.Join(", ", longTreeLabels)}])", longTreeLabels.Length == 0);

            List<AdvancedDropdownItem> noneResults = search("None").Where(IsAttributeItem).ToList();
            bool noneOk = noneResults.Any(item => GetItemSetType(item) == null && GetDisplayName(item) == "None");
            check($"AP-17c \"None\" 검색 → None 항목은 Set 이름 없이 \"None\" ([{string.Join(", ", noneResults.Select(GetDisplayName))}])", noneOk);

            Type firstSet = treeItems.Count > 0 ? GetItemSetType(treeItems[0]) : null;
            string setSearch = firstSet != null ? ObjectNames.NicifyVariableName(firstSet.Name) : string.Empty;
            List<AdvancedDropdownItem> setNameResults = firstSet != null ? search(setSearch).Where(IsAttributeItem).ToList() : new List<AdvancedDropdownItem>();
            string[] missedFields = treeItems.Where(item => GetItemSetType(item) == firstSet)
                .Select(GetItemFieldName)
                .Where(fieldName => !setNameResults.Any(result => GetItemSetType(result) == firstSet && GetItemFieldName(result) == fieldName))
                .ToArray();
            check($"AP-17d Set 이름(\"{setSearch}\")으로 검색 → 그 Set의 Attribute가 모두 걸림 (걸린 항목 [{string.Join(", ", setNameResults.Select(GetDisplayName))}], 빠진 필드 [{string.Join(", ", missedFields)}])", firstSet != null && setNameResults.Count > 0 && missedFields.Length == 0);

            selections.Clear();
            if (sampleResult != null)
            {
                Invoke(dropdown, "ItemSelected", sampleResult);
            }

            bool selectedOk = sampleResult != null && selections.Count == 1 && selections[0].SetType == GetItemSetType(sampleResult) && selections[0].FieldName == GetItemFieldName(sampleResult);
            check($"AP-17e 검색 결과 항목 ItemSelected → (Set, 필드) ({(sampleResult != null ? GetDisplayName(sampleResult) : "결과 없음")} → 콜백 {selections.Count}회)", selectedOk);

            int resultCount = search(SeparatorLetterSearch).Count;
            string[] separatorHits = SeparatorSearches.Where(searchString => search(searchString).Any(IsSeparator)).ToArray();
            check($"AP-17f 구분선 이름(\"SEPARATOR\") 글자로 검색 → 결과에 구분선 없음 (\"{SeparatorLetterSearch}\" 결과 {resultCount}개, 구분선이 섞인 검색어 [{string.Join(", ", separatorHits)}])", resultCount > 0 && separatorHits.Length == 0);

            List<Type> setOrder = treeItems.Select(GetItemSetType).Distinct().ToList();
            string[] groupQueries = { "health", SeparatorLetterSearch, setSearch, "none" };
            string[] groupProblems = groupQueries.Select(query => (query, problem: FindGroupingProblem(search(query), query, setOrder))).Where(entry => entry.problem != null).Select(entry => $"\"{entry.query}\": {entry.problem}").ToArray();
            List<AdvancedDropdownItem> healthResults = search("health");
            check($"AP-17g 검색 결과가 Set별 묶음 — None 다음 트리 순서로, 묶음마다 맨 위에 비활성 Set 이름 줄 하나와 그 Set의 Attribute, 묶음 안에선 첫 단어로 시작하는 항목 먼저 (\"health\" → [{string.Join(", ", healthResults.Select(GetDisplayName))}], 문제 [{string.Join("; ", groupProblems)}])", healthResults.Any(IsSetHeader) && groupProblems.Length == 0);

            int healthIndex = GetSearchSelectedIndex(dropdown, state);
            List<AdvancedDropdownItem> noneSearch = search("none");
            int noneIndex = GetSearchSelectedIndex(dropdown, state);
            bool selectedIndexOk = healthIndex == 1 && healthResults.Count > 1 && IsAttributeItem(healthResults[1]) && noneIndex == 0 && noneSearch.Count > 0 && IsAttributeItem(noneSearch[0]) && GetItemSetType(noneSearch[0]) == null;
            check($"AP-17h 검색하면 첫 Attribute가 선택됨 — Set 이름 줄이 맨 위면 그 아래(\"health\" → {healthIndex}), None이 걸리면 None(\"none\" → {noneIndex})", selectedIndexOk);

            healthResults = search("health");
            int headerIndex = healthResults.FindLastIndex(IsSetHeader);
            AdvancedDropdownItem header = headerIndex >= 0 ? healthResults[headerIndex] : null;
            AdvancedDropdownItem firstInGroup = headerIndex >= 0 && headerIndex + 1 < healthResults.Count ? healthResults[headerIndex + 1] : null;
            selections.Clear();
            if (header != null)
            {
                Invoke(dropdown, "ItemSelected", header);
            }

            bool headerSelectOk = firstInGroup != null && selections.Count == 1 && selections[0].SetType == GetItemSetType(firstInGroup) && selections[0].FieldName == GetItemFieldName(firstInGroup);
            check($"AP-17i Set 이름 줄 ItemSelected → 그 묶음 첫 Attribute 선택 ({(header != null ? header.name : "줄 없음")} → {(selections.Count == 1 ? $"{selections[0].SetType?.Name}.{selections[0].FieldName}" : $"콜백 {selections.Count}회")})", headerSelectOk);
        }

        // 검색 결과 묶음 규칙(AP-17g)에 어긋난 첫 곳. 없으면 null.
        private static string FindGroupingProblem(List<AdvancedDropdownItem> results, string query, List<Type> setOrder)
        {
            string firstWord = query.ToLowerInvariant().Split(' ')[0];
            int index = 0;
            if (index < results.Count && IsAttributeItem(results[index]) && GetItemSetType(results[index]) == null)
            {
                index++;
            }

            int lastGroup = -1;
            while (index < results.Count)
            {
                AdvancedDropdownItem header = results[index];
                if (!IsSetHeader(header) || header.enabled)
                {
                    return $"{index}번 \"{GetDisplayName(header)}\"가 비활성 Set 이름 줄이 아님";
                }

                Type setType = GetItemSetType(header);
                int group = setOrder.IndexOf(setType);
                if (group <= lastGroup)
                {
                    return $"{setType.Name} 묶음 순서가 트리와 다름";
                }

                lastGroup = group;
                index++;
                var members = new List<AdvancedDropdownItem>();
                while (index < results.Count && !IsSetHeader(results[index]))
                {
                    if (!IsAttributeItem(results[index]) || GetItemSetType(results[index]) != setType)
                    {
                        return $"{setType.Name} 묶음에 다른 항목 \"{GetDisplayName(results[index])}\"";
                    }

                    members.Add(results[index]);
                    index++;
                }

                if (members.Count == 0)
                {
                    return $"{setType.Name} 줄 아래 Attribute 없음";
                }

                bool[] startsWith = members.Select(item => item.name.ToLowerInvariant().Replace(" ", string.Empty).StartsWith(firstWord, StringComparison.Ordinal)).ToArray();
                if (startsWith.SkipWhile(value => value).Any(value => value))
                {
                    return $"{setType.Name} 묶음에서 첫 단어로 시작하는 항목이 뒤에 있음";
                }
            }

            return null;
        }

        private static bool IsSetHeader(AdvancedDropdownItem item)
        {
            return item.GetType().Name == "SetHeaderItem";
        }

        // 마지막 검색 결과에서 선택된 위치. AdvancedDropdownState.GetSelectedIndex는 internal이다.
        private static int GetSearchSelectedIndex(AdvancedDropdown dropdown, AdvancedDropdownState state)
        {
            object dataSource = typeof(AdvancedDropdown).GetField("m_DataSource", Instance).GetValue(dropdown);
            var searchTree = (AdvancedDropdownItem)GetProperty(dataSource, "searchTree");
            return (int)Invoke(state, "GetSelectedIndex", searchTree);
        }

        // ── AP-8~10. 드로어 저장·Undo·표시 문자열 ──
        private static void RunDrawerChecks(Action<string, bool> check)
        {
            var effect = ScriptableObject.CreateInstance<GameplayEffectAsset>();
            try
            {
                var so = new SerializedObject(effect);
                SerializedProperty modifiers = so.FindProperty("_modifiers");
                modifiers.arraySize = 1;
                so.ApplyModifiedPropertiesWithoutUndo();
                const string attributePath = "_modifiers.Array.data[0]._attribute";
                string healthAqn = typeof(CharacterAttributeSet).AssemblyQualifiedName;

                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                InvokeStatic(typeof(GameplayAttributeDrawer), "Assign", so, attributePath, typeof(CharacterAttributeSet), "Health");
                GameplayAttribute assigned = effect.Modifiers[0].Attribute;
                bool storedOk = assigned.AttributeSetTypeName == healthAqn && assigned.FieldName == "Health";
                bool handleOk = assigned.ToAttributeHandle().Equals(CharacterAttributeSet.HealthAttribute);
                check($"AP-8a Assign(Character, Health) → 저장 (AQN, \"Health\"), 핸들 = CharacterAttributeSet.HealthAttribute (저장 {assigned})", storedOk && handleOk);

                Undo.RevertAllDownToGroup(group);
                so.Update();
                GameplayAttribute reverted = effect.Modifiers[0].Attribute;
                check($"AP-9 Assign을 Undo로 되돌리면 빈칸 (되돌린 뒤 IsEmpty {reverted.IsEmpty})", reverted.IsEmpty && string.IsNullOrEmpty(reverted.AttributeSetTypeName) && string.IsNullOrEmpty(reverted.FieldName));

                InvokeStatic(typeof(GameplayAttributeDrawer), "Assign", so, attributePath, typeof(CharacterAttributeSet), "Health");
                InvokeStatic(typeof(GameplayAttributeDrawer), "Assign", so, attributePath, null, null);
                GameplayAttribute cleared = effect.Modifiers[0].Attribute;
                check("AP-8b Assign(null, null) → 두 문자열 빈칸, IsEmpty", cleared.IsEmpty && cleared.AttributeSetTypeName == string.Empty && cleared.FieldName == string.Empty);

                string Label(string typeName, string fieldName)
                {
                    return (string)InvokeStatic(typeof(GameplayAttributeDrawer), "GetDisplayLabel", typeName, SubclassTypeUtility.Resolve(typeName), fieldName);
                }

                string a = Label(string.Empty, string.Empty);
                string b = Label(healthAqn, "Health");
                string c = Label("No.Such.Set, NoSuchAssembly", "Health");
                string d = Label(healthAqn, string.Empty);
                check($"AP-10a 빈칸 → \"None\" ({a})", a == "None");
                check($"AP-10b 정상 → \"CharacterAttributeSet.Health\" ({b})", b == "CharacterAttributeSet.Health");
                check($"AP-10c Set 해석 실패 → \"(알 수 없는 Attribute Set).Health\" ({c})", c == "(알 수 없는 Attribute Set).Health");
                check($"AP-10d 필드 빈칸 → \"CharacterAttributeSet.(Attribute 미지정)\" ({d})", d == "CharacterAttributeSet.(Attribute 미지정)");
                string e = Label(healthAqn, "Bogus");
                check($"AP-10e Set에 없는 필드 'Bogus' → \"CharacterAttributeSet.Bogus (Missing)\" ({e})", e == "CharacterAttributeSet.Bogus (Missing)");

                (string TypeName, string FieldName)[] labelInputs =
                {
                    (string.Empty, string.Empty), (healthAqn, "Health"), ("No.Such.Set, NoSuchAssembly", "Health"), (healthAqn, string.Empty), (healthAqn, "Bogus"),
                };
                string[] headerMismatches = labelInputs
                    .Select(input => (Field: Label(input.TypeName, input.FieldName), Header: (string)InvokeStatic(typeof(GameplayEffectAssetDrawer), "GetAttributeLabel", input.TypeName, input.FieldName)))
                    .Where(pair => pair.Field != pair.Header)
                    .Select(pair => $"{pair.Field} ≠ {pair.Header}")
                    .ToArray();
                check($"AP-10g GE modifier 머리줄 Attribute 표기 = 필드 칸 표기(빈칸 None 포함, 입력 {labelInputs.Length}개) (어긋남 [{string.Join(", ", headerMismatches)}])", headerMismatches.Length == 0);

                Type ScriptType(string fieldName)
                {
                    return (Type)InvokeStatic(typeof(GameplayAttributeDrawer), "GetScriptType", typeof(CharacterAttributeSet), fieldName);
                }

                Type missingScript = ScriptType("Bogus");
                Type normalScript = ScriptType("Health");
                Type emptyScript = ScriptType(string.Empty);
                check($"AP-10f 아이콘·ping 대상 — 없는 필드는 null(흐리게), 정상·필드 빈칸은 Set 타입 (없음 {missingScript?.Name ?? "null"}, 정상 {normalScript?.Name ?? "null"}, 빈칸 {emptyScript?.Name ?? "null"})", missingScript == null && normalScript == typeof(CharacterAttributeSet) && emptyScript == typeof(CharacterAttributeSet));
            }
            finally
            {
                Undo.ClearUndo(effect);
                Object.DestroyImmediate(effect);
            }
        }

        // ── AP-10h·10i. 여러 오브젝트를 함께 편집할 때 표시·저장 ──
        private static void RunMixedValueChecks(Action<string, bool> check)
        {
            const string attributePath = "_modifiers.Array.data[0]._attribute";
            GameplayEffectAsset[] effects = { CreateEffectWithAttribute(typeof(CharacterAttributeSet), "Health"), CreateEffectWithAttribute(typeof(CharacterAttributeSet), "Attack"), CreateEffectWithAttribute(typeof(CharacterAttributeSet), "Health"), CreateEffectWithAttribute(typeof(TestAttributeSet), "Health") };
            try
            {
                (string Display, Type ScriptType) GetDisplay(params Object[] targets)
                {
                    using var so = new SerializedObject(targets);
                    return ((string, Type))InvokeStatic(typeof(GameplayAttributeDrawer), "GetDisplay", so.FindProperty(attributePath));
                }

                (string Display, Type ScriptType) fieldDiffers = GetDisplay(effects[0], effects[1]);
                (string Display, Type ScriptType) setDiffers = GetDisplay(effects[0], effects[3]);
                (string Display, Type ScriptType) same = GetDisplay(effects[0], effects[2]);
                (string Display, Type ScriptType) single = GetDisplay(effects[1]);
                bool mixedOk = fieldDiffers.Display == "—" && fieldDiffers.ScriptType == null && setDiffers.Display == "—" && setDiffers.ScriptType == null;
                bool sameOk = same.Display == "CharacterAttributeSet.Health" && same.ScriptType == typeof(CharacterAttributeSet) && single.Display == "CharacterAttributeSet.Attack" && single.ScriptType == typeof(CharacterAttributeSet);
                check($"AP-10h 여러 오브젝트 — 필드·Set이 다르면 \"—\"(아이콘 없음), 같으면·하나면 평소 표기 (필드 다름 {fieldDiffers.Display}/{fieldDiffers.ScriptType?.Name ?? "null"}, Set 다름 {setDiffers.Display}/{setDiffers.ScriptType?.Name ?? "null"}, 같음 {same.Display}, 하나 {single.Display})", mixedOk && sameOk);

                using (var so = new SerializedObject(new Object[] { effects[0], effects[1], effects[3] }))
                {
                    InvokeStatic(typeof(GameplayAttributeDrawer), "Assign", so, attributePath, typeof(CharacterAttributeSet), "Speed");
                }

                GameplayAttribute[] targets = { effects[0].Modifiers[0].Attribute, effects[1].Modifiers[0].Attribute, effects[3].Modifiers[0].Attribute };
                GameplayAttribute outside = effects[2].Modifiers[0].Attribute;
                bool writtenOk = targets.All(attribute => attribute.ToAttributeHandle().Equals(CharacterAttributeSet.SpeedAttribute));
                bool untouched = outside.ToAttributeHandle().Equals(CharacterAttributeSet.HealthAttribute);
                check($"AP-10i 여러 오브젝트에 Assign(Character, Speed) → 대상 모두에 저장, 대상 아닌 것은 그대로 ([{string.Join(", ", targets.Select(attribute => attribute.FieldName))}], 대상 밖 {outside.FieldName})", writtenOk && untouched);
            }
            finally
            {
                foreach (GameplayEffectAsset effect in effects)
                {
                    Undo.ClearUndo(effect);
                    Object.DestroyImmediate(effect);
                }
            }
        }

        private static GameplayEffectAsset CreateEffectWithAttribute(Type setType, string fieldName)
        {
            var effect = ScriptableObject.CreateInstance<GameplayEffectAsset>();
            var so = new SerializedObject(effect);
            so.FindProperty("_modifiers").arraySize = 1;
            so.FindProperty("_modifiers.Array.data[0]._attribute._attributeSetTypeName").stringValue = setType.AssemblyQualifiedName;
            so.FindProperty("_modifiers.Array.data[0]._attribute._fieldName").stringValue = fieldName;
            so.ApplyModifiedPropertiesWithoutUndo();
            return effect;
        }

        // ── AP-13. 서브클래스 팝업 트리 — 변경 전 알고리즘과 같은지 ──
        private static void RunSubclassDropdownChecks(Action<string, bool> check)
        {
            Type dropdownType = RequireType(SubclassDropdownTypeName);
            Type[] baseTypes = { typeof(GameplayAbility), typeof(GameplayEffectComponent), typeof(GameplayEffectExecution), typeof(GameplayModMagnitudeCalculation) };
            foreach (Type baseType in baseTypes)
            {
                IReadOnlyList<Type> types = EditorTypeUtility.GetConcreteSubclasses(baseType);
                Action<Type> onSelected = _ => { };
                var dropdown = (AdvancedDropdown)Activator.CreateInstance(dropdownType, baseType.Name, types, false, onSelected, null, null, new AdvancedDropdownState());
                var root = (AdvancedDropdownItem)Invoke(dropdown, "BuildRoot");
                List<string> actual = CollectPaths(root, string.Empty);
                List<string> expected = BuildLegacySubclassPaths(types);
                check($"AP-13 {baseType.Name} 팝업 트리 = 변경 전 알고리즘 (후보 {types.Count}, 경로 {actual.Count}/{expected.Count})", types.Count > 0 && actual.SequenceEqual(expected));
            }
        }

        // ── AP-18. 서브클래스 팝업 검색 — 구분선 없음, 항목은 그대로 걸림 ──
        private static void RunSubclassSearchChecks(Action<string, bool> check)
        {
            Type dropdownType = RequireType(SubclassDropdownTypeName);
            IReadOnlyList<Type> types = EditorTypeUtility.GetConcreteSubclasses(typeof(GameplayEffectComponent));
            Action<Type> onSelected = _ => { };
            Action onNewScript = () => { };
            var dropdown = (AdvancedDropdown)Activator.CreateInstance(dropdownType, "Gameplay Effect Component", types, true, onSelected, onNewScript, null, new AdvancedDropdownState());
            Func<string, List<AdvancedDropdownItem>> search = PrepareSearch(dropdown, out AdvancedDropdownItem mainTree);

            int separatorCount = mainTree.children.Count(IsSeparator);
            int resultCount = search(SeparatorLetterSearch).Count;
            string[] separatorHits = SeparatorSearches.Where(searchString => search(searchString).Any(IsSeparator)).ToArray();
            check($"AP-18a 구분선 {separatorCount}개(None 아래·New Script 위)인 팝업을 구분선 이름 글자로 검색 → 결과에 구분선 없음 (\"{SeparatorLetterSearch}\" 결과 {resultCount}개, 구분선이 섞인 검색어 [{string.Join(", ", separatorHits)}])", separatorCount == 2 && resultCount > 0 && separatorHits.Length == 0);

            string typeName = types.Count > 0 ? ObjectNames.NicifyVariableName(types[0].Name) : null;
            bool typeFound = typeName != null && search(typeName).Any(item => item.name == typeName && GetField(item, "Type") as Type == types[0]);
            bool noneFound = search("None").Any(item => item.name == "None");
            bool newScriptFound = search("New Script").Any(item => item.name == "New Script...");
            check($"AP-18b 검색으로 타입 항목({typeName})·None·New Script... 가 걸림 (타입 {typeFound}, None {noneFound}, New Script {newScriptFound})", typeFound && noneFound && newScriptFound);
        }

        // ── AP-14~16. SerializeReference 교체·None ──
        private static void RunSerializeReferenceChecks(Action<string, bool> check)
        {
            Type abilityType = EditorTypeUtility.GetConcreteSubclasses(typeof(GameplayAbility)).FirstOrDefault();
            Type componentType = EditorTypeUtility.GetConcreteSubclasses(typeof(GameplayEffectComponent)).FirstOrDefault();
            var ability = ScriptableObject.CreateInstance<GameplayAbilityAsset>();
            var effect = ScriptableObject.CreateInstance<GameplayEffectAsset>();
            try
            {
                var abilitySo = new SerializedObject(ability);
                void Replace(SerializedObject so, string path, Type type)
                {
                    InvokeStatic(typeof(SerializeReferenceSelectorDrawer), "ReplaceManagedReference", so, path, type);
                }

                Replace(abilitySo, "_abilityTemplate", abilityType);
                GameplayAbility first = ability.AbilityTemplate;
                Replace(abilitySo, "_abilityTemplate", abilityType);
                GameplayAbility same = ability.AbilityTemplate;
                Replace(abilitySo, "_abilityTemplate", null);
                GameplayAbility afterNone = ability.AbilityTemplate;
                Replace(abilitySo, "_abilityTemplate", abilityType);
                GameplayAbility again = ability.AbilityTemplate;
                check($"AP-14a GA Template — 타입 지정 → 새 인스턴스({abilityType?.Name}), 같은 타입 다시 → 같은 객체, None → null, 다시 지정 → 새 인스턴스", abilityType != null && first != null && first.GetType() == abilityType && ReferenceEquals(first, same) && afterNone == null && again != null && !ReferenceEquals(again, first));

                var effectSo = new SerializedObject(effect);
                effectSo.FindProperty("_gameplayEffectComponents").arraySize = 1;
                effectSo.ApplyModifiedPropertiesWithoutUndo();
                const string elementPath = "_gameplayEffectComponents.Array.data[0]";
                Replace(effectSo, elementPath, componentType);
                effectSo.Update();
                bool filled = effectSo.FindProperty(elementPath).managedReferenceValue?.GetType() == componentType;
                Replace(effectSo, elementPath, null);
                effectSo.Update();
                SerializedProperty element = effectSo.FindProperty(elementPath);
                bool cleared = element.managedReferenceValue == null && effectSo.FindProperty("_gameplayEffectComponents").arraySize == 1;
                check($"AP-14b GE Components 칸 — 타입 지정({componentType?.Name}) → 인스턴스, None → null(칸은 남음)", componentType != null && filled && cleared);

                Exception thrown = null;
                try
                {
                    effect.OnGameplayEffectChanged();
                }
                catch (Exception e)
                {
                    thrown = e;
                }

                check($"AP-15 null Component 칸이 있는 GE에 OnGameplayEffectChanged → 예외 없음 ({thrown?.GetType().Name ?? "없음"})", thrown == null);
            }
            finally
            {
                Undo.ClearUndo(ability);
                Undo.ClearUndo(effect);
                Object.DestroyImmediate(ability);
                Object.DestroyImmediate(effect);
            }

            Type dropdownType = RequireType(SubclassDropdownTypeName);
            Action<Type> onSelected = _ => { };
            IReadOnlyList<Type> candidates = EditorTypeUtility.GetConcreteSubclasses(typeof(GameplayEffectComponent));
            var withTypes = (AdvancedDropdown)Activator.CreateInstance(dropdownType, "Gameplay Effect Component", candidates, true, onSelected, null, null, new AdvancedDropdownState());
            List<AdvancedDropdownItem> top = ((AdvancedDropdownItem)Invoke(withTypes, "BuildRoot")).children.ToList();
            bool noneFirst = top.Count > 2 && top[0].name == "None" && GetField(top[0], "Type") == null && IsSeparator(top[1]);
            check($"AP-16a includeNone → 첫 항목 None(타입 null) + 구분선, 뒤에 후보 (루트 {top.Count}개)", noneFirst);

            var empty = (AdvancedDropdown)Activator.CreateInstance(dropdownType, "Gameplay Effect Component", Array.Empty<Type>(), true, onSelected, null, null, new AdvancedDropdownState());
            List<AdvancedDropdownItem> emptyTop = ((AdvancedDropdownItem)Invoke(empty, "BuildRoot")).children.ToList();
            bool onlyNone = emptyTop.Count == 2 && emptyTop[0].name == "None" && IsSeparator(emptyTop[1]);
            check($"AP-16b 후보 0개 + includeNone, 안내 문구 null → None과 구분선만 ({string.Join(", ", emptyTop.Select(item => IsSeparator(item) ? "—" : item.name))})", onlyNone);
        }

        // 변경 전(6dd124c 이전) SubclassAdvancedDropdown.BuildRoot의 경로 규칙: 세그먼트 = SubclassMenu 폴더(없으면 Default) + Nicify 이름, 경로 서수순으로 넣고 폴더는 처음 나올 때 만든다.
        private static List<string> BuildLegacySubclassPaths(IReadOnlyList<Type> types)
        {
            var root = new AdvancedDropdownItem("root");
            var folders = new Dictionary<string, AdvancedDropdownItem>();
            IEnumerable<string[]> entries = types
                .Select(type => GetMenuFolders(type).Append(ObjectNames.NicifyVariableName(type.Name)).ToArray())
                .OrderBy(segments => string.Join("/", segments), StringComparer.Ordinal);
            foreach (string[] segments in entries)
            {
                AdvancedDropdownItem parent = root;
                string folderPath = string.Empty;
                for (int i = 0; i < segments.Length - 1; i++)
                {
                    folderPath = folderPath + "/" + segments[i];
                    if (!folders.TryGetValue(folderPath, out AdvancedDropdownItem folder))
                    {
                        folder = new AdvancedDropdownItem(segments[i]);
                        parent.AddChild(folder);
                        folders.Add(folderPath, folder);
                    }

                    parent = folder;
                }

                parent.AddChild(new AdvancedDropdownItem(segments[^1]));
            }

            return CollectPaths(root, string.Empty);
        }

        private static List<string> CollectPaths(AdvancedDropdownItem item, string prefix)
        {
            var paths = new List<string>();
            foreach (AdvancedDropdownItem child in item.children)
            {
                if (IsSeparator(child))
                {
                    continue;
                }

                string path = prefix + "/" + child.name;
                paths.Add(path);
                paths.AddRange(CollectPaths(child, path));
            }

            return paths;
        }

        private static IEnumerable<AdvancedDropdownItem> CollectAttributeItems(AdvancedDropdownItem item)
        {
            foreach (AdvancedDropdownItem child in item.children)
            {
                if (IsAttributeItem(child))
                {
                    yield return child;
                }

                foreach (AdvancedDropdownItem nested in CollectAttributeItems(child))
                {
                    yield return nested;
                }
            }
        }

        private static AdvancedDropdownItem FindByName(AdvancedDropdownItem item, string name)
        {
            foreach (AdvancedDropdownItem child in item.children)
            {
                if (child.name == name && !IsAttributeItem(child))
                {
                    return child;
                }

                AdvancedDropdownItem found = FindByName(child, name);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static bool IsExpectedSelectableSet(Type type)
        {
            return IsSelectableShape(type) && !type.Assembly.GetName().Name.StartsWith(TestAssemblyPrefix, StringComparison.Ordinal) && AttributeSet.GetAttributesFromSetClass(type).Length > 0;
        }

        private static bool IsSelectableShape(Type type)
        {
            return type.IsVisible && !type.IsInterface && !type.IsGenericType && !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null;
        }

        private static string GetExpectedFolderPath(Type type)
        {
            return string.Join("/", GetMenuFolders(type));
        }

        private static string[] GetMenuFolders(Type type)
        {
            var menu = (SubclassMenuAttribute)Attribute.GetCustomAttribute(type, typeof(SubclassMenuAttribute), false);
            return menu != null ? (menu.Path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries) : new[] { DefaultFolder };
        }

        // 창은 열지 않고 AdvancedDropdown.Show가 창 전에 하는 준비(CallbackDataSource 생성 → ReloadData)를 따라 한 뒤, 창이 검색어 입력 때 부르는 RebuildSearch로 검색한다.
        private static Func<string, List<AdvancedDropdownItem>> PrepareSearch(AdvancedDropdown dropdown, out AdvancedDropdownItem mainTree)
        {
            Type dataSourceType = typeof(AdvancedDropdown).Assembly.GetType(CallbackDataSourceTypeName, true);
            var buildRoot = (Func<AdvancedDropdownItem>)Delegate.CreateDelegate(typeof(Func<AdvancedDropdownItem>), dropdown, dropdown.GetType().GetMethod("BuildRoot", Instance));
            object dataSource = Activator.CreateInstance(dataSourceType, Instance, null, new object[] { buildRoot }, null);
            typeof(AdvancedDropdown).GetField("m_DataSource", Instance).SetValue(dropdown, dataSource);
            Invoke(dataSource, "ReloadData");
            var tree = (AdvancedDropdownItem)GetProperty(dataSource, "mainTree");
            mainTree = tree;

            return searchString =>
            {
                Invoke(dataSource, "RebuildSearch", searchString, tree);
                var searchTree = (AdvancedDropdownItem)GetProperty(dataSource, "searchTree");
                return searchTree.children.ToList();
            };
        }

        // AdvancedDropdownItem.IsSeparator는 internal이다
        private static bool IsSeparator(AdvancedDropdownItem item)
        {
            return (bool)Invoke(item, "IsSeparator");
        }

        private static bool IsAttributeItem(AdvancedDropdownItem item)
        {
            return item.GetType().Name == "AttributeItem";
        }

        private static Type GetItemSetType(AdvancedDropdownItem item)
        {
            return (Type)GetField(item, "SetType");
        }

        private static string GetItemFieldName(AdvancedDropdownItem item)
        {
            return (string)GetField(item, "FieldName");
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

        private static object GetProperty(object target, string name)
        {
            PropertyInfo property = target.GetType().GetProperty(name, Instance);
            if (property == null)
            {
                throw new InvalidOperationException($"프로퍼티 '{name}'을 {target.GetType().Name}에서 찾지 못함.");
            }

            return property.GetValue(target);
        }

        // AdvancedDropdownItem.displayName(화면에 그리는 글)은 internal이다
        private static string GetDisplayName(AdvancedDropdownItem item)
        {
            return (string)typeof(AdvancedDropdownItem).GetProperty("displayName", Instance).GetValue(item);
        }

        private static Type RequireType(string typeName)
        {
            Type type = Type.GetType(typeName);
            if (type == null)
            {
                throw new InvalidOperationException($"타입 '{typeName}'을 찾지 못함.");
            }

            return type;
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

        private static object InvokeStatic(Type type, string name, params object[] args)
        {
            MethodInfo method = type.GetMethod(name, Static);
            if (method == null)
            {
                throw new InvalidOperationException($"메서드 '{name}'을 {type.Name}에서 찾지 못함.");
            }

            return method.Invoke(null, args);
        }
    }
}
