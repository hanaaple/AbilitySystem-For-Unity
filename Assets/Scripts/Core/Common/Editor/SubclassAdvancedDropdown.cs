using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Core.Common.Editor
{
    /// <summary>타입 목록을 검색 가능한 네이티브 팝업(Add Component 창과 동일한 AdvancedDropdown)으로 고른다. 후보 타입·None 포함·"New Script..." 노출은 호출부가 정하고(필드 셀렉터·다형 리스트 add 공용), 선택은 onSelected·"New Script..."는 onNewScript 콜백으로 넘긴다.</summary>
    internal sealed class SubclassAdvancedDropdown : AdvancedDropdown
    {
        // 팝업 내용이 꽉 차는 기준 크기. 드로어가 정렬 폭 기준으로도 참조한다.
        public const float MinWidth = 260f;
        public const float MinHeight = 320f;

        // SubclassMenuAttribute를 안 붙인 타입이 들어가는 폴더. 이름을 바꾸면 SubclassMenuAttribute 설명도 맞춘다.
        private const string DefaultFolder = "Default";

        // 검색 후보를 고를 공개 API가 없어 Unity 내부 검색 후보 목록을 미리 채운다(SetSearchableItems).
        // Unity 쪽 이름이 바뀌면 Unity 기본 검색으로 돌아간다 — AttributePickerSelfCheck AP-17·AP-18이 잡는다.
        private static readonly FieldInfo DataSourceField = typeof(AdvancedDropdown).GetField("m_DataSource", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo SearchableElementsField = DataSourceField?.FieldType.GetField("m_SearchableElements", BindingFlags.Instance | BindingFlags.NonPublic);

        // 검색 결과의 일치 판정·순서와 선택 위치도 공개 API가 없어 Unity 내부를 쓴다(SetSearchOrder·SelectSearchResult). 이름이 바뀌면 Unity 기본 검색으로 돌아간다 — AP-17이 잡는다.
        private static readonly FieldInfo SearchMatchItemField = DataSourceField?.FieldType.GetField("searchMatchItem", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo SearchMatchItemComparerField = DataSourceField?.FieldType.GetField("searchMatchItemComparer", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo SearchHeaderField = DataSourceField?.FieldType.GetField("kSearchHeader", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly MethodInfo SetSelectedIndexMethod = typeof(AdvancedDropdownState).GetMethod("SetSelectedIndex", BindingFlags.Instance | BindingFlags.NonPublic);

        // AddSeparator가 넣는 Unity 공유 구분선 항목.
        private static readonly AdvancedDropdownItem SeparatorItem = CreateSeparatorItem();

        private readonly string _title;
        private readonly IReadOnlyList<Type> _types;
        private readonly bool _includeNone;
        private readonly Action<Type> _onSelected;

        // "New Script..." 선택 시 콜백. null이면 항목을 아예 넣지 않는다(호출부별 opt-in).
        private readonly Action _onNewScript;

        // 후보가 하나도 없을 때 보여줄 비활성 안내(무반응처럼 보이지 않게). null이면 표시 안 함.
        private readonly string _emptyMessage;

        public SubclassAdvancedDropdown(string title, IReadOnlyList<Type> types, bool includeNone, Action<Type> onSelected, Action onNewScript, string emptyMessage, AdvancedDropdownState state) : base(state)
        {
            _title = title;
            _types = types;
            _includeNone = includeNone;
            _onSelected = onSelected;
            _onNewScript = onNewScript;
            _emptyMessage = emptyMessage;
            minimumSize = new Vector2(MinWidth, MinHeight);
        }

        // 선택 결과(타입)를 항목에 직접 담는다. Type == null 이면 None(선택 해제).
        private sealed class TypeItem : AdvancedDropdownItem
        {
            public readonly Type Type;

            public TypeItem(string name, Type type) : base(name)
            {
                Type = type;
            }
        }

        // "New Script..." 전용 마커 항목. 타입 선택이 아니라 새 스크립트 생성 흐름으로 분기시킨다.
        private sealed class NewScriptItem : AdvancedDropdownItem
        {
            public NewScriptItem(string name) : base(name)
            {
            }
        }

        // Unity 내부 delegate(SearchMatchItemHandler)에 묶을 메서드. 앞부분 일치 구분을 두지 않아 결과 순서는 comparer만 정한다.
        private sealed class SearchMatchBridge
        {
            private readonly Func<AdvancedDropdownItem, string[], bool> _match;

            public SearchMatchBridge(Func<AdvancedDropdownItem, string[], bool> match)
            {
                _match = match;
            }

            public bool Match(in AdvancedDropdownItem item, in string[] words, out bool didMatchStart)
            {
                didMatchStart = false;
                return _match(item, words);
            }
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            var root = new AdvancedDropdownItem(_title);

            if (_includeNone)
            {
                root.AddChild(new TypeItem("None", null));
                root.AddSeparator();
            }

            var folders = new Dictionary<string, AdvancedDropdownItem>();
            foreach (Type type in OrderByMenuPath(_types))
            {
                AdvancedDropdownItem parent = GetOrAddMenuFolder(root, type, folders);
                parent.AddChild(new TypeItem(GetMenuItemName(type), type));
            }

            if (_onNewScript != null)
            {
                root.AddSeparator();
                root.AddChild(new NewScriptItem("New Script..."));
            }

            // 고를 수 있는 항목(None·타입·New Script)이 하나도 없으면 안내를 비활성으로 보여준다.
            if (!_includeNone && _types.Count == 0 && _onNewScript == null && !string.IsNullOrEmpty(_emptyMessage))
            {
                root.AddChild(new AdvancedDropdownItem(_emptyMessage) { enabled = false });
            }

            SetSearchableItems(this, root, null);
            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item is NewScriptItem)
            {
                _onNewScript();
                return;
            }

            if (item is TypeItem typeItem)
            {
                _onSelected(typeItem.Type);
            }
        }

        /// <summary>팝업은 추가한 순서대로 보이므로 메뉴 경로(폴더 + 항목 이름)순으로 정렬해 폴더·항목이 이름순으로 놓이게 한다.</summary>
        public static IEnumerable<Type> OrderByMenuPath(IEnumerable<Type> types)
        {
            return types.OrderBy(type => string.Join("/", GetMenuFolders(type).Append(GetMenuItemName(type))), StringComparer.Ordinal);
        }

        /// <summary><paramref name="type"/>의 <see cref="SubclassMenuAttribute"/> 폴더를 루트부터 따라 내려가(없는 폴더는 만들어) 마지막 폴더를 돌려준다. <paramref name="folders"/>는 한 팝업 안에서 같은 경로 폴더를 한 번만 만들도록 공유하는 캐시(키 = 루트부터 그 폴더까지의 경로).</summary>
        public static AdvancedDropdownItem GetOrAddMenuFolder(AdvancedDropdownItem root, Type type, Dictionary<string, AdvancedDropdownItem> folders)
        {
            AdvancedDropdownItem parent = root;
            string folderPath = string.Empty;
            foreach (string segment in GetMenuFolders(type))
            {
                folderPath = folderPath + "/" + segment;
                if (!folders.TryGetValue(folderPath, out AdvancedDropdownItem folder))
                {
                    folder = new AdvancedDropdownItem(segment);
                    parent.AddChild(folder);
                    folders.Add(folderPath, folder);
                }

                parent = folder;
            }

            return parent;
        }

        public static string GetMenuItemName(Type type)
        {
            return ObjectNames.NicifyVariableName(type.Name);
        }

        /// <summary><paramref name="dropdown"/>의 검색 후보를 Unity 기본처럼 자식 없는 항목으로 채우되 구분선은 뺀다(Unity 기본은 구분선도 후보에 넣어 검색어가 "SEPARATOR"에 걸리면 결과에 선이 섞인다). <paramref name="toSearchItem"/>이 있으면 후보마다 검색 결과에 그릴 항목으로 바꾸고, <paramref name="extraItems"/>는 트리에 없이 검색 후보 끝에 더한다. BuildRoot에서 만든 루트로 부른다.</summary>
        public static void SetSearchableItems(AdvancedDropdown dropdown, AdvancedDropdownItem root, Func<AdvancedDropdownItem, AdvancedDropdownItem> toSearchItem, IEnumerable<AdvancedDropdownItem> extraItems = null)
        {
            object dataSource = DataSourceField?.GetValue(dropdown);
            if (dataSource == null || SearchableElementsField == null)
            {
                return;
            }

            var searchableItems = new List<AdvancedDropdownItem>();
            CollectSearchableItems(root, toSearchItem, searchableItems);
            if (extraItems != null)
            {
                searchableItems.AddRange(extraItems);
            }

            SearchableElementsField.SetValue(dataSource, searchableItems);
        }

        /// <summary>검색 일치 판정과 결과 순서를 호출측이 정한다. <paramref name="match"/>는 검색 후보 순서대로 불리고(검색어는 Unity가 소문자로 바꿔 공백으로 나눈 단어), 일치한 항목은 <paramref name="comparer"/> 순서로만 놓인다. BuildRoot에서 부른다.</summary>
        public static void SetSearchOrder(AdvancedDropdown dropdown, Func<AdvancedDropdownItem, string[], bool> match, IComparer<AdvancedDropdownItem> comparer)
        {
            object dataSource = DataSourceField?.GetValue(dropdown);
            if (dataSource == null || SearchMatchItemField == null || SearchMatchItemComparerField == null)
            {
                return;
            }

            var bridge = new SearchMatchBridge(match);
            SearchMatchItemField.SetValue(dataSource, Delegate.CreateDelegate(SearchMatchItemField.FieldType, bridge, nameof(SearchMatchBridge.Match)));
            SearchMatchItemComparerField.SetValue(dataSource, comparer);
        }

        /// <summary>검색 결과에서 <paramref name="index"/>번째 항목을 선택해 둔다. Unity는 선택이 없을 때만 첫 항목을 고르므로, 검색 일치 판정 중에 불러 이번 검색 결과에 적용한다.</summary>
        public static void SelectSearchResult(AdvancedDropdownState state, int index)
        {
            if (SearchHeaderField?.GetValue(null) is not string searchHeader || SetSelectedIndexMethod == null)
            {
                return;
            }

            SetSelectedIndexMethod.Invoke(state, new object[] { new AdvancedDropdownItem(searchHeader), index });
        }

        private static void CollectSearchableItems(AdvancedDropdownItem item, Func<AdvancedDropdownItem, AdvancedDropdownItem> toSearchItem, List<AdvancedDropdownItem> searchableItems)
        {
            if (ReferenceEquals(item, SeparatorItem))
            {
                return;
            }

            if (!item.children.Any())
            {
                searchableItems.Add(toSearchItem != null ? toSearchItem(item) : item);
                return;
            }

            foreach (AdvancedDropdownItem child in item.children)
            {
                CollectSearchableItems(child, toSearchItem, searchableItems);
            }
        }

        private static AdvancedDropdownItem CreateSeparatorItem()
        {
            var probe = new AdvancedDropdownItem(string.Empty);
            probe.AddSeparator();
            return probe.children.First();
        }

        private static string[] GetMenuFolders(Type type)
        {
            var menu = (SubclassMenuAttribute)Attribute.GetCustomAttribute(type, typeof(SubclassMenuAttribute), false);
            return menu != null ? (menu.Path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries) : new[] { DefaultFolder };
        }
    }
}
