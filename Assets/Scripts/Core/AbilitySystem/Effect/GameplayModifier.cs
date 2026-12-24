using System;
using UnityEngine;
using Core.AbilitySystem.Attribute;
using Core.Common;

namespace Core.AbilitySystem.Effect
{
    /// <summary>GE가 어트리뷰트 하나를 어떻게 바꿀지 정의하는 단위 — 대상 어트리뷰트 + 연산(<see cref="GameplayModifierOperation"/>) + magnitude(<see cref="GameplayEffectModifierMagnitude"/>).</summary>
    /// <remarks>UE: FGameplayModifierInfo</remarks>
    // TODO(editor): 전용 PropertyDrawer로 분리 검토 — 지금은 GameplayEffectAssetDrawer 안에서만 그려 유일 소비처면 불필요.
    [Serializable]
    public struct GameplayModifier
#if UNITY_EDITOR
        : IDataValidatable
#endif
    {
        // 대상 어트리뷰트(어느 Set의 어느 필드).
        [SerializeField] private GameplayAttribute _attribute;

        [SerializeField] private GameplayModifierOperation _operation;

        [SerializeField] private GameplayEffectModifierMagnitude _modifierMagnitude;

        // Instant/Periodic 실행과 aggregator 평가(ActiveGameplayEffectsContainer·AttributeAggregator)가 이 두 조건을 판정한다.
        [Tooltip("이 modifier가 적용되려면 Source(발동 주체)가 갖춰야 할 태그 조건.")]
        [SerializeField] private GameplayTagRequirements _sourceTags;

        [Tooltip("이 modifier가 적용되려면 Target(받는 대상)이 갖춰야 할 태그 조건.")]
        [SerializeField] private GameplayTagRequirements _targetTags;

        public GameplayModifierOperation Operation => _operation;

        public GameplayAttribute Attribute => _attribute;

        /// <summary>magnitude 계산 방식과 값.</summary>
        public GameplayEffectModifierMagnitude ModifierMagnitude => _modifierMagnitude;

        /// <summary>이 modifier가 적용되려면 Source(발동 주체)가 갖춰야 할 태그 조건.</summary>
        public GameplayTagRequirements SourceTags => _sourceTags;

        /// <summary>이 modifier가 적용되려면 Target(받는 대상)이 갖춰야 할 태그 조건.</summary>
        public GameplayTagRequirements TargetTags => _targetTags;

        public static GameplayModifier CreateDefault()
        {
            return new GameplayModifier
            {
                _modifierMagnitude = GameplayEffectModifierMagnitude.CreateDefault(),
                _sourceTags = new GameplayTagRequirements(),
                _targetTags = new GameplayTagRequirements(),
            };
        }

        public GameplayAttributeHandle ToResolvedAttribute()
        {
            return _attribute.ToAttributeHandle();
        }

#if UNITY_EDITOR
        /// <summary>바꿀 어트리뷰트, 크기 설정, Source·Target 태그 조건을 검사한다.</summary>
        public DataValidationResult IsDataValid(DataValidationContext context, string pathName)
        {
            DataValidationResult result;
            if (_attribute.IsEmpty)
            {
                context.AddError($"{pathName}.Attribute: 바꿀 어트리뷰트가 비었다.");
                result = DataValidationResult.Invalid;
            }
            else
            {
                result = _attribute.IsDataValid(context, $"{pathName}.Attribute");
            }

            result = result.Combine(_modifierMagnitude.IsDataValid(context, $"{pathName}.ModifierMagnitude"));
            result = result.Combine(_sourceTags?.IsDataValid(context, $"{pathName}.SourceTags") ?? DataValidationResult.NotValidated);
            return result.Combine(_targetTags?.IsDataValid(context, $"{pathName}.TargetTags") ?? DataValidationResult.NotValidated);
        }
#endif
    }
}
