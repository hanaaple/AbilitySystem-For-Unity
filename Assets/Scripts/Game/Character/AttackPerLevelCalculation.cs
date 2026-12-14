using Core.AbilitySystem.Effect;
using Core.Common;

namespace Game.Character
{
    [SubclassMenu("Character")]
    public sealed class AttackPerLevelCalculation : GameplayModMagnitudeCalculation
    {
        private static readonly GameplayEffectAttributeCaptureDefinition AttackDef = new(CharacterAttributeSet.AttackAttribute, AttributeCaptureSource.Source, true);

        public AttackPerLevelCalculation()
        {
            RelevantAttributesToCapture.Add(AttackDef);
        }

        public override float CalculateBaseMagnitude(GameplayEffectSpec spec)
        {
            TagContainerAggregator capturedSourceTags = spec.CapturedSourceTags;
            TagContainerAggregator capturedTargetTags = spec.CapturedTargetTags;
            var evaluationParameters = new AggregatorEvaluateParameters(capturedSourceTags.GetAggregatedTags(), capturedTargetTags.GetAggregatedTags());

            GetCapturedAttributeMagnitude(AttackDef, spec, evaluationParameters, out float attack);
            return attack * spec.Level;
        }
    }
}
