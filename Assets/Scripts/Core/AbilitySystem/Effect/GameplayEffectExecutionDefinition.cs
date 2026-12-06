using System;
using System.Collections.Generic;
using Core.Common;
using UnityEngine;
using UnityEngine.Serialization;

namespace Core.AbilitySystem.Effect
{
    /// <summary>GE에 붙는 Execution 하나 — 실행할 계산 클래스와, 그 실행 동안 캡처 어트리뷰트에 걸 Calculation Modifier들.</summary>
    /// <remarks>UE: FGameplayEffectExecutionDefinition</remarks>
    [Serializable]
    public class GameplayEffectExecutionDefinition
    {
        [SerializeField] private SubclassOf<GameplayEffectExecution> _calculationClass;

        [SerializeField] [FormerlySerializedAs("calculationModifiers")] private List<GameplayEffectExecutionScopedModifierInfo> _calculationModifiers = new();

        /// <summary>계산 클래스(<see cref="GameplayEffectExecution"/> 하위 타입). 비었거나 해석에 실패하면 null. null이거나 추상이면 이 Execution은 실행하지 않는다.</summary>
        /// <remarks>UE: FGameplayEffectExecutionDefinition::CalculationClass</remarks>
        public Type CalculationClass => _calculationClass.Type;

        internal bool HasCalculationClassName => !_calculationClass.IsEmpty;

        public IReadOnlyList<GameplayEffectExecutionScopedModifierInfo> CalculationModifiers => _calculationModifiers;
    }
}
