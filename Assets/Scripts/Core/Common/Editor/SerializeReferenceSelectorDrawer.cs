using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Core.Common.Editor
{
    /// <summary>
    /// [SerializeReferenceSelector(typeof(Base))]가 붙은 [SerializeReference] 단일 필드를 Base의 구체 서브클래스 선택기로 그리고(후보는 필드의 <see cref="SubclassFilterAttribute"/>로 거름), 그 아래에 고른 인스턴스의 필드를 그린다(타입을 바꾸면 값은 새로 시작). useForChildren로 상속한 별칭 속성도 처리하며, 베이스 타입은 속성 인스턴스가 들어 타입별 드로어 서브클래스가 필요 없다.
    /// 타입만 가리키는 참조(인스턴스 없음)는 <see cref="SubclassOf{TBase}"/>(<see cref="SubclassOfDrawer"/>)를 쓴다.
    /// </summary>
    [CustomPropertyDrawer(typeof(SerializeReferenceSelectorAttribute), useForChildren: true)]
    public sealed class SerializeReferenceSelectorDrawer : PropertyDrawer
    {
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float height = EditorGUIUtility.singleLineHeight;
            if (property.propertyType != SerializedPropertyType.ManagedReference)
            {
                return height;
            }

            foreach (SerializedProperty child in GetVisibleChildren(property))
            {
                height += EditorGUIUtility.standardVerticalSpacing + EditorGUI.GetPropertyHeight(child, true);
            }

            return height;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var attr = (SerializeReferenceSelectorAttribute)attribute;
            if (property.propertyType != SerializedPropertyType.ManagedReference)
            {
                EditorGUI.LabelField(position, label.text, "[SerializeReferenceSelector]는 [SerializeReference] 전용 — 타입 참조는 SubclassOf<T>");
                return;
            }

            DrawManagedReferenceField(position, property, attr.BaseType, label, fieldInfo.GetCustomAttribute<SubclassFilterAttribute>());
        }

        /// <summary>
        /// [SerializeReference] 필드용 선택기 — 지금 인스턴스의 타입을 스크립트 필드로 보이고, 오른쪽 풀다운으로 다른 구체 서브클래스를 고르면 새 인스턴스로 바꾼다(값은 새로 시작).
        /// 후보는 <paramref name="filter"/>로 거른다(null이면 구체 하위 클래스만) — 같은 목록의 다른 요소가 이미 쓰는 타입 같은 상황별 제외는 호출측이 ExcludedTypes에 채워 넘긴다. None은 없다 — 지우기는 목록의 − 로 한다.
        /// 인스턴스를 만들어야 하므로 filter의 AllowAbstract는 무시한다.
        /// </summary>
        public static void DrawSelector(Rect position, SerializedProperty property, Type baseType, SubclassFilterAttribute filter, GUIContent label)
        {
            position = EditorGUI.PrefixLabel(position, label);

            object value = property.managedReferenceValue;
            Type current = value?.GetType();
            string currentName = current != null ? current.AssemblyQualifiedName
                : string.IsNullOrEmpty(property.managedReferenceFullTypename) ? string.Empty : property.managedReferenceFullTypename;

            if (SubclassPickerField.Draw(position, current, currentName, out Rect popupRect))
            {
                // SerializedProperty는 콜백 시점에 무효화될 수 있어 serializedObject + path로 재조회한다.
                SerializedObject so = property.serializedObject;
                string path = property.propertyPath;
                IReadOnlyList<Type> types = EditorTypeUtility.GetFilteredSubclasses(baseType, ToInstantiableFilter(filter));

                var dropdown = new SubclassAdvancedDropdown(ObjectNames.NicifyVariableName(baseType.Name), types, includeNone: false, type => ReplaceManagedReference(so, path, type), onNewScript: null, emptyMessage: "선택 가능한 타입 없음", new AdvancedDropdownState());
                dropdown.Show(popupRect);
            }
        }

        // 첫 줄은 타입 선택기, 그 아래로 고른 하위 클래스의 필드를 들여 그린다.
        private static void DrawManagedReferenceField(Rect position, SerializedProperty property, Type baseType, GUIContent label, SubclassFilterAttribute filter)
        {
            var line = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            DrawSelector(line, property, baseType, filter, label);

            float y = line.yMax;
            using (new EditorGUI.IndentLevelScope())
            {
                foreach (SerializedProperty child in GetVisibleChildren(property))
                {
                    y += EditorGUIUtility.standardVerticalSpacing;
                    float childHeight = EditorGUI.GetPropertyHeight(child, true);
                    EditorGUI.PropertyField(new Rect(position.x, y, position.width, childHeight), child, true);
                    y += childHeight;
                }
            }
        }

        // 높이 계산과 그리기가 같은 목록을 쓰도록 한 곳에서 자식을 연다(editor-drawer-guide '높이와 그리기 소스 일치').
        private static IEnumerable<SerializedProperty> GetVisibleChildren(SerializedProperty property)
        {
            SerializedProperty child = property.Copy();
            SerializedProperty end = property.GetEndProperty();
            bool enterChildren = true;
            while (child.NextVisible(enterChildren) && !SerializedProperty.EqualContents(child, end))
            {
                enterChildren = false;
                yield return child;
            }
        }

        // 고른 타입으로 인스턴스를 만들므로 추상은 필드 필터가 허용해도 후보에서 뺀다. 필드의 필터는 바꾸지 않고 복사본에 건다.
        private static SubclassFilterAttribute ToInstantiableFilter(SubclassFilterAttribute filter)
        {
            if (filter == null || !filter.AllowAbstract)
            {
                return filter;
            }

            SubclassFilterAttribute instantiable = filter.Clone();
            instantiable.AllowAbstract = false;
            return instantiable;
        }

        private static void ReplaceManagedReference(SerializedObject so, string path, Type type)
        {
            so.Update();
            SerializedProperty property = so.FindProperty(path);
            if (property == null || type == null || property.managedReferenceValue?.GetType() == type)
            {
                return;
            }

            property.managedReferenceValue = Activator.CreateInstance(type);
            so.ApplyModifiedProperties();
        }
    }
}
