using System;
using Core.AbilitySystem.Editor;
using Core.Common;
using Core.Common.Editor;
using UnityEditor;
using UnityEngine;

namespace Core.AbilitySystem.Effect.Editor
{
    [CustomPropertyDrawer(typeof(CustomCalculationBasedFloat))]
    public sealed class CustomCalculationBasedFloatDrawer : PropertyDrawer
    {
        private const string Title = "Custom Calculation";

        private const string CalculationClassName = "_calculationClass";
        private const string CoefficientName = "_coefficient";
        private const string PreMultiplyAdditiveName = "_preMultiplyAdditive";
        private const string PostMultiplyAdditiveName = "_postMultiplyAdditive";
        private const string FinalLookupCurveName = "_finalLookupCurve";

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return FoldoutRows.GetHeight(property, GetRows(property));
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            FoldoutRows.Draw(position, property, Title, GetSummary(property), GetRows(property));
        }

        public static string GetSummary(SerializedProperty property)
        {
            SerializedProperty calculationClass = property.FindPropertyRelative(CalculationClassName);
            SerializedProperty coefficient = property.FindPropertyRelative(CoefficientName);

            string aqn = SubclassOfDrawer.GetTypeNameProperty(calculationClass).stringValue;
            Type type = SubclassTypeUtility.Resolve(aqn);
            string classLabel = type != null
                ? ObjectNames.NicifyVariableName(type.Name)
                : string.IsNullOrEmpty(aqn) ? "(Class 미지정)" : "(Missing)";
            return $"{classLabel} × {ScalableFloatDrawer.GetSummary(coefficient)}";
        }

        private static FoldoutRows.Row[] GetRows(SerializedProperty property)
        {
            SerializedProperty preAdd = property.FindPropertyRelative(PreMultiplyAdditiveName);
            SerializedProperty postAdd = property.FindPropertyRelative(PostMultiplyAdditiveName);
            return new[]
            {
                new FoldoutRows.Row(property.FindPropertyRelative(CalculationClassName)),
                new FoldoutRows.Row(property.FindPropertyRelative(CoefficientName)),
                new FoldoutRows.Row(preAdd, new GUIContent("Pre-Add", preAdd.tooltip)),
                new FoldoutRows.Row(postAdd, new GUIContent("Post-Add", postAdd.tooltip)),
                new FoldoutRows.Row(property.FindPropertyRelative(FinalLookupCurveName)),
            };
        }
    }
}
