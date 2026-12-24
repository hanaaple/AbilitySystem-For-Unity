using System;
using Core.Common;
using UnityEngine;

namespace Core.AbilitySystem.Effect
{
    /// <summary>
    /// Execution 하나가 실행되는 동안에만 캡처 어트리뷰트에 거는 modifier(Calculation Modifier). 대상은 그 Execution이 선언한 캡처 정의(<see cref="GameplayEffectCalculation.GetAttributeCaptureDefinitions"/>) 중 하나다.
    /// 실행 때 <see cref="GameplayEffectExecutionParameters"/>가 캡처 aggregator 사본에 더해 평가한다.
    /// </summary>
    /// <remarks>UE: FGameplayEffectExecutionScopedModifierInfo</remarks>
    // TODO Transient 대상 — aggregatorType(캡처 어트리뷰트 / Transient)과 transientAggregatorIdentifier(태그) 필드를 더해,
    //  캡처 어트리뷰트 대신 Execution이 선언한 임시 변수 태그에도 걸 수 있게 한다.
    [Serializable]
    public class GameplayEffectExecutionScopedModifierInfo
#if UNITY_EDITOR
        : IDataValidatable
#endif
    {
        [SerializeField] private GameplayEffectAttributeCaptureDefinition _capturedAttribute;
        [SerializeField] private GameplayModifierOperation _modifierOp;
        [SerializeField] private GameplayEffectModifierMagnitude _modifierMagnitude = GameplayEffectModifierMagnitude.CreateDefault();
        [Tooltip("이 modifier가 적용되려면 Source가 갖춰야 할 태그 조건.")]
        [SerializeField] private GameplayTagRequirements _sourceTags = new();

        [Tooltip("이 modifier가 적용되려면 Target이 갖춰야 할 태그 조건.")]
        [SerializeField] private GameplayTagRequirements _targetTags = new();

        /// <summary>이 modifier를 거는 캡처 어트리뷰트.</summary>
        public GameplayEffectAttributeCaptureDefinition CapturedAttribute => _capturedAttribute;

        public GameplayModifierOperation ModifierOp => _modifierOp;

        public GameplayEffectModifierMagnitude ModifierMagnitude => _modifierMagnitude;

        /// <summary>이 modifier가 적용되려면 Source가 갖춰야 할 태그 조건.</summary>
        public GameplayTagRequirements SourceTags => _sourceTags;

        /// <summary>이 modifier가 적용되려면 Target이 갖춰야 할 태그 조건.</summary>
        public GameplayTagRequirements TargetTags => _targetTags;

#if UNITY_EDITOR
        /// <summary>대상 캡처 어트리뷰트, 크기 설정, Source·Target 태그 조건을 검사한다.</summary>
        public DataValidationResult IsDataValid(DataValidationContext context, string pathName)
        {
            DataValidationResult result = _capturedAttribute.IsDataValid(context, $"{pathName}.CapturedAttribute");
            result = result.Combine(_modifierMagnitude.IsDataValid(context, $"{pathName}.ModifierMagnitude"));
            result = result.Combine(_sourceTags?.IsDataValid(context, $"{pathName}.SourceTags") ?? DataValidationResult.NotValidated);
            return result.Combine(_targetTags?.IsDataValid(context, $"{pathName}.TargetTags") ?? DataValidationResult.NotValidated);
        }
#endif
    }
}
