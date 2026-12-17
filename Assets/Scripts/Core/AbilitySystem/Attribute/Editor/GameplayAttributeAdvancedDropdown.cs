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
    /// 선택은 (Set 타입, 필드명)으로 넘기고, None이면 (null, null)이다.
    /// </summary>
    internal sealed class GameplayAttributeAdvancedDropdown : AdvancedDropdown
    {
        private const string Title = "Attribute";

        // 테스트 어셈블리(asmdef 이름 "Test.…")의 Set은 셀프체크용 샘플이라 고를 대상에서 뺀다.
        private const string TestAssemblyPrefix = "Test.";

        private readonly Action<Type, string> _onSelected;

        public GameplayAttributeAdvancedDropdown(Action<Type, string> onSelected, AdvancedDropdownState state) : base(state)
        {
            _onSelected = onSelected;
            minimumSize = new Vector2(SubclassAdvancedDropdown.MinWidth, SubclassAdvancedDropdown.MinHeight);
        }

        // 기본 id(0)는 "미선택"처럼 취급돼 콜백에서 누락되므로 id는 1부터 부여하고, 선택 결과는 항목에 직접 담는다.
        private sealed class AttributeItem : AdvancedDropdownItem
        {
            public readonly Type SetType;
            public readonly string FieldName;

            public AttributeItem(string name, Type setType, string fieldName, int itemId) : base(name)
            {
                SetType = setType;
                FieldName = fieldName;
                id = itemId;
            }
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            var root = new AdvancedDropdownItem(Title);

            int id = 1;
            root.AddChild(new AttributeItem("None", null, null, id++));
            root.AddSeparator();

            var folders = new Dictionary<string, AdvancedDropdownItem>();
            foreach (Type setType in SubclassAdvancedDropdown.OrderByMenuPath(GetSelectableSetTypes()))
            {
                FieldInfo[] fields = AttributeSet.GetAttributeDataFields(setType);
                if (fields.Length == 0)
                {
                    continue;
                }

                AdvancedDropdownItem folder = SubclassAdvancedDropdown.GetOrAddMenuFolder(root, setType, folders);
                var setItem = new AdvancedDropdownItem(SubclassAdvancedDropdown.GetMenuItemName(setType));
                folder.AddChild(setItem);

                foreach (FieldInfo field in fields)
                {
                    setItem.AddChild(new AttributeItem(ObjectNames.NicifyVariableName(field.Name), setType, field.Name, id++));
                }
            }

            SubclassAdvancedDropdown.SetSearchableItems(this, root, CreateSearchItem);
            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item is AttributeItem attributeItem)
            {
                _onSelected(attributeItem.SetType, attributeItem.FieldName);
            }
        }

        // 트리와 검색 결과가 같은 항목 객체를 그려 표시 이름을 따로 줄 공개 API가 없다. 검색 결과에만 Set 이름을 붙이려고 Attribute 항목을 "이름 (Set 이름)"으로 그리는 복제로 바꾼다.
        // 검색 일치용 이름은 그대로 Attribute 이름이라 Set 이름으로는 안 걸린다.
        private static AdvancedDropdownItem CreateSearchItem(AdvancedDropdownItem item)
        {
            if (item is not AttributeItem { SetType: not null } attributeItem)
            {
                return item;
            }

            string label = $"{attributeItem.name} ({SubclassAdvancedDropdown.GetMenuItemName(attributeItem.SetType)})";
            var searchItem = new AttributeItem(label, attributeItem.SetType, attributeItem.FieldName, attributeItem.id);
            searchItem.name = attributeItem.name;
            return searchItem;
        }

        private static IEnumerable<Type> GetSelectableSetTypes()
        {
            return EditorTypeUtility.GetConcreteSubclasses(typeof(AttributeSet))
                .Where(type => !type.Assembly.GetName().Name.StartsWith(TestAssemblyPrefix, StringComparison.Ordinal));
        }
    }
}
