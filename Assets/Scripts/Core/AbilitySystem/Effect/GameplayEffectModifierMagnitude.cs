using System;
using System.Collections.Generic;
using Core.Common;
using UnityEngine;

namespace Core.AbilitySystem.Effect
{
    /// <summary>modifier 크기(magnitude)를 어떻게 정할지 — 계산 방식(<see cref="MagnitudeCalculationType"/>)과 방식별 값. GE Modifier와 Execution의 Calculation Modifier가 함께 쓴다.</summary>
    /// <remarks>UE: FGameplayEffectModifierMagnitude</remarks>
    [Serializable]
    public struct GameplayEffectModifierMagnitude
#if UNITY_EDITOR
        : IDataValidatable
#endif
    {
        [SerializeField] private MagnitudeCalculationType _magnitudeCalculationType;

        [ConditionalShow(nameof(_magnitudeCalculationType), MagnitudeCalculationType.ScalableFloat)]
        [SerializeField] private ScalableFloat _scalableFloatMagnitude;

        [ConditionalShow(nameof(_magnitudeCalculationType), MagnitudeCalculationType.AttributeBased)]
        [SerializeField] private AttributeBasedFloat _attributeBasedMagnitude;

        [ConditionalShow(nameof(_magnitudeCalculationType), MagnitudeCalculationType.CustomCalculationClass)]
        [SerializeField] private CustomCalculationBasedFloat _customMagnitude;

        [ConditionalShow(nameof(_magnitudeCalculationType), MagnitudeCalculationType.SetByCaller)]
        [SerializeField] private SetByCallerFloat _setByCallerMagnitude;

        public MagnitudeCalculationType MagnitudeCalculationType => _magnitudeCalculationType;

        public static GameplayEffectModifierMagnitude CreateDefault()
        {
            return new GameplayEffectModifierMagnitude
            {
                _attributeBasedMagnitude = new AttributeBasedFloat(),
                _customMagnitude = new CustomCalculationBasedFloat(),
            };
        }

        /// <remarks>UE: FGameplayEffectModifierMagnitude::GetCustomMagnitudeCalculationClass</remarks>
        public Type GetCustomMagnitudeCalculationClass()
        {
            if (_magnitudeCalculationType != MagnitudeCalculationType.CustomCalculationClass)
            {
                return null;
            }

            return _customMagnitude?.CalculationClassMagnitude;
        }

        /// <summary>최종 magnitude를 계산한다 — ScalableFloat이면 spec 레벨의 값, AttributeBased면 spec 캡처값, CustomCalculationClass면 계산 클래스가 낸 값, SetByCaller면 spec에 태그로 넣은 값. 캡처(Source 생성 시·Target 적용 시) 이후에 호출해야 한다.</summary>
        /// <param name="warnIfSetByCallerFail">SetByCaller 값이 없을 때 에러를 남길지.</param>
        /// <param name="defaultSetByCaller">SetByCaller 값이 없을 때 쓸 값.</param>
        /// <remarks>UE: FGameplayEffectModifierMagnitude::AttemptCalculateMagnitude</remarks>
        public bool AttemptCalculateMagnitude(GameplayEffectSpec spec, out float outCalculatedMagnitude, bool warnIfSetByCallerFail = true, float defaultSetByCaller = 0f)
        {
            bool bCanCalc = CanCalculateMagnitude(spec);

            if (bCanCalc)
            {
                switch (_magnitudeCalculationType)
                {
                    case MagnitudeCalculationType.ScalableFloat:
                    {
                        outCalculatedMagnitude = _scalableFloatMagnitude.GetValueAtLevel(spec.Level, spec.Definition.name);
                        break;
                    }

                    case MagnitudeCalculationType.AttributeBased:
                    {
                        outCalculatedMagnitude = _attributeBasedMagnitude.Evaluate(spec);
                        break;
                    }

                    // 값이 없어도 계산 성공으로 둔다 — 없다는 에러는 Spec 조회가 남기고, 기본값이 그대로 magnitude가 된다
                    case MagnitudeCalculationType.SetByCaller:
                    {
                        outCalculatedMagnitude = spec.GetSetByCallerMagnitude(_setByCallerMagnitude.DataTag, warnIfSetByCallerFail, defaultSetByCaller);
                        break;
                    }

                    case MagnitudeCalculationType.CustomCalculationClass:
                    {
                        // 클래스가 없거나 추상이면 공유 인스턴스를 만들 수 없어 계산하지 못한다
                        if (GameplayEffectCalculation.GetDefaultObject<GameplayModMagnitudeCalculation>(GetCustomMagnitudeCalculationClass()) != null)
                        {
                            outCalculatedMagnitude = _customMagnitude.CalculateMagnitude(spec);
                        }
                        else
                        {
                            outCalculatedMagnitude = 0;
                            bCanCalc = false;
                        }

                        break;
                    }

                    default:
                    {
                        outCalculatedMagnitude = 0;
                        break;
                    }
                }
            }
            else
            {
                outCalculatedMagnitude = 0f;
            }

            return bCanCalc;
        }

        /// <remarks>UE: FGameplayEffectModifierMagnitude::CanCalculateMagnitude</remarks>
        public bool CanCalculateMagnitude(GameplayEffectSpec spec)
        {
            List<GameplayEffectAttributeCaptureDefinition> reqCaptureDefs = GetAttributeCaptureDefinitions();

            return spec.HasValidCapturedAttributes(reqCaptureDefs);
        }

        /// <summary>바뀐 aggregator가 이 magnitude의 non-snapshot 캡처 대상이면 다시 계산한다.</summary>
        /// <remarks>UE: FGameplayEffectModifierMagnitude::AttemptRecalculateMagnitudeFromDependentAggregatorChange</remarks>
        public bool AttemptRecalculateMagnitudeFromDependentAggregatorChange(GameplayEffectSpec gameplayEffectSpec, AttributeAggregator changedAggregator, out float outCalculatedMagnitude)
        {
            List<GameplayEffectAttributeCaptureDefinition> reqCaptureDefs = GetAttributeCaptureDefinitions();
            outCalculatedMagnitude = 0;

            foreach (GameplayEffectAttributeCaptureDefinition captureDef in reqCaptureDefs)
            {
                if (!captureDef.Snapshot)
                {
                    GameplayEffectAttributeCaptureSpec capturedSpec = gameplayEffectSpec.CapturedRelevantAttributes.FindCaptureSpecByDefinition(captureDef, true);
                    if (capturedSpec.IsValid && capturedSpec.ShouldRefreshLinkedAggregator(changedAggregator))
                    {
                        return AttemptCalculateMagnitude(gameplayEffectSpec, out outCalculatedMagnitude);
                    }
                }
            }

            return false;
        }

        /// <summary>이 magnitude를 계산하는 데 필요한 캡처 정의들.</summary>
        /// <remarks>UE: FGameplayEffectModifierMagnitude::GetAttributeCaptureDefinitions</remarks>
        public List<GameplayEffectAttributeCaptureDefinition> GetAttributeCaptureDefinitions()
        {
            List<GameplayEffectAttributeCaptureDefinition> outCaptureDefinitions = new();
            switch (_magnitudeCalculationType)
            {
                case MagnitudeCalculationType.AttributeBased:
                {
                    outCaptureDefinitions.Add(_attributeBasedMagnitude.BackingAttribute);
                    break;
                }

                case MagnitudeCalculationType.CustomCalculationClass:
                {
                    var calculation = GameplayEffectCalculation.GetDefaultObject<GameplayModMagnitudeCalculation>(GetCustomMagnitudeCalculationClass());
                    if (calculation != null)
                    {
                        outCaptureDefinitions.AddRange(calculation.GetAttributeCaptureDefinitions());
                    }

                    break;
                }
            }

            return outCaptureDefinitions;
        }

#if UNITY_EDITOR
        /// <summary>고른 계산 방식의 설정을 검사해 문제를 <paramref name="context"/>에 넣는다.</summary>
        /// <remarks>UE: FGameplayEffectModifierMagnitude::IsDataValid</remarks>
        public DataValidationResult IsDataValid(DataValidationContext context, string pathName)
        {
            switch (_magnitudeCalculationType)
            {
                case MagnitudeCalculationType.ScalableFloat:
                {
                    return _scalableFloatMagnitude.IsDataValid(context, $"{pathName}.ScalableFloatMagnitude");
                }

                case MagnitudeCalculationType.AttributeBased:
                {
                    return _attributeBasedMagnitude?.IsDataValid(context, $"{pathName}.AttributeBasedMagnitude") ?? DataValidationResult.NotValidated;
                }

                case MagnitudeCalculationType.CustomCalculationClass:
                {
                    return _customMagnitude?.IsDataValid(context, $"{pathName}.CustomMagnitude") ?? DataValidationResult.NotValidated;
                }

                // 값을 넣었는지는 적용할 때만 알 수 있어, 키 태그만 검사한다
                case MagnitudeCalculationType.SetByCaller:
                {
                    return _setByCallerMagnitude.IsDataValid(context, $"{pathName}.SetByCallerMagnitude");
                }

                default:
                {
                    return DataValidationResult.Valid;
                }
            }
        }
#endif
    }
}
