using Core.AbilitySystem.Tag;
using UnityEngine;

namespace Core.AbilitySystem.Effect
{
    /// <remarks>UE: UGameplayModMagnitudeCalculation</remarks>
    public abstract class GameplayModMagnitudeCalculation : GameplayEffectCalculation
    {
        /// <remarks>UE: UGameplayModMagnitudeCalculation::CalculateBaseMagnitude</remarks>
        public abstract float CalculateBaseMagnitude(GameplayEffectSpec spec);

        /// <remarks>UE: UGameplayModMagnitudeCalculation::GetCapturedAttributeMagnitude</remarks>
        protected bool GetCapturedAttributeMagnitude(GameplayEffectAttributeCaptureDefinition def, GameplayEffectSpec spec, AggregatorEvaluateParameters evaluationParameters, out float magnitude)
        {
            GameplayEffectAttributeCaptureSpecContainer capturedAttributes = spec.CapturedRelevantAttributes;
            GameplayEffectAttributeCaptureSpec captureSpec = capturedAttributes.FindCaptureSpecByDefinition(def, true);
            if (!captureSpec.IsValid)
            {
                Debug.LogError($"[{GetType().Name}] 캡처값을 찾지 못했다 — '{spec.Definition.name}'. 캡처 정의가 RelevantAttributesToCapture에 있는지, 대상이 그 어트리뷰트를 가졌는지 확인.");
                magnitude = 0f;
                return false;
            }

            return captureSpec.TryGetCapturedValue(AttributeCaptureValueType.CurrentValue, evaluationParameters, out magnitude);
        }

        /// <remarks>UE: UGameplayModMagnitudeCalculation::GetSetByCallerMagnitudeByTag</remarks>
        protected float GetSetByCallerMagnitudeByTag(GameplayEffectSpec spec, GameplayTag tag)
        {
            return spec.GetSetByCallerMagnitude(tag, true, 0f);
        }

        /// <remarks>UE: UGameplayModMagnitudeCalculation::GetSourceAggregatedTags</remarks>
        protected IReadOnlyGameplayTagContainer GetSourceAggregatedTags(GameplayEffectSpec spec)
        {
            TagContainerAggregator capturedSourceTags = spec.CapturedSourceTags;
            return capturedSourceTags.GetAggregatedTags();
        }

        /// <remarks>UE: UGameplayModMagnitudeCalculation::GetSourceActorTags</remarks>
        protected IReadOnlyGameplayTagContainer GetSourceActorTags(GameplayEffectSpec spec)
        {
            TagContainerAggregator capturedSourceTags = spec.CapturedSourceTags;
            return capturedSourceTags.GetReadOnlyActorTags();
        }

        /// <remarks>UE: UGameplayModMagnitudeCalculation::GetSourceSpecTags</remarks>
        protected IReadOnlyGameplayTagContainer GetSourceSpecTags(GameplayEffectSpec spec)
        {
            TagContainerAggregator capturedSourceTags = spec.CapturedSourceTags;
            return capturedSourceTags.GetReadOnlySpecTags();
        }

        /// <remarks>UE: UGameplayModMagnitudeCalculation::GetTargetAggregatedTags</remarks>
        protected IReadOnlyGameplayTagContainer GetTargetAggregatedTags(GameplayEffectSpec spec)
        {
            TagContainerAggregator capturedTargetTags = spec.CapturedTargetTags;
            return capturedTargetTags.GetAggregatedTags();
        }

        /// <remarks>UE: UGameplayModMagnitudeCalculation::GetTargetActorTags</remarks>
        protected IReadOnlyGameplayTagContainer GetTargetActorTags(GameplayEffectSpec spec)
        {
            TagContainerAggregator capturedTargetTags = spec.CapturedTargetTags;
            return capturedTargetTags.GetReadOnlyActorTags();
        }

        /// <remarks>UE: UGameplayModMagnitudeCalculation::GetTargetSpecTags</remarks>
        protected IReadOnlyGameplayTagContainer GetTargetSpecTags(GameplayEffectSpec spec)
        {
            TagContainerAggregator capturedTargetTags = spec.CapturedTargetTags;
            return capturedTargetTags.GetReadOnlySpecTags();
        }
    }
}
