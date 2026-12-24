using System;
using Core.Common;
using Core.Common.Curve;
using UnityEngine;

namespace Core.AbilitySystem.Effect
{
    /// <remarks>UE: FCustomCalculationBasedFloat</remarks>
    [Serializable]
    public class CustomCalculationBasedFloat
#if UNITY_EDITOR
        : IDataValidatable
#endif
    {
        [SerializeField] private SubclassOf<GameplayModMagnitudeCalculation> _calculationClass;

        [SerializeField] private ScalableFloat _coefficient = new(1f);
        [SerializeField] private ScalableFloat _preMultiplyAdditive;
        [SerializeField] private ScalableFloat _postMultiplyAdditive;

        [SerializeField] private CurveTableRowHandle _finalLookupCurve;

        /// <remarks>UE: FCustomCalculationBasedFloat::CalculationClassMagnitude</remarks>
        public Type CalculationClassMagnitude => _calculationClass.Type;

        /// <remarks>UE: FCustomCalculationBasedFloat::CalculateMagnitude</remarks>
        public float CalculateMagnitude(GameplayEffectSpec spec)
        {
            var calculation = GameplayEffectCalculation.GetDefaultObject<GameplayModMagnitudeCalculation>(CalculationClassMagnitude);
            float customBaseValue = calculation.CalculateBaseMagnitude(spec);

            float level = spec.Level;
            string contextString = spec.Definition.name;
            float coefficient = _coefficient.GetValueAtLevel(level, contextString);
            float preMultiplyAdditive = _preMultiplyAdditive.GetValueAtLevel(level, contextString);
            float postMultiplyAdditive = _postMultiplyAdditive.GetValueAtLevel(level, contextString);
            float finalValue = coefficient * (customBaseValue + preMultiplyAdditive) + postMultiplyAdditive;

            if (!_finalLookupCurve.IsNull)
            {
                SimpleCurve curve = _finalLookupCurve.GetCurve(contextString);
                if (curve != null)
                {
                    finalValue = curve.Evaluate(finalValue);
                }
            }

            return finalValue;
        }

#if UNITY_EDITOR
        /// <summary>계산 클래스, 계수들, 최종 조회 커브의 설정을 검사한다. 계산 클래스가 비면 크기를 계산하지 못하므로 오류.</summary>
        /// <remarks>UE: FCustomCalculationBasedFloat::IsDataValid</remarks>
        public DataValidationResult IsDataValid(DataValidationContext context, string pathName)
        {
            DataValidationResult result;
            if (_calculationClass.IsEmpty)
            {
                context.AddError($"{pathName}.CalculationClass: 계산 클래스가 비어 크기를 계산하지 못한다.");
                result = DataValidationResult.Invalid;
            }
            else
            {
                result = _calculationClass.IsDataValid(context, $"{pathName}.CalculationClass");
            }

            result = result.Combine(_coefficient.IsDataValid(context, $"{pathName}.Coefficient"));
            result = result.Combine(_preMultiplyAdditive.IsDataValid(context, $"{pathName}.PreMultiplyAdditive"));
            result = result.Combine(_postMultiplyAdditive.IsDataValid(context, $"{pathName}.PostMultiplyAdditive"));
            return result.Combine(_finalLookupCurve.IsDataValid(context, $"{pathName}.FinalLookupCurve"));
        }
#endif
    }
}
