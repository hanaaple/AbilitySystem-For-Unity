using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Core.Common.Editor;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Core.AbilitySystem.Attribute.Editor
{
    /// <summary>
    /// 어트리뷰트를 폴더 → AttributeSet → Attribute 트리의 검색 팝업으로 고른다. 후보 Set(테스트 어셈블리 제외)과 폴더(Set 클래스의 <see cref="Core.Common.SubclassMenuAttribute"/> 경로, 없으면 Default)는 타입 선택 팝업과 같은 규칙이다.
    /// 선택은 (Set 타입, 필드명)으로 넘기고, None이면 (null, null)이다. 검색 결과는 Set별로 묶고 묶음마다 맨 위에 Set 이름 줄을 둔다.
    /// </summary>
    internal sealed class GameplayAttributeAdvancedDropdown : AdvancedDropdown
    {
        private const string Title = "Attribute";

        // 테스트 어셈블리(asmdef 이름 "Test.…")의 Set은 셀프체크용 샘플이라 고를 대상에서 뺀다.
        private const string TestAssemblyPrefix = "Test.";

        // 검색 결과에서 Attribute 줄을 Set 이름 줄 아래로 들여 보이게 하는 앞 공백.
        private const string SearchItemIndent = "    ";

        private readonly Action<Type, string> _onSelected;
        private readonly AdvancedDropdownState _state;
        private readonly IComparer<AdvancedDropdownItem> _searchResultComparer;

        // 검색 결과 묶음 순서(트리의 Set 순서)와 Set별 검색 후보. BuildRoot마다 다시 채운다.
        private readonly Dictionary<Type, int> _setOrder = new();
        private readonly Dictionary<Type, List<AttributeItem>> _searchItemsBySet = new();

        // 이번 검색에서 걸린 항목과 그중 첫 단어로 시작하는 항목.
        private readonly HashSet<AdvancedDropdownItem> _matchedItems = new();
        private readonly HashSet<AdvancedDropdownItem> _startMatchedItems = new();

        public GameplayAttributeAdvancedDropdown(Action<Type, string> onSelected, AdvancedDropdownState state) : base(state)
        {
            _onSelected = onSelected;
            _state = state;
            _searchResultComparer = Comparer<AdvancedDropdownItem>.Create(CompareSearchResults);
            minimumSize = new Vector2(SubclassAdvancedDropdown.MinWidth, SubclassAdvancedDropdown.MinHeight);
        }

        // 선택 결과(Set, 필드)를 항목에 직접 담는다. SetType == null 이면 None(선택 해제).
        private sealed class AttributeItem : AdvancedDropdownItem
        {
            public readonly Type SetType;
            public readonly string FieldName;

            public AttributeItem(string name, Type setType, string fieldName) : base(name)
            {
                SetType = setType;
                FieldName = fieldName;
            }
        }

        // 검색 결과에서 Set 묶음 맨 위에 놓는 Set 이름 줄. Unity는 비활성 항목도 선택하므로, 고르면 그 묶음의 첫 Attribute를 고른 것으로 한다.
        private sealed class SetHeaderItem : AdvancedDropdownItem
        {
            public readonly Type SetType;

            public SetHeaderItem(string name, Type setType) : base(name)
            {
                SetType = setType;
                enabled = false;
            }
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            var root = new AdvancedDropdownItem(Title);
            _setOrder.Clear();
            _searchItemsBySet.Clear();

            root.AddChild(new AttributeItem("None", null, null));
            root.AddSeparator();

            var folders = new Dictionary<string, AdvancedDropdownItem>();
            foreach (Type setType in SubclassAdvancedDropdown.OrderByMenuPath(GetSelectableSetTypes()))
            {
                FieldInfo[] fields = AttributeSet.GetAttributeDataFields(setType);
                if (fields.Length == 0)
                {
                    continue;
                }

                _setOrder[setType] = _setOrder.Count;
                AdvancedDropdownItem folder = SubclassAdvancedDropdown.GetOrAddMenuFolder(root, setType, folders);
                var setItem = new AdvancedDropdownItem(SubclassAdvancedDropdown.GetMenuItemName(setType));
                folder.AddChild(setItem);

                foreach (FieldInfo field in fields)
                {
                    setItem.AddChild(new AttributeItem(ObjectNames.NicifyVariableName(field.Name), setType, field.Name));
                }
            }

            IEnumerable<AdvancedDropdownItem> setHeaders = _setOrder.Keys.Select(setType => new SetHeaderItem(SubclassAdvancedDropdown.GetMenuItemName(setType), setType));
            SubclassAdvancedDropdown.SetSearchableItems(this, root, CreateSearchItem, setHeaders.ToList());
            SubclassAdvancedDropdown.SetSearchOrder(this, MatchSearchItem, _searchResultComparer);
            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item is SetHeaderItem header)
            {
                item = GetFirstMatchedItem(header.SetType);
            }

            if (item is AttributeItem attributeItem)
            {
                _onSelected(attributeItem.SetType, attributeItem.FieldName);
            }
        }

        // 트리와 검색 결과가 같은 항목 객체를 그려 표시를 따로 줄 공개 API가 없어, 검색 결과에는 복제를 쓴다. 표시는 들여 쓴 Attribute 이름(위의 Set 이름 줄이 Set을 보인다)이고,
        // 검색에 맞추는 이름은 "이름 (Set 이름)"이라 Set 이름으로도 걸린다. id는 트리 항목 것을 이어받아 Unity가 같은 항목으로 선택을 기억한다.
        private AdvancedDropdownItem CreateSearchItem(AdvancedDropdownItem item)
        {
            if (item is not AttributeItem { SetType: not null } attributeItem)
            {
                return item;
            }

            var searchItem = new AttributeItem(SearchItemIndent + attributeItem.name, attributeItem.SetType, attributeItem.FieldName);
            searchItem.name = $"{attributeItem.name} ({SubclassAdvancedDropdown.GetMenuItemName(attributeItem.SetType)})";
            searchItem.id = attributeItem.id;

            if (!_searchItemsBySet.TryGetValue(attributeItem.SetType, out List<AttributeItem> setItems))
            {
                setItems = new List<AttributeItem>();
                _searchItemsBySet.Add(attributeItem.SetType, setItems);
            }

            setItems.Add(searchItem);
            return searchItem;
        }

        // Unity 기본 일치(공백 뺀 소문자 이름에 단어가 모두 들어 있음)와 같다. Set 이름 줄은 검색 후보 끝에 있어, 그 Set의 Attribute가 하나라도 걸렸을 때만 낸다.
        private bool MatchSearchItem(AdvancedDropdownItem item, string[] words)
        {
            if (item is SetHeaderItem header)
            {
                return _searchItemsBySet.TryGetValue(header.SetType, out List<AttributeItem> setItems) && setItems.Any(_matchedItems.Contains);
            }

            string name = item.name.ToLowerInvariant().Replace(" ", string.Empty);
            bool matched = words.All(word => name.Contains(word, StringComparison.Ordinal));

            // None은 검색 후보 맨 앞이라 검색마다 처음 불린다. 걸리면 결과 맨 위가 None, 아니면 Set 이름 줄이라 그 아래 첫 Attribute를 골라 둔다.
            if (item is AttributeItem { SetType: null })
            {
                _matchedItems.Clear();
                _startMatchedItems.Clear();
                SubclassAdvancedDropdown.SelectSearchResult(_state, matched ? 0 : 1);
            }

            if (matched)
            {
                _matchedItems.Add(item);
                if (words.Length > 0 && name.StartsWith(words[0], StringComparison.Ordinal))
                {
                    _startMatchedItems.Add(item);
                }
            }

            return matched;
        }

        // None → Set 묶음(트리 순서) → 묶음 안에선 Set 이름 줄, 첫 단어로 시작하는 항목, 이름 순.
        private int CompareSearchResults(AdvancedDropdownItem x, AdvancedDropdownItem y)
        {
            int byGroup = GetSearchGroup(x).CompareTo(GetSearchGroup(y));
            if (byGroup != 0)
            {
                return byGroup;
            }

            int byHeader = (y is SetHeaderItem).CompareTo(x is SetHeaderItem);
            if (byHeader != 0)
            {
                return byHeader;
            }

            int byStart = _startMatchedItems.Contains(y).CompareTo(_startMatchedItems.Contains(x));
            return byStart != 0 ? byStart : string.CompareOrdinal(x.name, y.name);
        }

        private int GetSearchGroup(AdvancedDropdownItem item)
        {
            return item switch
            {
                SetHeaderItem header => _setOrder[header.SetType],
                AttributeItem { SetType: not null } attributeItem => _setOrder[attributeItem.SetType],
                _ => -1,
            };
        }

        private AttributeItem GetFirstMatchedItem(Type setType)
        {
            return _searchItemsBySet.TryGetValue(setType, out List<AttributeItem> setItems)
                ? setItems.Where(_matchedItems.Contains).OrderBy(item => item, _searchResultComparer).FirstOrDefault()
                : null;
        }

        private static IEnumerable<Type> GetSelectableSetTypes()
        {
            return EditorTypeUtility.GetConcreteSubclasses(typeof(AttributeSet))
                .Where(type => !type.Assembly.GetName().Name.StartsWith(TestAssemblyPrefix, StringComparison.Ordinal));
        }
    }
}
