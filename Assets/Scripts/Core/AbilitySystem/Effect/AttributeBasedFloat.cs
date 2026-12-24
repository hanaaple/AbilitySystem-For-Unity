using System;
using Core.Common;
using UnityEngine;

namespace Core.AbilitySystem.Effect
{
    /// <summary>AttributeBased Magnitude가 어트리뷰트를 캡처할 대상.</summary>
    public enum AttributeCaptureSource
    {
        Source,   // GE를 발동한 주체(Context.Instigator)의 어트리뷰트
        Target,   // GE를 받는 대상의 어트리뷰트
    }

    /// <summary>캡처할 어트리뷰트 값 종류.</summary>
    public enum AttributeCaptureValueType
    {
        CurrentValue,
        BaseValue,
    }

    /// <summary>
    /// 캡처한 어트리뷰트 값에서 magnitude를 유도하는 AttributeBased 계산 정의. 계산식: (capturedValue + preMultiplyAdditive) * coefficient + postMultiplyAdditive.
    /// class인 이유: Unity는 struct 필드 초기화값을 새 인스턴스에 반영하지 않지만 class는 반영해 <see cref="_coefficient"/> 기본값 1을 필드 초기화로 둘 수 있다(struct면 0이 되어 식 전체가 0).
    /// </summary>
    [Serializable]
    public class AttributeBasedFloat
#if UNITY_EDITOR
        : IDataValidatable
#endif
    {
        // 캡처 대상(어디서·무엇을·snapshot 여부). "무엇을 캡처하나"는 여기가, "어떻게 소비하나"(Base/Current)는 captureValueType가 담는다.
        [SerializeField] private GameplayEffectAttributeCaptureDefinition _backingAttribute;

        [SerializeField] private AttributeCaptureValueType _captureValueType;

        // 기본값 1 — 식이 (value + Pre) * coefficient + Post라 0이면 캡처값이 통째로 사라진다.
        [SerializeField] private ScalableFloat _coefficient = new(1f);
        [SerializeField] private ScalableFloat _preMultiplyAdditive;
        [SerializeField] private ScalableFloat _postMultiplyAdditive;

        /// <summary>캡처 대상 정의. <see cref="GameplayEffectSpec.SetupAttributeCaptureDefinitions"/>가 컨테이너에 등록하는 키.</summary>
        public GameplayEffectAttributeCaptureDefinition BackingAttribute => _backingAttribute;

        public AttributeCaptureValueType CaptureValueType => _captureValueType;
        public ScalableFloat Coefficient => _coefficient;
        public ScalableFloat PreMultiplyAdditive => _preMultiplyAdditive;
        public ScalableFloat PostMultiplyAdditive => _postMultiplyAdditive;

        /// <summary>
        /// 캡처값에서 최종 magnitude를 계산한다: (capturedValue + PreMultiplyAdditive) * Coefficient + PostMultiplyAdditive. 세 계수는 spec 레벨의 값. 캡처 이후에 호출해야 한다.
        /// 조회 실패 시 캡처값 0으로 계산하되 경고를 남긴다 — 0이 조용히 흘러 결과가 틀리는 걸 막기 위함.
        /// </summary>
        /// <remarks>UE: FAttributeBasedFloat::CalculateMagnitude</remarks>
        public float Evaluate(GameplayEffectSpec spec)
        {
            // 캡처한 어트리뷰트의 mod 자격은 이 Spec의 Source·Target 태그(액터 + Spec 태그)로 판정한다
            TagContainerAggregator capturedSourceTags = spec.CapturedSourceTags;
            TagContainerAggregator capturedTargetTags = spec.CapturedTargetTags;
            var evaluationParameters = new AggregatorEvaluateParameters(capturedSourceTags.GetAggregatedTags(), capturedTargetTags.GetAggregatedTags());

            GameplayEffectAttributeCaptureSpecContainer capturedRelevantAttributes = spec.CapturedRelevantAttributes;
            if (!capturedRelevantAttributes.TryGetCapturedValue(_backingAttribute, _captureValueType, evaluationParameters, out float capturedValue))
            {
                Debug.LogWarning($"[AttributeBased] 캡처값 조회 실패 — '{spec.Definition.name}'. 캡처값 0으로 계산한다(미등록·미캡처·무효 캡처).");
            }

            float level = spec.Level;
            string contextString = spec.Definition.name;
            float coefficient = _coefficient.GetValueAtLevel(level, contextString);
            float preMultiplyAdditive = _preMultiplyAdditive.GetValueAtLevel(level, contextString);
            float postMultiplyAdditive = _postMultiplyAdditive.GetValueAtLevel(level, contextString);
            return (capturedValue + preMultiplyAdditive) * coefficient + postMultiplyAdditive;
        }

#if UNITY_EDITOR
        /// <summary>캡처 대상 어트리뷰트와 계수들의 설정을 검사한다.</summary>
        /// <remarks>UE: FAttributeBasedFloat::IsDataValid</remarks>
        public DataValidationResult IsDataValid(DataValidationContext context, string pathName)
        {
            DataValidationResult result = _backingAttribute.IsDataValid(context, $"{pathName}.BackingAttribute");
            result = result.Combine(_coefficient.IsDataValid(context, $"{pathName}.Coefficient"));
            result = result.Combine(_preMultiplyAdditive.IsDataValid(context, $"{pathName}.PreMultiplyAdditive"));
            return result.Combine(_postMultiplyAdditive.IsDataValid(context, $"{pathName}.PostMultiplyAdditive"));
        }
#endif
    }
}
