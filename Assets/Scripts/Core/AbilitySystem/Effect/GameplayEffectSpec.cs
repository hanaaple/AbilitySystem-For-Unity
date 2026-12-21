using System.Collections.Generic;
using Core.AbilitySystem.Tag;
using UnityEngine;

namespace Core.AbilitySystem.Effect
{
    /// <summary>
    /// GameplayEffectAsset(에셋)의 런타임 인스턴스. 생성 시점에 각 Modifier를 GameplayModifierSpec으로 변환해 캐싱한다.
    /// </summary>
    public sealed class GameplayEffectSpec
    {
        // SetByCaller 값. 키는 정확히 같은 태그만 맞는다(부모 태그로 찾지 않음).
        private readonly Dictionary<GameplayTag, float> _setByCallerTagMagnitudes;

        // 잠그면 정의로 다시 계산한 지속 시간이 덮어쓰지 않는다
        private bool _durationLocked;

        public GameplayEffectAsset Definition { get; }
        public GameplayEffectContextHandle Context { get; private set; }
        public float Level { get; private set; }

        /// <summary>
        /// 이 Spec의 지속 시간(초). 정의의 <see cref="GameplayEffectAsset.DurationMagnitude"/>를 만들 때(Source 캡처 뒤)와 적용할 때(Target 캡처 뒤) 계산한다 — 계산하지 못하면 앞 값(처음엔 0)을 둔다.
        /// 적용 전에 <see cref="SetDuration"/>으로 바꿀 수 있다. Duration 타입에서만 쓰인다.
        /// </summary>
        /// <remarks>UE: FGameplayEffectSpec::Duration</remarks>
        public float Duration { get; private set; }

        // 컨테이너가 매 Tick 주기를 확인하므로, 매번 커브를 찾지 않게(행이 없으면 경고가 Tick마다 쌓인다) 레벨이 정해질 때 계산해 둔다
        /// <summary>이 Spec 레벨에서 계산한 주기(초). 0 이하면 주기 실행 없음.</summary>
        /// <remarks>UE: FGameplayEffectSpec::GetPeriod</remarks>
        public float Period { get; private set; }

        /// <summary>스택 수. 새 Spec은 1이고, 적용 전에 바꾸면 그만큼 한 번에 쌓인다. modifier magnitude는 이 수만큼 쌓아 적용한다.</summary>
        /// <remarks>UE: FGameplayEffectSpec::StackCount</remarks>
        public int StackCount { get; private set; } = 1;

        // 정의(Definition.Modifiers)와 평행한 슬롯 배열(Modifiers[i] ↔ Definition.Modifiers[i]).
        // 배열로 노출 — 라이브 재평가 시 슬롯 magnitude를 제자리 갱신해야 하는데 List·IReadOnlyList 인덱서는 값 타입 복사본을 돌려줘 안 먹는다. 배열 교체는 private set으로 막아 평행 인덱스를 지킨다.
        public GameplayModifierSpec[] Modifiers { get; private set; }

        /// <summary>이 GE 계산(AttributeBased·CustomCalculationClass·Execution)이 참조하는 캡처 어트리뷰트 묶음. 생성 시 Source, 적용 시 Target을 캡처.</summary>
        public GameplayEffectAttributeCaptureSpecContainer CapturedRelevantAttributes { get; private set; }

        /// <summary>Source 태그. 액터 태그는 생성 시 Instigator에서 캡처한다.</summary>
        /// <remarks>UE: FGameplayEffectSpec::CapturedSourceTags</remarks>
        public TagContainerAggregator CapturedSourceTags { get; private set; } = new();

        /// <summary>Target 태그. 액터 태그는 적용·실행 때마다 대상에서 다시 캡처한다.</summary>
        /// <remarks>UE: FGameplayEffectSpec::CapturedTargetTags</remarks>
        public TagContainerAggregator CapturedTargetTags { get; private set; } = new();

        public GameplayEffectSpec(GameplayEffectAsset definition, GameplayEffectContextHandle context = default, float level = 1f)
        {
            Definition = definition;
            Context = context;
            Level = level;
            Period = EvaluatePeriod(definition, level);
            _setByCallerTagMagnitudes = new Dictionary<GameplayTag, float>();

            Initialize();
        }

        /// <summary>
        /// 다른 GE를 따라 거는 Spec. 컨텍스트는 복제하고, Source 태그는 원래 Spec 것에서 원래 GE의 Asset Tags만 빼서 잇고, 레벨·SetByCaller 값은 그대로 받는다.
        /// </summary>
        /// <remarks>UE: FGameplayEffectSpec::InitializeFromLinkedSpec</remarks>
        public GameplayEffectSpec(GameplayEffectAsset definition, GameplayEffectSpec linkedSpec)
        {
            Definition = definition;
            Context = linkedSpec.Context.Duplicate();
            Level = linkedSpec.Level;
            Period = EvaluatePeriod(definition, Level);
            _setByCallerTagMagnitudes = new Dictionary<GameplayTag, float>(linkedSpec._setByCallerTagMagnitudes);

            CapturedSourceTags = new TagContainerAggregator(linkedSpec.CapturedSourceTags);
            GameplayTagContainer specTags = CapturedSourceTags.GetSpecTags();
            specTags.RemoveTags(linkedSpec.Definition.GetAssetTags());

            Initialize();
        }

        /// <summary>
        /// 적용 시점에 대상별로 복제하는 복사 생성자 — <see cref="Initialize"/>를 재실행하지 않고(Source 재캡처 없음) 상태만 옮긴다.
        /// 복사 심도: Definition은 공유(불변), Context·Level·Duration(잠금 포함)은 값 복사, Modifiers는 배열 값 복사(struct 슬롯이라 독립),
        /// CapturedRelevantAttributes·CapturedSourceTags·CapturedTargetTags·SetByCaller 값은 깊은 복사 — 대상별 target 캡처와 활성 GE의 SetByCaller 갱신이 서로 덮어쓰지 않게.
        /// </summary>
        private GameplayEffectSpec(GameplayEffectSpec other)
        {
            Definition = other.Definition;
            Context = other.Context;
            Level = other.Level;
            Duration = other.Duration;
            _durationLocked = other._durationLocked;
            Period = other.Period;
            StackCount = other.StackCount;
            _setByCallerTagMagnitudes = new Dictionary<GameplayTag, float>(other._setByCallerTagMagnitudes);

            // struct 슬롯 배열이라 Clone()=값 복사=독립. magnitude는 target 캡처 후 CalculateModifierMagnitudes가 다시 채운다.
            Modifiers = (GameplayModifierSpec[])other.Modifiers.Clone();
            CapturedRelevantAttributes = other.CapturedRelevantAttributes.Clone();
            CapturedSourceTags = new TagContainerAggregator(other.CapturedSourceTags);
            CapturedTargetTags = new TagContainerAggregator(other.CapturedTargetTags);
        }

        /// <summary>적용 시점에 대상별로 복제해 target 캡처가 섞이지 않게 하는 독립 복사본. <see cref="CaptureAttributeDataFromTarget"/> 전에 호출.</summary>
        public GameplayEffectSpec Clone()
        {
            return new GameplayEffectSpec(this);
        }

        /// <summary>
        /// 지속 시간을 바꾼다. 적용 전에 불러야 활성 GE에 반영된다. 이미 잠겼으면 무시한다.
        /// </summary>
        /// <param name="lockDuration">true면 잠근다 — 적용 때 정의로 다시 계산한 값이 이 값을 덮어쓰지 않는다. 호출측이 정한 길이를 지키려면 true.</param>
        /// <remarks>UE: FGameplayEffectSpec::SetDuration</remarks>
        public void SetDuration(float newDuration, bool lockDuration)
        {
            if (_durationLocked)
            {
                return;
            }

            Duration = Mathf.Max(0f, newDuration);
            _durationLocked = lockDuration;
        }

        /// <summary>적용 때 확정한 지속 시간(남은 시간 더하기·최대 지속 시간 자르기 뒤)을 잠금과 상관없이 넣는다. 활성 GE의 만료가 이 값으로 정해진다.</summary>
        internal void SetFinalDuration(float finalDuration)
        {
            Duration = Mathf.Max(0f, finalDuration);
        }

        /// <summary>
        /// GE 정의의 지속 시간을 이 Spec(레벨·캡처·SetByCaller)으로 계산한다. Infinite면 <see cref="GameplayEffectConstants.InfiniteDuration"/>, Instant면 0.
        /// SetByCaller 값이 없으면 에러 없이 1을 쓴다(UE와 같음). 필요한 캡처가 없으면 false.
        /// </summary>
        /// <remarks>UE: FGameplayEffectSpec::AttemptCalculateDurationFromDef</remarks>
        public bool AttemptCalculateDurationFromDef(out float outDefDuration)
        {
            return AttemptCalculateDurationRelatedMagnitude(Definition.DurationMagnitude, out outDefDuration);
        }

        /// <summary>
        /// GE 정의의 최대 지속 시간을 이 Spec(레벨·캡처·SetByCaller)으로 계산한다. Infinite면 <see cref="GameplayEffectConstants.InfiniteDuration"/>, Instant면 0.
        /// SetByCaller 값이 없으면 에러 없이 1을 쓴다(UE와 같음). 필요한 캡처가 없으면 false.
        /// </summary>
        /// <remarks>UE: FGameplayEffectSpec::AttemptCalculateMaxDurationFromDef</remarks>
        public bool AttemptCalculateMaxDurationFromDef(out float outDefMaxDuration)
        {
            return AttemptCalculateDurationRelatedMagnitude(Definition.MaxDurationMagnitude, out outDefMaxDuration);
        }

        /// <summary>스택 수를 바꾼다. 활성 GE의 스택 수는 컨테이너가 바꾼다.</summary>
        /// <remarks>UE: FGameplayEffectSpec::SetStackCount</remarks>
        public void SetStackCount(int newStackCount)
        {
            StackCount = newStackCount;
        }

        /// <summary>
        /// i번 modifier magnitude — aggregator에 거는 값·실행하는 값이다. GE가 <see cref="GameplayEffectAsset.FactorInStackCount"/>면 스택 수만큼 쌓고, 아니면 한 스택 값(<see cref="Modifiers"/>) 그대로.
        /// </summary>
        /// <remarks>UE: FGameplayEffectSpec::GetModifierMagnitude</remarks>
        public float GetModifierMagnitude(int modifierIndex)
        {
            float singleEvaluatedMagnitude = Modifiers[modifierIndex].EvaluatedMagnitude;
            if (!Definition.FactorInStackCount)
            {
                return singleEvaluatedMagnitude;
            }

            GameplayModifier modifier = Definition.Modifiers[modifierIndex];
            return GameplayEffectUtilities.ComputeStackedModifierMagnitude(singleEvaluatedMagnitude, StackCount, modifier.Operation);
        }

        /// <summary>컨텍스트를 바꾼다. 대상마다 <see cref="GameplayEffectContextHandle.Duplicate"/>한 컨텍스트를 끼워 피격 정보를 따로 담을 때 쓴다.</summary>
        /// <remarks>
        /// UE: FGameplayEffectSpec::SetContext. UE는 기본으로 Source 액터 태그를 새 컨텍스트에서 다시 캡처하지만,
        /// 여기선 다시 캡처하지 않는다 — 복제한 컨텍스트는 Instigator가 같아 결과가 같고, 생성 시점의 태그를 지킨다.
        /// </remarks>
        public void SetContext(GameplayEffectContextHandle newContext)
        {
            Context = newContext;
        }

        /// <summary>SetByCaller 값을 넣는다. 적용 전에 넣어야 magnitude에 반영된다 — 활성 GE의 값은 ASC의 UpdateActiveGameplayEffectSetByCallerMagnitude로 바꾼다. 무효 태그는 무시한다.</summary>
        /// <remarks>UE: FGameplayEffectSpec::SetSetByCallerMagnitude</remarks>
        public void SetSetByCallerMagnitude(GameplayTag dataTag, float magnitude)
        {
            if (dataTag.IsValid())
            {
                _setByCallerTagMagnitudes[dataTag] = magnitude;
            }
        }

        /// <summary>SetByCaller 값을 합친다. 이미 넣은 태그는 덮어쓰지 않는다.</summary>
        /// <remarks>UE: FGameplayEffectSpec::MergeSetByCallerMagnitudes</remarks>
        public void MergeSetByCallerMagnitudes(IReadOnlyDictionary<GameplayTag, float> magnitudes)
        {
            foreach (KeyValuePair<GameplayTag, float> pair in magnitudes)
            {
                _setByCallerTagMagnitudes.TryAdd(pair.Key, pair.Value);
            }
        }

        /// <summary>SetByCaller 값을 꺼낸다. 넣지 않은 태그면 <paramref name="defaultIfNotFound"/>를 돌려주고, <paramref name="warnIfNotFound"/>면 에러를 남긴다.</summary>
        /// <remarks>UE: FGameplayEffectSpec::GetSetByCallerMagnitude</remarks>
        public float GetSetByCallerMagnitude(GameplayTag dataTag, bool warnIfNotFound = true, float defaultIfNotFound = 0f)
        {
            if (dataTag.IsValid() && _setByCallerTagMagnitudes.TryGetValue(dataTag, out float magnitude))
            {
                return magnitude;
            }

            if (warnIfNotFound)
            {
                Debug.LogError($"[GESpec] '{Definition.name}'에 SetByCaller 값 '{dataTag}'이 설정되지 않았다 — {defaultIfNotFound}을 쓴다.");
            }

            return defaultIfNotFound;
        }

        /// <summary>레벨과 그 레벨의 주기를 바꾼다. magnitude 재계산은 호출부가 한다.</summary>
        /// <remarks>
        /// UE: FGameplayEffectSpec::SetLevel. UE는 여기서 지속 시간도 다시 계산하지만 만료 타이머는 그대로라 실제 만료 시각은 안 바뀐다.
        /// 여기선 만료를 Spec 지속 시간으로 판정하므로 다시 계산하지 않는다 — 걸려 있는 GE의 레벨을 바꿔도 만료 시각은 UE처럼 그대로다.
        /// </remarks>
        internal void SetLevel(float level)
        {
            Level = level;
            Period = EvaluatePeriod(Definition, level);
        }

        /// <summary>
        /// 각 슬롯 magnitude를 현재 캡처 기준으로 제자리 재계산한다. AttributeBased가 캡처값에 의존하므로
        /// 적용 때 Target 캡처 직후 부르고, 주기 실행마다 컨테이너도 부른다(non-snapshot 캡처가 지금 값을 따르게). 슬롯 배열은 <see cref="BuildModifierSpecs"/>가 준비.
        /// </summary>
        /// <remarks>UE: FGameplayEffectSpec::CalculateModifierMagnitudes</remarks>
        internal void CalculateModifierMagnitudes()
        {
            for (int i = 0; i < Modifiers.Length; i++)
            {
                GameplayModifier modifier = Definition.Modifiers[i];
                GameplayEffectModifierMagnitude modifierMagnitude = modifier.ModifierMagnitude;
                if (modifierMagnitude.AttemptCalculateMagnitude(this, out float evaluatedMagnitude))
                {
                    Modifiers[i].EvaluatedMagnitude = evaluatedMagnitude;
                }
                else
                {
                    Modifiers[i].EvaluatedMagnitude = 0;
                    Debug.LogWarning($"[GESpec] '{Definition.name}'의 {i}번 modifier magnitude Calculation Failed - falling back to 0.");
                }
            }
        }

        /// <summary>이 Spec이 대상에게 부여하는 태그(GE 에셋의 Granted Tags)를 <paramref name="outContainer"/>에 더한다.</summary>
        /// <remarks>UE: FGameplayEffectSpec::GetAllGrantedTags</remarks>
        public void GetAllGrantedTags(GameplayTagContainer outContainer)
        {
            // TODO Spec 동적 Granted Tags(DynamicGrantedTags)가 생기면 여기서 함께 더한다.
            outContainer.AppendTags(Definition.GetGrantedTags());
        }

        /// <summary>이 Spec의 Asset Tags(GE 에셋의 태그)를 <paramref name="outContainer"/>에 더한다.</summary>
        /// <remarks>UE: FGameplayEffectSpec::GetAllAssetTags</remarks>
        public void GetAllAssetTags(GameplayTagContainer outContainer)
        {
            // TODO Spec 동적 Asset Tags(DynamicAssetTags)가 생기면 여기서 함께 더한다.
            outContainer.AppendTags(Definition.GetAssetTags());
        }

        /// <summary>Source 액터 태그를 Instigator의 지금 소유 태그로 다시 채운다.</summary>
        /// <remarks>UE: FGameplayEffectSpec::RecaptureSourceActorTags</remarks>
        public void RecaptureSourceActorTags()
        {
            GameplayTagContainer actorTags = CapturedSourceTags.GetActorTags();
            GameplayTagContainer specTags = CapturedSourceTags.GetSpecTags();
            actorTags.Reset();
            Context.GetOwnedGameplayTags(actorTags, specTags);
        }

        /// <summary>
        /// 적용 시점에 Target 어트리뷰트를 대상 ASC로 캡처한다. 호출부가 대상별 <see cref="Clone"/> 복사본에 부르므로 섞이지 않는다.
        /// 캡처 직후 <see cref="CalculateModifierMagnitudes"/>로 재계산 — AttributeBased modifier가 최신 대상 값을 반영하게.
        /// </summary>
        public void CaptureAttributeDataFromTarget(AbilitySystemComponent target)
        {
            CapturedRelevantAttributes.CaptureAttributes(target, AttributeCaptureSource.Target);
            CalculateModifierMagnitudes();
        }

        public bool HasValidCapturedAttributes(IReadOnlyList<GameplayEffectAttributeCaptureDefinition> reqCaptureDefs)
        {
            return CapturedRelevantAttributes.HasValidCapturedAttributes(reqCaptureDefs);
        }

        /// <summary>멤버 세팅 후 초기화 — Modifier 슬롯 준비와 어트리뷰트 캡처. 생성자가 확정한 Definition·Context·Level에 의존.</summary>
        private void Initialize()
        {
            BuildModifierSpecs();

            // 캡처: 필요한 캡처 정의를 컨테이너에 모으고 Source를 즉시 캡처. Target은 아직 미정이라 적용 시점에 캡처한다.
            CapturedRelevantAttributes = new GameplayEffectAttributeCaptureSpecContainer();
            SetupAttributeCaptureDefinitions();

            GameplayTagContainer specTags = CapturedSourceTags.GetSpecTags();
            specTags.AppendTags(Definition.GetAssetTags());

            CaptureDataFromSource();

            // magnitude는 여기서 계산하지 않는다 — Target이 아직 없어 Target 캡처 AttributeBased가 실패한다. 적용 때 Target 캡처 직후 계산한다.
        }

        /// <summary>
        /// 정의와 같은 개수·인덱스로 빈 magnitude 슬롯 배열을 준비하고, 대상 어트리뷰트가 무효인 정의는 경고한다.
        /// 무효도 빼지 않는다 — 빼면 인덱스가 밀려 정의 대응이 깨진다. 값은 <see cref="CalculateModifierMagnitudes"/>가 채운다.
        /// </summary>
        private void BuildModifierSpecs()
        {
            IReadOnlyList<GameplayModifier> defs = Definition.Modifiers;
            Modifiers = new GameplayModifierSpec[defs.Count];
            for (int i = 0; i < defs.Count; i++)
            {
                if (!defs[i].ToResolvedAttribute().IsValid)
                {
                    Debug.LogWarning($"[GESpec] GameplayAttributeHandle 해석 실패 — '{Definition.name}' 의 {i}번 modifier는 적용 시 반영되지 않는다.");
                }
            }
        }

        /// <summary>
        /// 이 GE 계산이 필요로 하는 캡처 정의를 컨테이너에 등록한다 — ⓪ 지속 시간·최대 지속 시간 magnitude가 쓰는 캡처, ① modifier magnitude가 쓰는 캡처(AttributeBased의 backing·계산 클래스의 캡처),
        /// ② 각 Execution 계산 클래스가 선언한 캡처, ③ Calculation Modifier magnitude가 쓰는 캡처. 계산 클래스를 해석하지 못한 Execution은 실행되지 않으므로 ②③ 모두 건너뛴다.
        /// </summary>
        /// <remarks>UE: FGameplayEffectSpec::SetupAttributeCaptureDefinitions</remarks>
        private void SetupAttributeCaptureDefinitions()
        {
            // ⓪ 지속 시간·최대 지속 시간 magnitude가 쓰는 캡처 정의.
            GameplayEffectModifierMagnitude durationMagnitude = Definition.DurationMagnitude;
            foreach (GameplayEffectAttributeCaptureDefinition definition in durationMagnitude.GetAttributeCaptureDefinitions())
            {
                CapturedRelevantAttributes.AddCaptureDefinition(definition);
            }

            GameplayEffectModifierMagnitude maxDurationMagnitude = Definition.MaxDurationMagnitude;
            foreach (GameplayEffectAttributeCaptureDefinition definition in maxDurationMagnitude.GetAttributeCaptureDefinitions())
            {
                CapturedRelevantAttributes.AddCaptureDefinition(definition);
            }

            // ① modifier magnitude가 쓰는 캡처 정의.
            foreach (GameplayModifier modifier in Definition.Modifiers)
            {
                GameplayEffectModifierMagnitude modifierMagnitude = modifier.ModifierMagnitude;
                foreach (GameplayEffectAttributeCaptureDefinition definition in modifierMagnitude.GetAttributeCaptureDefinitions())
                {
                    CapturedRelevantAttributes.AddCaptureDefinition(definition);
                }
            }

            IReadOnlyList<GameplayEffectExecutionDefinition> executionDefinitions = Definition.Executions;
            for (int i = 0; i < executionDefinitions.Count; i++)
            {
                GameplayEffectExecutionDefinition executionDefinition = executionDefinitions[i];
                var execution = GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(executionDefinition.CalculationClass);
                if (execution == null)
                {
                    // 빈칸은 UE처럼 조용히 건너뛴다. 해석 실패 경고는 정의마다 한 번(어느 클래스인지)이라, 어느 GE인지는 여기서 남긴다
                    if (executionDefinition.HasCalculationClassName)
                    {
                        Debug.LogWarning($"[GESpec] '{Definition.name}'의 {i}번 Execution은 계산 클래스가 해석되지 않았거나 추상이라 실행하지 않는다.");
                    }

                    continue;
                }

                // ② Execution 계산 클래스가 선언한 캡처 정의.
                foreach (GameplayEffectAttributeCaptureDefinition definition in execution.GetAttributeCaptureDefinitions())
                {
                    CapturedRelevantAttributes.AddCaptureDefinition(definition);
                }

                // ③ Calculation Modifier magnitude가 쓰는 캡처 정의.
                foreach (GameplayEffectExecutionScopedModifierInfo scopedModifier in executionDefinition.CalculationModifiers)
                {
                    GameplayEffectModifierMagnitude modifierMagnitude = scopedModifier.ModifierMagnitude;
                    foreach (GameplayEffectAttributeCaptureDefinition definition in modifierMagnitude.GetAttributeCaptureDefinitions())
                    {
                        CapturedRelevantAttributes.AddCaptureDefinition(definition);
                    }
                }
            }
        }

        /// <summary>지속 시간 관련 magnitude를 계산한다 — Duration 타입만 계산하고, SetByCaller 값이 없으면 에러 없이 1(즉시 GE로 취급되지 않게, UE와 같음).</summary>
        /// <remarks>UE: FGameplayEffectSpec::AttemptCalculateDurationRelatedMagnitude</remarks>
        private bool AttemptCalculateDurationRelatedMagnitude(GameplayEffectModifierMagnitude magnitudeDef, out float outDurationValue)
        {
            switch (Definition.Type)
            {
                case GameplayEffectType.Infinite:
                {
                    outDurationValue = GameplayEffectConstants.InfiniteDuration;
                    return true;
                }
                case GameplayEffectType.Instant:
                {
                    outDurationValue = 0f;
                    return true;
                }
                default:
                {
                    return magnitudeDef.AttemptCalculateMagnitude(this, out outDurationValue, false, 1f);
                }
            }
        }

        /// <summary>
        /// Source(발동 주체)의 태그·어트리뷰트를 spec 생성 시 1회 캡처하고, 그 캡처로 지속 시간을 계산한다.
        /// Source ASC는 Context.Instigator — 없으면 어트리뷰트 캡처가 무효 표시되고 태그는 빈다.
        /// </summary>
        /// <remarks>UE: FGameplayEffectSpec::CaptureDataFromSource</remarks>
        private void CaptureDataFromSource()
        {
            RecaptureSourceActorTags();
            CapturedRelevantAttributes.CaptureAttributes(Context.GetInstigator(), AttributeCaptureSource.Source);

            // Target 캡처가 필요한 지속 시간은 여기선 계산하지 못해 적용 때 계산한다
            if (AttemptCalculateDurationFromDef(out float defDuration))
            {
                SetDuration(defDuration, false);
            }
        }

        private static float EvaluatePeriod(GameplayEffectAsset definition, float level)
        {
            ScalableFloat period = definition.Period;
            return period.GetValueAtLevel(level, definition.name);
        }
    }
}
