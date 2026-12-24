using System;
using System.Collections.Generic;
using Core.Common;
using UnityEngine;

namespace Core.AbilitySystem.Effect
{
    /// <summary>GE에 붙는 Execution 하나 — 실행할 계산 클래스와, 그 실행 동안 캡처 어트리뷰트에 걸 Calculation Modifier들.</summary>
    /// <remarks>UE: FGameplayEffectExecutionDefinition</remarks>
    [Serializable]
    public class GameplayEffectExecutionDefinition
#if UNITY_EDITOR
        : IDataValidatable
#endif
    {
        [SerializeField] private SubclassOf<GameplayEffectExecution> _calculationClass;

        [SerializeField] private List<GameplayEffectExecutionScopedModifierInfo> _calculationModifiers = new();

        /// <summary>계산 클래스(<see cref="GameplayEffectExecution"/> 하위 타입). 비었거나 해석에 실패하면 null. null이거나 추상이면 이 Execution은 실행하지 않는다.</summary>
        /// <remarks>UE: FGameplayEffectExecutionDefinition::CalculationClass</remarks>
        public Type CalculationClass => _calculationClass.Type;

        internal bool HasCalculationClassName => !_calculationClass.IsEmpty;

        public IReadOnlyList<GameplayEffectExecutionScopedModifierInfo> CalculationModifiers => _calculationModifiers;

#if UNITY_EDITOR
        /// <summary>계산 클래스와 Calculation Modifier들을 검사한다. 계산 클래스는 비어 있어도 된다.</summary>
        public DataValidationResult IsDataValid(DataValidationContext context, string pathName)
        {
            DataValidationResult result = _calculationClass.IsDataValid(context, $"{pathName}.CalculationClass");

            for (int i = 0; i < _calculationModifiers.Count; i++)
            {
                GameplayEffectExecutionScopedModifierInfo calculationModifier = _calculationModifiers[i];
                if (calculationModifier != null)
                {
                    result = result.Combine(calculationModifier.IsDataValid(context, $"{pathName}.CalculationModifiers[{i}]"));
                }
            }

            return result;
        }
#endif
    }
}
