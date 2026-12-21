using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor.IMGUI.Controls;

namespace Core.Common.Editor
{
    /// <summary>AdvancedDropdown 검색 동작(검색 후보·일치 판정·결과 순서·선택 위치)을 바꾼다. 공개 API가 없어 Unity 내부를 리플렉션으로 쓰고, Unity 쪽 이름이 바뀌면 아무것도 하지 않아 Unity 기본 검색으로 돌아간다 — AttributePickerSelfCheck AP-17·AP-18이 잡는다.</summary>
    internal static class AdvancedDropdownSearch
    {
        private static readonly FieldInfo DataSourceField = typeof(AdvancedDropdown).GetField("m_DataSource", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo SearchableElementsField = DataSourceField?.FieldType.GetField("m_SearchableElements", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo SearchMatchItemField = DataSourceField?.FieldType.GetField("searchMatchItem", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo SearchMatchItemComparerField = DataSourceField?.FieldType.GetField("searchMatchItemComparer", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo SearchHeaderField = DataSourceField?.FieldType.GetField("kSearchHeader", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly MethodInfo SetSelectedIndexMethod = typeof(AdvancedDropdownState).GetMethod("SetSelectedIndex", BindingFlags.Instance | BindingFlags.NonPublic);

        // AddSeparator가 넣는 Unity 공유 구분선 항목.
        private static readonly AdvancedDropdownItem SeparatorItem = CreateSeparatorItem();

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
    }
}
