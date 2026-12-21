using Core.AbilitySystem.Attribute.Editor;
using Core.AbilitySystem.Editor;
using Core.Common;
using Core.Common.Editor;
using UnityEditor;
using UnityEngine;

namespace Core.AbilitySystem.Effect.Editor
{
    /// <summary>AttributeBasedFloat을 접기 묶음(<see cref="FoldoutRows"/>)으로 그리는 PropertyDrawer. 접으면 한 줄 요약만 남는다. 계산식: (capturedValue + Pre-Add) * Coefficient + Post-Add.</summary>
    [CustomPropertyDrawer(typeof(AttributeBasedFloat))]
    public sealed class AttributeBasedFloatDrawer : PropertyDrawer
    {
        private const string Title = "Attribute Based";

        // 캡처 대상(captureSource/attribute/snapshot)은 중첩된 backingAttribute(GameplayEffectAttributeCaptureDefinition) 안에 있다.
        // attribute(GameplayAttribute)는 그 전용 드로어가 선택 버튼 한 줄로 그린다.
        private const string CaptureSourceName = "_backingAttribute._captureSource";
        private const string AttributeName = "_backingAttribute._attribute";
        private const string AttributeSetTypeName = "_backingAttribute._attribute._attributeSetTypeName";
        private const string AttributeFieldName = "_backingAttribute._attribute._fieldName";
        private const string SnapshotName = "_backingAttribute._snapshot";
        private const string CaptureValueTypeName = "_captureValueType";
        private const string CoefficientName = "_coefficient";
        private const string PreMultiplyAdditiveName = "_preMultiplyAdditive";
        private const string PostMultiplyAdditiveName = "_postMultiplyAdditive";

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return FoldoutRows.GetHeight(property, GetRows(property));
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            FoldoutRows.Draw(position, property, Title, GetSummary(property), GetRows(property));
        }

        /// <summary>한 줄 요약 — 무엇을 캡처해 몇 배 하는지.</summary>
        public static string GetSummary(SerializedProperty property)
        {
            SerializedProperty captureSource = property.FindPropertyRelative(CaptureSourceName);
            SerializedProperty setTypeName = property.FindPropertyRelative(AttributeSetTypeName);
            SerializedProperty fieldName = property.FindPropertyRelative(AttributeFieldName);
            SerializedProperty coefficient = property.FindPropertyRelative(CoefficientName);

            string sourceLabel = captureSource.enumDisplayNames[captureSource.enumValueIndex];
            string fieldLabel = GameplayAttributeDrawer.GetFieldLabel(SubclassTypeUtility.Resolve(setTypeName.stringValue), fieldName.stringValue);
            return $"{sourceLabel} {fieldLabel} × {ScalableFloatDrawer.GetSummary(coefficient)}";
        }

        private static FoldoutRows.Row[] GetRows(SerializedProperty property)
        {
            return new[]
            {
                new FoldoutRows.Row(property.FindPropertyRelative(CaptureSourceName), new GUIContent("Capture From")),
                new FoldoutRows.Row(property.FindPropertyRelative(AttributeName), new GUIContent("Attribute")),
                new FoldoutRows.Row(property.FindPropertyRelative(SnapshotName), new GUIContent("Snapshot", "true면 캡처(적용) 시점 값을 고정, false면 조회 시점 라이브 값")),
                new FoldoutRows.Row(property.FindPropertyRelative(CaptureValueTypeName), new GUIContent("Value Type")),
                new FoldoutRows.Row(property.FindPropertyRelative(CoefficientName), new GUIContent("Coefficient")),
                new FoldoutRows.Row(property.FindPropertyRelative(PreMultiplyAdditiveName), new GUIContent("Pre-Add", "(value + Pre-Add) * Coefficient + Post-Add")),
                new FoldoutRows.Row(property.FindPropertyRelative(PostMultiplyAdditiveName), new GUIContent("Post-Add")),
            };
        }
    }
}
