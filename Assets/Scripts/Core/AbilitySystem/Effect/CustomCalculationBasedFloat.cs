using System;
using Core.Common;
using Core.Common.Curve;
using UnityEngine;

namespace Core.AbilitySystem.Effect
{
    /// <remarks>UE: FCustomCalculationBasedFloat</remarks>
    [Serializable]
    public class CustomCalculationBasedFloat
    {
        [SerializeField] [SubclassSelector(typeof(GameplayModMagnitudeCalculation))]
        private string _calculationClass;

        [SerializeField] private ScalableFloat _coefficient = new(1f);
        [SerializeField] private ScalableFloat _preMultiplyAdditive;
        [SerializeField] private ScalableFloat _postMultiplyAdditive;

        [SerializeField] private CurveTableRowHandle _finalLookupCurve;

        [NonSerialized] private string _resolvedClassName;
        [NonSerialized] private Type _resolvedClass;

        /// <remarks>UE: FCustomCalculationBasedFloat::CalculationClassMagnitude</remarks>
        public Type CalculationClassMagnitude
        {
            get
            {
                if (!string.Equals(_resolvedClassName, _calculationClass, StringComparison.Ordinal))
                {
                    _resolvedClass = SubclassTypeUtility.ResolveConcreteSubclass<GameplayModMagnitudeCalculation>(_calculationClass);
                    _resolvedClassName = _calculationClass;
                    if (_resolvedClass == null && !string.IsNullOrEmpty(_calculationClass))
                    {
                        Debug.LogWarning($"[CustomCalculation] 계산 클래스 해석 실패 — '{_calculationClass}'. GameplayModMagnitudeCalculation의 구체 서브클래스여야 한다.");
                    }
                }

                return _resolvedClass;
            }
        }

        /// <remarks>UE: FCustomCalculationBasedFloat::CalculateMagnitude</remarks>
        public float CalculateMagnitude(GameplayEffectSpec spec)
        {
            GameplayModMagnitudeCalculation calculation = (GameplayModMagnitudeCalculation)Activator.CreateInstance(CalculationClassMagnitude);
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
    }
}
