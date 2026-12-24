using System;
using System.Collections.Generic;
using Core.AbilitySystem.Tag;
using Core.Common;
using UnityEngine;


namespace Core.AbilitySystem.Effect
{

    /// <summary>GE의 정적 정의(무엇을·얼마나·어떻게 적용할지)를 담는 데이터 에셋. 런타임 적용 시 이 에셋으로부터 <see cref="GameplayEffectSpec"/>이 만들어진다.</summary>
    [CreateAssetMenu(menuName = "Ability System/Gameplay Effect", fileName = "GE_New")]
    public sealed class GameplayEffectAsset : ScriptableObject
#if UNITY_EDITOR
        , IDataValidatable
#endif
    {
        // 커브가 걸리면 레벨마다 주기가 달라 에디터에서 정할 수 없으므로, 주기 설정의 표시 여부는 Value로만 판단한다
        private const string PeriodValuePath = nameof(_period) + "._value";

        [Tooltip("이 GE가 무엇을 하는지 적는 메모. 동작에는 쓰이지 않는다.")]
        [TextArea(2, 6)] [SerializeField] private string _description;

        [Header("Duration Policy")]
        [InspectorLabel("Effect Type")] [Indent] [SerializeField] private GameplayEffectType _type;

        [ConditionalShow(nameof(_type), GameplayEffectType.Duration)]
        [Tooltip("지속 시간(초). 걸 때 Spec의 레벨·SetByCaller·캡처로 계산한다 — SetByCaller 값이 없으면 1.")]
        [InspectorLabel("Duration")] [Indent] [SerializeField] private GameplayEffectModifierMagnitude _durationMagnitude = GameplayEffectModifierMagnitude.CreateDefault();

        [ConditionalShow(nameof(_type), GameplayEffectType.Duration)]
        [Tooltip("지속 시간 상한(초). 0 이하면 제한 없음. 스택 지속 시간 연장(ExtendDuration)으로 늘어난 시간도 이 값에서 자른다.")]
        [InspectorLabel("Max Duration")] [Indent] [SerializeField] private GameplayEffectModifierMagnitude _maxDurationMagnitude = GameplayEffectModifierMagnitude.CreateDefault();

        [ConditionalShow(nameof(_type), ConditionalOp.NotEqual, GameplayEffectType.Instant)]
        [Tooltip("GE 레벨에서 계산한 값이 0 이하면 주기 실행 없음. 0 초과면 해당 간격마다 반복 적용.")]
        [InspectorLabel("Period (s)")] [Indent] [SerializeField] private ScalableFloat _period;

        [ConditionalShow(nameof(_type), ConditionalOp.NotEqual, GameplayEffectType.Instant)] [ConditionalShow(PeriodValuePath, ConditionalOp.Greater, 0f)]
        [Tooltip("true면 적용 즉시 1회 실행 후 주기마다 실행. false면 첫 주기 이후부터 실행.")]
        [InspectorLabel("Execute on Application")] [Indent(2)] [SerializeField] private bool _executePeriodicEffectOnApplication = true;

        // Instant는 활성 GE로 남지 않아 합칠 대상이 없다. 묶음 제목까지 함께 숨도록 [Header] 대신 [SectionHeader]를 쓴다.
        [ConditionalShow(nameof(_type), ConditionalOp.NotEqual, GameplayEffectType.Instant)] [SectionHeader("Stacking")]
        [Tooltip("같은 GE가 다시 걸릴 때 기존 활성 GE에 합칠지. 합치면 새로 만들지 않고 스택 수를 더하며 아래 정책대로 갱신한다.")]
        [Indent] [SerializeField] private GameplayEffectStackingType _stackingType;

        [ConditionalShow(nameof(_type), ConditionalOp.NotEqual, GameplayEffectType.Instant)] [ConditionalShow(nameof(_stackingType), ConditionalOp.NotEqual, GameplayEffectStackingType.None)]
        [Tooltip("스택 수 상한. 0 이하면 상한 없음.")]
        [Indent] [SerializeField] private int _stackLimitCount;

        [ConditionalShow(nameof(_type), ConditionalOp.NotEqual, GameplayEffectType.Instant)] [ConditionalShow(nameof(_stackingType), ConditionalOp.NotEqual, GameplayEffectStackingType.None)]
        [InspectorLabel("Duration Refresh")] [Indent] [SerializeField] private GameplayEffectStackingDurationPolicy _stackDurationRefreshPolicy;

        [ConditionalShow(nameof(_type), ConditionalOp.NotEqual, GameplayEffectType.Instant)] [ConditionalShow(nameof(_stackingType), ConditionalOp.NotEqual, GameplayEffectStackingType.None)] [ConditionalShow(PeriodValuePath, ConditionalOp.Greater, 0f)]
        [InspectorLabel("Period Reset")] [Indent] [SerializeField] private GameplayEffectStackingPeriodPolicy _stackPeriodResetPolicy;

        // 만료가 있는 건 Duration뿐이다.
        [ConditionalShow(nameof(_type), GameplayEffectType.Duration)] [ConditionalShow(nameof(_stackingType), ConditionalOp.NotEqual, GameplayEffectStackingType.None)]
        [Tooltip("지속 시간이 끝났을 때. ClearEntireStack은 제거, RemoveSingleStackAndRefreshDuration은 스택 하나를 빼고 지속 시간을 다시 시작(마지막 스택이면 제거), RefreshDuration은 제거하지 않고 지속 시간을 다시 시작한다(사실상 무한).")]
        [InspectorLabel("Expiration")] [Indent] [SerializeField] private GameplayEffectStackingExpirationPolicy _stackExpirationPolicy;

        [ConditionalShow(nameof(_type), ConditionalOp.NotEqual, GameplayEffectType.Instant)] [ConditionalShow(nameof(_stackingType), ConditionalOp.NotEqual, GameplayEffectStackingType.None)]
        [Tooltip("true면 modifier magnitude를 스택 수만큼 쌓는다. false면 스택이 몇이든 한 스택 값. Execution 출력은 Execution이 정한다.")]
        [InspectorLabel("Factor In Stack Count")] [Indent] [SerializeField] private bool _factorInStackCount = true;

        [ConditionalShow(nameof(_type), ConditionalOp.NotEqual, GameplayEffectType.Instant)] [ConditionalShow(nameof(_stackingType), ConditionalOp.NotEqual, GameplayEffectStackingType.None)]
        [Tooltip("스택이 상한을 넘을 때 대상에게 거는 GE. 새 적용이 거부돼도 건다.")]
        [Indent] [SerializeField] private List<GameplayEffectAsset> _overflowEffects = new();

        [ConditionalShow(nameof(_type), ConditionalOp.NotEqual, GameplayEffectType.Instant)] [ConditionalShow(nameof(_stackingType), ConditionalOp.NotEqual, GameplayEffectStackingType.None)]
        [Tooltip("true면 상한에서 다시 걸 때 거부한다 — 지속 시간·Spec 갱신이 없다.")]
        [Indent] [SerializeField] private bool _denyOverflowApplication;

        [ConditionalShow(nameof(_type), ConditionalOp.NotEqual, GameplayEffectType.Instant)] [ConditionalShow(nameof(_stackingType), ConditionalOp.NotEqual, GameplayEffectStackingType.None)] [ConditionalShow(nameof(_denyOverflowApplication))]
        [Tooltip("true면 거부하면서 기존 GE도 지운다.")]
        [Indent] [SerializeField] private bool _clearStackOnOverflow;

        [SerializeField] private List<GameplayModifier> _modifiers;

        [SerializeField] private List<GameplayEffectExecutionDefinition> _executions = new();

        // Component 종류마다 타입이 달라 SerializeReference로 담는다.
        [SerializeReference] private List<GameplayEffectComponent> _gameplayEffectComponents = new();

        // 설정값이 아니라 GE Component가 채우는 캐시 — 직렬화하지 않고 OnGameplayEffectChanged에서 다시 만든다.
        private readonly GameplayTagContainer _cachedAssetTags = new();
        private readonly GameplayTagContainer _cachedGrantedTags = new();

        // TODO Gameplay Cue

        public GameplayEffectType Type => _type;

        /// <summary>지속 시간(초)을 정하는 magnitude. Spec을 만들 때와 적용할 때 Spec으로 계산한다.</summary>
        /// <remarks>UE: UGameplayEffect::DurationMagnitude</remarks>
        public GameplayEffectModifierMagnitude DurationMagnitude => _durationMagnitude;

        /// <summary>지속 시간 상한(초)을 정하는 magnitude. 적용 때 Spec으로 계산하며 0 이하면 제한 없음.</summary>
        /// <remarks>UE: UGameplayEffect::MaxDurationMagnitude</remarks>
        public GameplayEffectModifierMagnitude MaxDurationMagnitude => _maxDurationMagnitude;

        /// <summary>레벨별 주기 정의. 실제 주기는 Spec 레벨로 계산한 <see cref="GameplayEffectSpec.Period"/>를 쓴다.</summary>
        /// <remarks>UE: UGameplayEffect::Period</remarks>
        public ScalableFloat Period => _period;
        public bool ExecutePeriodicEffectOnApplication => _executePeriodicEffectOnApplication;

        /// <remarks>UE: UGameplayEffect::StackingType</remarks>
        public GameplayEffectStackingType StackingType => _stackingType;

        /// <remarks>UE: UGameplayEffect::GetStackLimitCount</remarks>
        public int StackLimitCount => _stackLimitCount;

        /// <remarks>UE: UGameplayEffect::StackDurationRefreshPolicy</remarks>
        public GameplayEffectStackingDurationPolicy StackDurationRefreshPolicy => _stackDurationRefreshPolicy;

        /// <remarks>UE: UGameplayEffect::StackPeriodResetPolicy</remarks>
        public GameplayEffectStackingPeriodPolicy StackPeriodResetPolicy => _stackPeriodResetPolicy;

        /// <remarks>UE: UGameplayEffect::GetStackExpirationPolicy</remarks>
        public GameplayEffectStackingExpirationPolicy StackExpirationPolicy => _stackExpirationPolicy;

        /// <remarks>UE: UGameplayEffect::bFactorInStackCount</remarks>
        public bool FactorInStackCount => _factorInStackCount;

        /// <remarks>UE: UGameplayEffect::OverflowEffects</remarks>
        public IReadOnlyList<GameplayEffectAsset> OverflowEffects => _overflowEffects;

        /// <remarks>UE: UGameplayEffect::bDenyOverflowApplication</remarks>
        public bool DenyOverflowApplication => _denyOverflowApplication;

        /// <remarks>UE: UGameplayEffect::bClearStackOnOverflow</remarks>
        public bool ClearStackOnOverflow => _clearStackOnOverflow;
        public IReadOnlyList<GameplayModifier> Modifiers => _modifiers;
        public IReadOnlyList<GameplayEffectExecutionDefinition> Executions => _executions;

        // GE Component가 OnGameplayEffectChanged에서 채우는 통로. 밖에는 GetAssetTags()로 읽기만 내준다
        internal GameplayTagContainer CachedAssetTags => _cachedAssetTags;
        internal GameplayTagContainer CachedGrantedTags => _cachedGrantedTags;

        // UE PostLoad 시점 — 에셋 로드·도메인 리로드 후 캐시를 채운다.
        private void OnEnable()
        {
            OnGameplayEffectChanged();
        }

#if UNITY_EDITOR
        // UE는 Component 편집(PostEditChangeProperty) 때 다시 부른다. Component가 SO 안에 직렬화될 것이라 SO 편집 콜백으로 받는다.
        private void OnValidate()
        {
            OnGameplayEffectChanged();
        }

        /// <summary>GE 설정을 검사해 문제를 <paramref name="context"/>에 넣는다 — 지속 시간·주기·modifier·Execution·Component가 각자 검사하고, 여기서는 스택 설정 조합을 본다. 알리기만 하고 적용은 막지 않는다.</summary>
        /// <remarks>UE: UGameplayEffect::IsDataValid</remarks>
        public DataValidationResult IsDataValid(DataValidationContext context, string pathName)
        {
            DataValidationResult result = DataValidationResult.NotValidated;

            if (_type == GameplayEffectType.Duration)
            {
                result = result.Combine(_durationMagnitude.IsDataValid(context, $"{pathName}.DurationMagnitude"));
                result = result.Combine(_maxDurationMagnitude.IsDataValid(context, $"{pathName}.MaxDurationMagnitude"));
            }

            result = result.Combine(_period.IsDataValid(context, $"{pathName}.Period"));

            for (int i = 0; i < (_modifiers?.Count ?? 0); i++)
            {
                result = result.Combine(_modifiers[i].IsDataValid(context, $"{pathName}.Modifiers[{i}]"));
            }

            for (int i = 0; i < _executions.Count; i++)
            {
                GameplayEffectExecutionDefinition execution = _executions[i];
                if (execution != null)
                {
                    result = result.Combine(execution.IsDataValid(context, $"{pathName}.Executions[{i}]"));
                }
            }

            for (int i = 0; i < _gameplayEffectComponents.Count; i++)
            {
                GameplayEffectComponent gameplayEffectComponent = _gameplayEffectComponents[i];
                if (gameplayEffectComponent != null)
                {
                    result = result.Combine(gameplayEffectComponent.IsDataValid(context, $"{pathName}.Components[{i}]"));
                }
                else
                {
                    context.AddWarning($"{pathName}.Components[{i}]: 빈 칸 — Component 타입을 고르지 않았다.");
                }
            }

            if (_type == GameplayEffectType.Duration && _stackingType != GameplayEffectStackingType.None
                && _stackDurationRefreshPolicy == GameplayEffectStackingDurationPolicy.ExtendDuration && _stackExpirationPolicy != GameplayEffectStackingExpirationPolicy.ClearEntireStack)
            {
                context.AddWarning($"{pathName}: Duration Refresh가 ExtendDuration인데 Expiration이 ClearEntireStack이 아니면, 스택 하나가 만료될 때 지속 시간을 늘어난 총 지속 시간으로 다시 시작한다.");
            }

            // Instant에서는 Stacking 설정이 숨겨지므로, 다른 타입일 때 정해 둔 값이 남은 경우다
            if (_type == GameplayEffectType.Instant && _stackingType != GameplayEffectStackingType.None)
            {
                context.AddWarning($"{pathName}: Instant GE는 스택되지 않는다 — 숨겨진 Stacking Type 값이 None이 아니다.");
            }

            return result;
        }
#endif

        /// <summary>캐시 태그를 비우고 각 GE Component에서 다시 모은다.</summary>
        /// <remarks>UE: UGameplayEffect::OnGameplayEffectChanged</remarks>
        public void OnGameplayEffectChanged()
        {
            _cachedAssetTags.Reset();
            _cachedGrantedTags.Reset();

            foreach (GameplayEffectComponent gameplayEffectComponent in _gameplayEffectComponents)
            {
                // SerializeReference 목록은 타입을 고르지 않은 칸이 null로 남는다
                if (gameplayEffectComponent != null)
                {
                    gameplayEffectComponent.SetOwner(this);
                    gameplayEffectComponent.OnGameplayEffectChanged();
                }
            }
        }

        /// <summary>이 Spec을 컨테이너 주인에게 적용할 수 있는지. Component 중 하나라도 막으면 false.</summary>
        /// <remarks>UE: UGameplayEffect::CanApply</remarks>
        public bool CanApply(ActiveGameplayEffectsContainer activeGameplayEffectsContainer, GameplayEffectSpec spec)
        {
            foreach (GameplayEffectComponent gameplayEffectComponent in _gameplayEffectComponents)
            {
                if (gameplayEffectComponent != null && !gameplayEffectComponent.CanGameplayEffectApply(activeGameplayEffectsContainer, spec))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>지속형 GE가 활성 목록에 들어갔음을 Component에 알린다. 하나라도 false면 GE는 꺼진 채로 시작한다.</summary>
        /// <remarks>UE: UGameplayEffect::OnAddedToActiveContainer</remarks>
        internal bool OnAddedToActiveContainer(ActiveGameplayEffectsContainer activeGameplayEffectsContainer, ActiveGameplayEffect activeGameplayEffect)
        {
            bool shouldBeActive = true;
            foreach (GameplayEffectComponent gameplayEffectComponent in _gameplayEffectComponents)
            {
                if (gameplayEffectComponent != null)
                {
                    // 앞에서 false가 나와도 나머지 Component를 모두 부른다 — 각자 이 GE에 대한 준비(태그 구독 등)를 해야 한다
                    shouldBeActive = gameplayEffectComponent.OnActiveGameplayEffectAdded(activeGameplayEffectsContainer, activeGameplayEffect) && shouldBeActive;
                }
            }

            return shouldBeActive;
        }

        /// <summary>GE가 실행됐음을 Component에 알린다(Instant 적용, Periodic 주기마다).</summary>
        /// <remarks>UE: UGameplayEffect::OnExecuted</remarks>
        internal void OnExecuted(ActiveGameplayEffectsContainer activeGameplayEffectsContainer, GameplayEffectSpec spec)
        {
            foreach (GameplayEffectComponent gameplayEffectComponent in _gameplayEffectComponents)
            {
                if (gameplayEffectComponent != null)
                {
                    gameplayEffectComponent.OnGameplayEffectExecuted(activeGameplayEffectsContainer, spec);
                }
            }
        }

        /// <summary>GE가 적용됐음을 Component에 알린다(Instant·지속형 모두).</summary>
        /// <remarks>UE: UGameplayEffect::OnApplied</remarks>
        internal void OnApplied(ActiveGameplayEffectsContainer activeGameplayEffectsContainer, GameplayEffectSpec spec)
        {
            foreach (GameplayEffectComponent gameplayEffectComponent in _gameplayEffectComponents)
            {
                if (gameplayEffectComponent != null)
                {
                    gameplayEffectComponent.OnGameplayEffectApplied(activeGameplayEffectsContainer, spec);
                }
            }
        }

        /// <summary>이 타입(또는 하위 타입)인 첫 Component. 없으면 null.</summary>
        /// <remarks>UE: UGameplayEffect::FindComponent</remarks>
        public GameplayEffectComponent FindComponent(Type componentClass)
        {
            foreach (GameplayEffectComponent gameplayEffectComponent in _gameplayEffectComponents)
            {
                if (gameplayEffectComponent != null && componentClass.IsInstanceOfType(gameplayEffectComponent))
                {
                    return gameplayEffectComponent;
                }
            }

            return null;
        }

        /// <summary>이 GE 자체가 가진 태그(대상에게 부여하지 않음). 반환값을 수정하지 않는다.</summary>
        /// <remarks>UE: UGameplayEffect::GetAssetTags</remarks>
        public GameplayTagContainer GetAssetTags()
        {
            return _cachedAssetTags;
        }

        /// <summary>이 GE가 활성인 동안 대상에게 부여하는 태그. 반환값을 수정하지 않는다.</summary>
        /// <remarks>UE: UGameplayEffect::GetGrantedTags</remarks>
        public GameplayTagContainer GetGrantedTags()
        {
            return _cachedGrantedTags;
        }
    }
}
