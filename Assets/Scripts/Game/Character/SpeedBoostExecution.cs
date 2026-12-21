using Core.AbilitySystem.Effect;
using Core.Common;
using UnityEngine;

namespace Game.Character
{
    [SubclassMenu("Character")]
    public sealed class SpeedBoostExecution : GameplayEffectExecution
    {
        private const float SpeedBonus = 10f;

        public static readonly GameplayEffectAttributeCaptureDefinition HealthDef = new(CharacterAttributeSet.HealthAttribute, AttributeCaptureSource.Target, true);
        public static readonly GameplayEffectAttributeCaptureDefinition StaminaDef = new(CharacterAttributeSet.StaminaAttribute, AttributeCaptureSource.Source, false);

        public SpeedBoostExecution()
        {
            RelevantAttributesToCapture.Add(HealthDef);
            RelevantAttributesToCapture.Add(StaminaDef);
        }

        public override void Execute(GameplayEffectExecutionParameters parameters, GameplayEffectExecutionOutput output)
        {
            // UE Execution 관례대로 Spec의 Source·Target 태그로 캡처 어트리뷰트의 mod 자격을 판정한다
            GameplayEffectSpec spec = parameters.Spec;
            TagContainerAggregator capturedSourceTags = spec.CapturedSourceTags;
            TagContainerAggregator capturedTargetTags = spec.CapturedTargetTags;
            var evaluationParameters = new AggregatorEvaluateParameters(capturedSourceTags.GetAggregatedTags(), capturedTargetTags.GetAggregatedTags());

            float result;
            parameters.AttemptCalculateCapturedAttributeMagnitude(HealthDef, evaluationParameters, out float health);
            parameters.AttemptCalculateCapturedAttributeMagnitude(StaminaDef, evaluationParameters, out float stamina);

            result = health + stamina;
            result = result * 0.01f + SpeedBonus;

            Debug.Log($"{health} * {stamina} * 0.01 + {SpeedBonus} = {result}");

            output.AddOutputModifier(CharacterAttributeSet.SpeedAttribute, result, GameplayModifierOperation.AddBase);
        }
    }
}
