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
        // Execution은 SO가 아니라 클래스라 타입 이름(AQN)만 저장하고, 인스턴스는 타입당 공유 인스턴스(GameplayEffectCalculation.GetDefaultObject)를 쓴다.
        [SerializeField] [SubclassSelector(typeof(GameplayEffectExecution))]
        [FormerlySerializedAs("calculationClass")] private string _calculationClass;

        [SerializeField] [FormerlySerializedAs("calculationModifiers")] private List<GameplayEffectExecutionScopedModifierInfo> _calculationModifiers = new();

        [NonSerialized] private SubclassTypeCache<GameplayEffectExecution> _calculationClassCache;

        /// <summary>계산 클래스(<see cref="GameplayEffectExecution"/> 구체 서브클래스). 비었거나 해석에 실패하면 null이고, 이 Execution은 실행하지 않는다.</summary>
        /// <remarks>UE: FGameplayEffectExecutionDefinition::CalculationClass</remarks>
        public Type CalculationClass => _calculationClassCache.Resolve(_calculationClass);

        /// <summary>계산 클래스 이름이 들어 있는가 — 빈칸(UE처럼 조용히 건너뜀)과 해석 실패(경고)를 가르는 데 쓴다.</summary>
        internal bool HasCalculationClassName => !string.IsNullOrEmpty(_calculationClass);

        public IReadOnlyList<GameplayEffectExecutionScopedModifierInfo> CalculationModifiers => _calculationModifiers;
    }
}
