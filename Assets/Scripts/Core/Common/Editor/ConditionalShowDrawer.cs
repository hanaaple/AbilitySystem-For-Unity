using System;
using UnityEditor;
using UnityEngine;

namespace Core.Common.Editor
{
    /// <summary>
    /// <see cref="ConditionalShowAttribute"/> 조건을 만족할 때만 필드를 그린다. 속성마다 드로어가 하나씩 생겨 체인으로 이어지고(PropertyField가 다음 드로어를 부름),
    /// 숨은 드로어가 체인을 끊으므로 속성 여럿은 자연히 AND가 된다. 다른 속성 드로어([Min] 등)·타입 드로어도 체인 뒤에서 그대로 그려진다.
    /// </summary>
    [CustomPropertyDrawer(typeof(ConditionalShowAttribute))]
    public sealed class ConditionalShowDrawer : PropertyDrawer
    {
        private const string ArrayElementMarker = ".Array.data[";

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!IsConditionMet(property, (ConditionalShowAttribute)attribute))
            {
                return;
            }

            EditorGUI.PropertyField(position, property, label, true);
        }

        // 숨김은 0이 아니라 -행간격 — 기본·레이아웃 인스펙터가 행마다 붙이는 간격까지 지워 빈 틈이 남지 않는다.
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (!IsConditionMet(property, (ConditionalShowAttribute)attribute))
            {
                return -EditorGUIUtility.standardVerticalSpacing;
            }

            return EditorGUI.GetPropertyHeight(property, label, true);
        }

        private static bool IsConditionMet(SerializedProperty property, ConditionalShowAttribute condition)
        {
            SerializedProperty conditionProperty = FindSibling(property, condition.ConditionFieldName);
            if (conditionProperty == null)
            {
                Debug.LogWarning($"[ConditionalShow] '{property.propertyPath}' 옆에서 '{condition.ConditionFieldName}' 직렬화 필드를 찾을 수 없습니다.");
                return true;
            }

            float value;
            switch (conditionProperty.propertyType)
            {
                case SerializedPropertyType.Boolean:
                {
                    value = conditionProperty.boolValue ? 1f : 0f;
                    break;
                }

                // enumValueIndex가 아니라 intValue — 선언 순서가 아닌 enum 실제 값으로 비교한다
                case SerializedPropertyType.Enum:
                case SerializedPropertyType.Integer:
                {
                    value = conditionProperty.intValue;
                    break;
                }

                case SerializedPropertyType.Float:
                {
                    value = conditionProperty.floatValue;
                    break;
                }

                default:
                {
                    Debug.LogWarning($"[ConditionalShow] '{condition.ConditionFieldName}'의 타입({conditionProperty.propertyType})은 조건으로 쓸 수 없습니다.");
                    return true;
                }
            }

            return Compare(value, condition.Op, Convert.ToSingle(condition.CompareValue));
        }

        private static bool Compare(float value, ConditionalOp op, float compareValue)
        {
            switch (op)
            {
                case ConditionalOp.Equal:
                {
                    return Mathf.Approximately(value, compareValue);
                }

                case ConditionalOp.NotEqual:
                {
                    return !Mathf.Approximately(value, compareValue);
                }

                case ConditionalOp.Greater:
                {
                    return value > compareValue;
                }

                case ConditionalOp.GreaterEqual:
                {
                    return value >= compareValue;
                }

                case ConditionalOp.Less:
                {
                    return value < compareValue;
                }

                case ConditionalOp.LessEqual:
                {
                    return value <= compareValue;
                }

                default:
                {
                    return true;
                }
            }
        }

        // 배열 필드에 붙은 속성은 요소마다 그려지므로(경로 끝이 .Array.data[i]) 배열 필드 자신의 형제를 찾는다.
        private static SerializedProperty FindSibling(SerializedProperty property, string siblingName)
        {
            string path = property.propertyPath;
            int arrayIndex = path.LastIndexOf(ArrayElementMarker, StringComparison.Ordinal);
            if (arrayIndex >= 0 && path.EndsWith("]", StringComparison.Ordinal))
            {
                path = path[..arrayIndex];
            }

            int lastDot = path.LastIndexOf('.');
            string siblingPath = lastDot < 0 ? siblingName : path[..(lastDot + 1)] + siblingName;
            return property.serializedObject.FindProperty(siblingPath);
        }
    }
}
