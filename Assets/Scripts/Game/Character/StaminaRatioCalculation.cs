using Core.AbilitySystem.Effect;
using Core.Common;

namespace Game.Character
{
    [SubclassMenu("Character")]
    public sealed class StaminaRatioCalculation : GameplayModMagnitudeCalculation
    {
        private static readonly GameplayEffectAttributeCaptureDefinition StaminaDef = new(CharacterAttributeSet.StaminaAttribute, AttributeCaptureSource.Target, false);
        private static readonly GameplayEffectAttributeCaptureDefinition MaxStaminaDef = new(CharacterAttributeSet.MaxStaminaAttribute, AttributeCaptureSource.Target, false);

        public StaminaRatioCalculation()
        {
            RelevantAttributesToCapture.Add(StaminaDef);
            RelevantAttributesToCapture.Add(MaxStaminaDef);
        }

        public override float CalculateBaseMagnitude(GameplayEffectSpec spec)
        {
            TagContainerAggregator capturedSourceTags = spec.CapturedSourceTags;
            TagContainerAggregator capturedTargetTags = spec.CapturedTargetTags;
            var evaluationParameters = new AggregatorEvaluateParameters(capturedSourceTags.GetAggregatedTags(), capturedTargetTags.GetAggregatedTags());

            GetCapturedAttributeMagnitude(StaminaDef, spec, evaluationParameters, out float stamina);
            GetCapturedAttributeMagnitude(MaxStaminaDef, spec, evaluationParameters, out float maxStamina);
            if (maxStamina <= 0f)
            {
                return 0f;
            }

            return stamina / maxStamina;
        }
    }
}
