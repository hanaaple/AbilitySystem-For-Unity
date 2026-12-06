using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Core.Common.Editor
{
    /// <summary>
    /// <see cref="SubclassOf{TBase}"/> 필드를 TBase의 서브클래스 선택기로 그린다. 베이스 타입은 필드 타입의 제네릭 인자에서 읽고, 후보는 필드의 <see cref="SubclassFilterAttribute"/>로 거른다(없으면 구체 하위 클래스만). None=빈 이름, 해석 실패="Missing".
    /// 중복 제외 등 정책이 필요한 전용 드로어는 <see cref="CollectSiblingTypes"/>·<see cref="CollectArrayTypes"/>로 모은 타입을 필터의 ExcludedTypes에 넣어 <see cref="DrawSelector"/>를 직접 부른다.
    /// </summary>
    [CustomPropertyDrawer(typeof(SubclassOf<>))]
    public sealed class SubclassOfDrawer : PropertyDrawer
    {
        // SubclassOf의 직렬화 필드 이름과 맞춰야 한다
        private const string TypeNamePropertyName = "_typeName";

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            // 범용 드로어는 필드에 선언된 필터만 쓴다. 특정 스코프 중복 제외가 필요한 전용 드로어는
            // 스스로 제외 타입을 모아 필터에 넣고 DrawSelector를 직접 호출한다 — 이 드로어는 "무엇을 제외할지"를 알지 않는다.
            DrawSelector(position, property, GetBaseType(fieldInfo.FieldType), fieldInfo.GetCustomAttribute<SubclassFilterAttribute>(), label);
        }

        /// <summary>SubclassOf 프로퍼티 안의 AQN 문자열 프로퍼티 — 전용 드로어가 이름을 읽거나 쓸 때 쓴다.</summary>
        public static SerializedProperty GetTypeNameProperty(SerializedProperty subclassOfProperty)
        {
            return subclassOfProperty.FindPropertyRelative(TypeNamePropertyName);
        }

        /// <summary>
        /// SubclassOf 선택 UI(스크립트 ping/open 필드 + 검색 팝업)를 그리는 재사용 진입점. 후보는 <paramref name="filter"/>로 거른다(null이면 구체 하위 클래스만).
        /// 리스트 중복 제외 같은 상황별 제외는 호출측이 모아(<see cref="CollectSiblingTypes"/> 등) 필터의 ExcludedTypes에 넣어 넘긴다.
        /// </summary>
        public static void DrawSelector(Rect position, SerializedProperty property, Type baseType, SubclassFilterAttribute filter, GUIContent label, bool allowCreateNew = false)
        {
            position = EditorGUI.PrefixLabel(position, label);

            SerializedProperty typeName = GetTypeNameProperty(property);
            string aqn = typeName.stringValue;
            Type current = SubclassTypeUtility.Resolve(aqn);

            if (SubclassPickerField.Draw(position, current, aqn, out Rect popupRect))
            {
                // New Script 팝업은 이 필드 영역 기준으로 띄우므로 화면 좌표를 지금(OnGUI 안) 계산해 넘긴다.
                Rect activatorScreenRect = allowCreateNew
                    ? new Rect(GUIUtility.GUIToScreenPoint(position.position), position.size)
                    : default;
                ShowTypeDropdown(popupRect, typeName, baseType, filter, allowCreateNew, activatorScreenRect);
            }
        }

        /// <summary>
        /// 배열 요소 필드 하나만 받아 "같은 배열의 다른 요소들이 이 필드에 담은 타입"을 모은다(자신 제외).
        /// PropertyDrawer는 자기 필드 하나만 받아 이 필드가 어느 배열의 몇 번째인지 모르므로(요소는 부모 배열 참조가 없다), propertyPath에서 배열·인덱스를 역산해 <see cref="CollectArrayTypes"/>에 위임한다 — 내 인덱스를 제외로 넘겨 형제들만 모은다.
        /// "리스트 내 중복 제외"가 필요한 드로어가 이걸로 필터의 ExcludedTypes를 만들어 <see cref="DrawSelector"/>에 넘긴다. 배열 요소가 아니면 빈 집합.
        /// </summary>
        public static HashSet<Type> CollectSiblingTypes(SerializedProperty property)
        {
            // propertyPath에서 "내가 속한 배열"과 "내 인덱스"를 역산한다. 경로 문자열의 구조:
            //   "executions.Array.data[2].calculationClass"
            //    └ 배열 경로 ┘          └ 요소 안 필드 상대경로 ┘
            //                       └ 내 인덱스(2) ┘
            string path = property.propertyPath;
            const string token = ".Array.data[";

            // 배열 마디를 찾는다. 없으면 배열 요소가 아니라는 뜻(→ 제외할 형제도 없음). 중첩 배열이면 나를 직접 감싼 "가장 안쪽" 배열을 잡는다(LastIndexOf).
            int idx = path.LastIndexOf(token, StringComparison.Ordinal);
            if (idx < 0)
            {
                return new HashSet<Type>();
            }

            string arrayPath = path.Substring(0, idx); // token 앞부분 = 배열 경로

            // "[2]" 안의 숫자 = 내 인덱스.
            int bracketStart = idx + token.Length;
            int bracketEnd = path.IndexOf(']', bracketStart);
            if (bracketEnd < 0 || !int.TryParse(path.Substring(bracketStart, bracketEnd - bracketStart), out int currentIndex))
            {
                return new HashSet<Type>();
            }

            string relativePath = path.Substring(bracketEnd + 2); // "]." 뒤 = 요소 안에서 이 필드까지의 상대 경로

            // 요소는 부모를 못 가리키므로, 배열은 경로로 루트에서 되찾는다.
            SerializedProperty arrayProp = property.serializedObject.FindProperty(arrayPath);

            // 재료가 다 모였으니 코어에 위임. 내 인덱스를 제외 → 형제들 값만 모인다.
            return CollectArrayTypes(arrayProp, relativePath, currentIndex);
        }

        /// <summary>배열 각 요소에서 relativePath의 SubclassOf 필드가 담은 타입을 모은다(해석되는 것만 — 해석 안 되는 이름은 후보에도 없어 뺄 필요가 없다). excludeIndex는 건너뛴다(-1=전체). 요소 기반(<see cref="CollectSiblingTypes"/>, 자기 제외)과 배열 기반(컨테이너 드로어, 전체) 수집이 공유하는 코어.</summary>
        public static HashSet<Type> CollectArrayTypes(SerializedProperty arrayProperty, string relativePath, int excludeIndex = -1)
        {
            var result = new HashSet<Type>();
            if (arrayProperty == null || !arrayProperty.isArray)
            {
                return result;
            }

            for (int i = 0; i < arrayProperty.arraySize; i++)
            {
                if (i == excludeIndex)
                {
                    continue;
                }

                SerializedProperty field = arrayProperty.GetArrayElementAtIndex(i).FindPropertyRelative(relativePath);
                SerializedProperty typeName = field != null ? GetTypeNameProperty(field) : null;
                Type type = typeName != null ? SubclassTypeUtility.Resolve(typeName.stringValue) : null;
                if (type != null)
                {
                    result.Add(type);
                }
            }

            return result;
        }

        // 배열·List 요소면 fieldInfo가 컨테이너 타입을 가리키므로 요소 타입으로 내려간다.
        private static Type GetBaseType(Type fieldType)
        {
            Type type = fieldType;
            if (type.IsArray)
            {
                type = type.GetElementType();
            }
            else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                type = type.GetGenericArguments()[0];
            }

            return type.GetGenericArguments()[0];
        }

        private static void ShowTypeDropdown(Rect rect, SerializedProperty typeName, Type baseType, SubclassFilterAttribute filter, bool allowCreateNew, Rect activatorScreenRect)
        {
            // SerializedProperty는 콜백 시점에 무효화될 수 있어 serializedObject + path로 재조회한다.
            SerializedObject so = typeName.serializedObject;
            string path = typeName.propertyPath;
            UnityEngine.Object target = so.targetObject;

            IReadOnlyList<Type> types = EditorTypeUtility.GetFilteredSubclasses(baseType, filter);

            Action onNewScript = allowCreateNew
                ? () => NewSubclassScript.OpenForField(activatorScreenRect, baseType, target, path)
                : null;

            var dropdown = new SubclassAdvancedDropdown(ObjectNames.NicifyVariableName(baseType.Name), types, includeNone: true, type => Assign(so, path, type), onNewScript, emptyMessage: null, new AdvancedDropdownState());
            dropdown.Show(rect);
        }

        private static void Assign(SerializedObject so, string path, Type type)
        {
            so.Update();
            so.FindProperty(path).stringValue = type != null ? type.AssemblyQualifiedName : string.Empty;
            so.ApplyModifiedProperties();
        }
    }
}
