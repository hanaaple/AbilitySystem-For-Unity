using System;
using Core.Common;
using Core.Common.Editor;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Core.AbilitySystem.Attribute.Editor
{
    /// <summary>
    /// <see cref="GameplayAttribute"/>를 서브클래스 선택기와 같은 한 줄(<see cref="SubclassPickerField"/> — Set 스크립트 아이콘 + "Set.Attribute", 클릭 ping·더블클릭 열기)로 그리고, 오른쪽 풀다운을 누르면 <see cref="GameplayAttributeAdvancedDropdown"/>(폴더 → Set → Attribute 트리)으로 고른다.
    /// 이 타입의 모든 직렬화 필드에 자동 적용되므로 소비처(modifier·캡처 정의 등)는 <c>PropertyField</c>로 위임하면 된다.
    /// </summary>
    [CustomPropertyDrawer(typeof(GameplayAttribute))]
    public sealed class GameplayAttributeDrawer : PropertyDrawer
    {
        private const string AttributeSetTypeNameName = "_attributeSetTypeName";
        private const string FieldNameName = "_fieldName";
        private const string MixedValueLabel = "—";

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return EditorGUIUtility.singleLineHeight;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            label = EditorGUI.BeginProperty(position, label, property);
            Rect fieldRect = EditorGUI.PrefixLabel(position, label);
            (string display, Type scriptType) = GetDisplay(property);
            if (SubclassPickerField.DrawWithDisplay(fieldRect, scriptType, display, out Rect popupRect))
            {
                ShowDropdown(popupRect, property);
            }

            EditorGUI.EndProperty();
        }

        /// <summary>칸에 보일 글과 아이콘·ping 대상 스크립트 타입. 여러 오브젝트의 값이 다르면 Unity 관례대로 "—"를 아이콘 없이 보인다.</summary>
        internal static (string Display, Type ScriptType) GetDisplay(SerializedProperty property)
        {
            SerializedProperty typeName = property.FindPropertyRelative(AttributeSetTypeNameName);
            SerializedProperty fieldName = property.FindPropertyRelative(FieldNameName);
            if (typeName.hasMultipleDifferentValues || fieldName.hasMultipleDifferentValues)
            {
                return (MixedValueLabel, null);
            }

            Type setType = SubclassTypeUtility.Resolve(typeName.stringValue);
            return (GetDisplayLabel(typeName.stringValue, setType, fieldName.stringValue), GetScriptType(setType, fieldName.stringValue));
        }

        /// <summary>"Set.Attribute" 표기. 비었으면 None, Set·필드를 못 찾으면 그 사실을 붙인다. GE 요약 줄도 같은 표기를 쓴다.</summary>
        internal static string GetDisplayLabel(string attributeSetTypeName, Type setType, string fieldName)
        {
            if (string.IsNullOrEmpty(attributeSetTypeName))
            {
                return "None";
            }

            string setLabel = setType != null ? setType.Name : "(알 수 없는 Attribute Set)";
            return $"{setLabel}.{GetFieldLabel(setType, fieldName)}";
        }

        /// <summary>Attribute 부분만의 표기. 필드가 비었으면 "(Attribute 미지정)", Set에 없으면 "이름 (Missing)".</summary>
        internal static string GetFieldLabel(Type setType, string fieldName)
        {
            if (string.IsNullOrEmpty(fieldName))
            {
                return "(Attribute 미지정)";
            }

            return IsMissingField(setType, fieldName) ? $"{fieldName} (Missing)" : fieldName;
        }

        // Set에 없는 필드는 None·Set 해석 실패처럼 아이콘·ping 없이 흐리게 그린다.
        private static Type GetScriptType(Type setType, string fieldName)
        {
            return IsMissingField(setType, fieldName) ? null : setType;
        }

        private static bool IsMissingField(Type setType, string fieldName)
        {
            return setType != null && !string.IsNullOrEmpty(fieldName) && !GameplayAttributeHandle.TryCreate(setType, fieldName, out _);
        }

        private static void ShowDropdown(Rect rect, SerializedProperty property)
        {
            // SerializedProperty는 콜백 시점에 무효화될 수 있어 serializedObject + path로 재조회한다.
            SerializedObject so = property.serializedObject;
            string path = property.propertyPath;
            var dropdown = new GameplayAttributeAdvancedDropdown((setType, fieldName) => Assign(so, path, setType, fieldName), new AdvancedDropdownState());
            dropdown.Show(rect);
        }

        private static void Assign(SerializedObject so, string path, Type setType, string fieldName)
        {
            so.Update();
            SerializedProperty attribute = so.FindProperty(path);
            attribute.FindPropertyRelative(AttributeSetTypeNameName).stringValue = setType != null ? setType.AssemblyQualifiedName : string.Empty;
            attribute.FindPropertyRelative(FieldNameName).stringValue = fieldName ?? string.Empty;
            so.ApplyModifiedProperties();
        }
    }
}
