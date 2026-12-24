using System;
using System.Collections.Generic;
using Core.AbilitySystem.Effect;
using Core.Common;
using UnityEngine;

namespace Core.AbilitySystem.GameplayEffectComponents
{
    /// <summary>이 GE가 적용될 때마다 질의에 맞는 다른 활성 GE를 제거한다.</summary>
    /// <remarks>UE: URemoveOtherGameplayEffectComponent</remarks>
    [Serializable]
    [SubclassMenu("")]
    public sealed class RemoveOtherGameplayEffectComponent : GameplayEffectComponent
    {
        [Tooltip("적용될 때 이 질의 중 하나라도 맞는 활성 GE를 제거한다. 이 GE 자신은 제거하지 않는다.")]
        [SerializeField] private List<GameplayEffectQuery> _removeGameplayEffectQueries = new();

        public IReadOnlyList<GameplayEffectQuery> RemoveGameplayEffectQueries => _removeGameplayEffectQueries;

        /// <remarks>UE: URemoveOtherGameplayEffectComponent::OnGameplayEffectApplied</remarks>
        public override void OnGameplayEffectApplied(ActiveGameplayEffectsContainer activeGameplayEffectsContainer, GameplayEffectSpec spec)
        {
            var findOwnerQuery = new GameplayEffectQuery { EffectDefinition = GetOwner() };

            // 이미 걸린 같은 GE(방금 적용된 것 포함)는 지우지 않는다
            List<ActiveGameplayEffectHandle> ownerHandles = activeGameplayEffectsContainer.GetActiveEffects(findOwnerQuery);

            foreach (GameplayEffectQuery removeQuery in _removeGameplayEffectQueries)
            {
                if (removeQuery.IsEmpty())
                {
                    continue;
                }

                // UE는 이 목록을 첫 질의에 MoveTemp로 넘겨 둘째 질의부터 자기 제외가 빠진다 — 주석의 의도대로 모든 질의에 건다
                var mutableRemoveQuery = new GameplayEffectQuery(removeQuery);
                mutableRemoveQuery.IgnoreHandles.AddRange(ownerHandles);

                activeGameplayEffectsContainer.RemoveActiveEffects(mutableRemoveQuery);
            }
        }

#if UNITY_EDITOR
        /// <remarks>UE: URemoveOtherGameplayEffectComponent::IsDataValid</remarks>
        public override DataValidationResult IsDataValid(DataValidationContext context, string pathName)
        {
            DataValidationResult result = base.IsDataValid(context, pathName);

            // 적용할 때 한 번 지우는 Component라, 주기마다 다시 지우려면 Ongoing 태그 조건을 써야 한다
            GameplayEffectAsset owner = GetOwner();
            if (owner != null && owner.Type != GameplayEffectType.Instant && owner.Period.Value > 0f)
            {
                context.AddError($"{pathName}: 주기형 GE다. 이 Component 대신 TargetTagRequirements의 Ongoing 태그 조건을 쓴다.");
                result = DataValidationResult.Invalid;
            }

            for (int i = 0; i < _removeGameplayEffectQueries.Count; i++)
            {
                GameplayEffectQuery query = _removeGameplayEffectQueries[i];
                if (query != null)
                {
                    result = result.Combine(query.IsDataValid(context, $"{pathName}.RemoveGameplayEffectQueries[{i}]"));
                }
            }

            return result;
        }
#endif
    }
}
