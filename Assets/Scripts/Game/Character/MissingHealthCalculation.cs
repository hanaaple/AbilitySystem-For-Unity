using Core.AbilitySystem.Effect;
using Core.Common;

namespace Game.Character
{
    [SubclassMenu("Character")]
    public sealed class MissingHealthCalculation : GameplayModMagnitudeCalculation
    {
        private static readonly GameplayEffectAttributeCaptureDefinition HealthDef = new(CharacterAttributeSet.HealthAttribute, AttributeCaptureSource.Target, false);
        private static readonly GameplayEffectAttributeCaptureDefinition MaxHealthDef = new(CharacterAttributeSet.MaxHealthAttribute, AttributeCaptureSource.Target, false);

        public MissingHealthCalculation()
        {
            RelevantAttributesToCapture.Add(HealthDef);
            RelevantAttributesToCapture.Add(MaxHealthDef);
        }

        public override float CalculateBaseMagnitude(GameplayEffectSpec spec)
        {
            TagContainerAggregator capturedSourceTags = spec.CapturedSourceTags;
            TagContainerAggregator capturedTargetTags = spec.CapturedTargetTags;
            var evaluationParameters = new AggregatorEvaluateParameters(capturedSourceTags.GetAggregatedTags(), capturedTargetTags.GetAggregatedTags());

            GetCapturedAttributeMagnitude(HealthDef, spec, evaluationParameters, out float health);
            GetCapturedAttributeMagnitude(MaxHealthDef, spec, evaluationParameters, out float maxHealth);
            return maxHealth - health;
        }
    }
}
