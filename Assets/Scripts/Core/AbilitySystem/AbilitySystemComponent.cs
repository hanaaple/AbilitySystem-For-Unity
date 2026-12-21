using System;
using System.Collections.Generic;
using Core.AbilitySystem.Abilities;
using Core.AbilitySystem.Attribute;
using Core.AbilitySystem.Effect;
using Core.AbilitySystem.Tag;
using Core.Common;
using UnityEngine;

namespace Core.AbilitySystem
{
    public class AbilitySystemComponent : MonoBehaviour
    {
        private readonly HashSet<AttributeSet> _spawnedAttributeSets = new();

        // 활성 GE의 소유·수명·실행·집계 + 반응성 aggregator를 이 컨테이너가 맡는다. ASC는 공개 API 위임 래퍼와 AttributeSet 저장만 남긴다.
        private ActiveGameplayEffectsContainer _activeGameplayEffectsContainer;

        // 소유 태그. Loose 태그(코드가 직접 넣는 태그)와 활성 GE의 부여 태그가 들어온다.
        private readonly GameplayTagCountContainer _gameplayTagCountContainer = new();

        private readonly GameplayAbilitySpecContainer _activatableAbilities = new();

        // 어빌리티 목록 스코프 락. 잠긴 동안의 부여·해제·전체 해제는 아래에 보류했다가 마지막 락이 풀릴 때 처리한다.
        private int _abilityScopeLockCount;
        private readonly List<GameplayAbilitySpec> _abilityPendingAdds = new();
        private readonly List<GameplayAbilitySpecHandle> _abilityPendingRemoves = new();
        private bool _abilityPendingClearAll;

        // 활성 어빌리티들이 막고 있는 어빌리티 태그. 여러 어빌리티가 같은 태그를 막을 수 있어 개수로 센다.
        private readonly GameplayTagCountContainer _blockedAbilityTags = new();

        // 발동 시도마다 비우고 다시 쓴다. 실패 이벤트 구독자에게 그대로 넘어가므로 구독자는 보관하지 않는다.
        private readonly GameplayTagContainer _internalTryActivateAbilityFailureTags = new();

        /// <summary>어빌리티가 발동(시작)될 때마다. <see cref="GameplayAbility.ActivateAbility"/> 직전, 활성 중 태그가 붙은 뒤에 온다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::AbilityActivatedCallbacks</remarks>
        public event Action<GameplayAbility> OnAbilityActivated;

        /// <summary>어빌리티가 커밋(쿨다운·코스트 적용)될 때마다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::AbilityCommittedCallbacks</remarks>
        public event Action<GameplayAbility> OnAbilityCommitted;

        /// <summary>발동 시도가 발동 조건(<see cref="GameplayAbility.CanActivateAbility"/>)에서 거부될 때마다. 두 번째 인자는 실패 사유 태그 — 다음 시도에서 비워지므로 보관하려면 복사한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::AbilityFailedCallbacks</remarks>
        public event Action<GameplayAbility, GameplayTagContainer> OnAbilityFailed;

        /// <summary>어빌리티가 끝날 때마다(정상 종료·취소 모두).</summary>
        /// <remarks>UE: UAbilitySystemComponent::AbilityEndedCallbacks</remarks>
        public event Action<GameplayAbility> OnAbilityEnded;

        /// <summary>어빌리티가 끝날 때마다, Spec 핸들·취소 여부를 함께. <see cref="OnAbilityEnded"/> 바로 뒤에 온다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::OnAbilityEnded</remarks>
        public event Action<AbilityEndedData> OnAbilityEndedWithData;

        /// <summary>이 ASC에 GE가 적용될 때마다(Instant 포함). 인자는 Instigator ASC(없으면 null)·적용된 Spec·활성 핸들(Instant면 Invalid).</summary>
        /// <remarks>UE: UAbilitySystemComponent::OnGameplayEffectAppliedDelegateToSelf</remarks>
        public event Action<AbilitySystemComponent, GameplayEffectSpec, ActiveGameplayEffectHandle> OnGameplayEffectAppliedToSelf;

        /// <summary>이 ASC의 주기 GE가 한 번 실행될 때마다. 인자는 <see cref="OnGameplayEffectAppliedToSelf"/>와 같다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::OnPeriodicGameplayEffectExecuteDelegateOnSelf</remarks>
        public event Action<AbilitySystemComponent, GameplayEffectSpec, ActiveGameplayEffectHandle> OnPeriodicGameplayEffectExecuteOnSelf;

        /// <summary>어빌리티가 동작하는 GameObject 정보. 기본값은 Owner = Avatar = 이 GameObject.</summary>
        /// <remarks>UE: UAbilitySystemComponent::AbilityActorInfo</remarks>
        /// <summary>이 ASC에서 활성 GE가 제거될 때마다(만료·직접 제거) 효과를 거둔 뒤 울린다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::OnAnyGameplayEffectRemovedDelegate</remarks>
        public event Action<ActiveGameplayEffect> OnAnyGameplayEffectRemoved;

        public GameplayAbilityGameObjectInfo AbilityGameObjectInfo { get; } = new();

        private void Awake()
        {
            _activeGameplayEffectsContainer = new ActiveGameplayEffectsContainer(this);
            _activatableAbilities.RegisterWithOwner(this);

            InitAbilityGameObjectInfo(gameObject, gameObject);

            AbilitySystemTicker.Register(this);
        }

        /// <remarks>UE: UAbilitySystemComponent::OnComponentDestroyed</remarks>
        private void OnDestroy()
        {
            AbilitySystemTicker.Unregister(this);
            DestroyActiveState();

            _spawnedAttributeSets.Clear();
        }

        /// <summary>Spec의 입력을 눌림으로 바꾸고, 활성이면 인스턴스들에 전달한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::AbilitySpecInputPressed</remarks>
        public virtual void AbilitySpecInputPressed(GameplayAbilitySpec spec)
        {
            spec.InputPressed = true;
            if (!spec.IsActive)
            {
                return;
            }

            // 전달받은 어빌리티가 그 자리에서 끝나면 Per Execution 인스턴스가 목록에서 빠지므로 복사본을 돈다.
            foreach (GameplayAbility instance in new List<GameplayAbility>(spec.GetAbilityInstances()))
            {
                instance.InputPressed(spec.Handle, AbilityGameObjectInfo);
            }
        }

        /// <summary>Spec의 입력을 뗌으로 바꾸고, 활성이면 인스턴스들에 전달한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::AbilitySpecInputReleased</remarks>
        public virtual void AbilitySpecInputReleased(GameplayAbilitySpec spec)
        {
            spec.InputPressed = false;
            if (!spec.IsActive)
            {
                return;
            }

            // 전달받은 어빌리티가 그 자리에서 끝나면 Per Execution 인스턴스가 목록에서 빠지므로 복사본을 돈다.
            foreach (GameplayAbility instance in new List<GameplayAbility>(spec.GetAbilityInstances()))
            {
                instance.InputReleased(spec.Handle, AbilityGameObjectInfo);
            }
        }

        /// <summary>어빌리티가 발동·종료하거나 차단을 켜고 끌 때 부른다 — 차단 태그를 막거나 풀고, 요청하면 취소 태그를 가진 활성 어빌리티를 취소한다(요청한 어빌리티는 빼고).</summary>
        /// <remarks>UE: UAbilitySystemComponent::ApplyAbilityBlockAndCancelTags</remarks>
        public virtual void ApplyAbilityBlockAndCancelTags(GameplayTagContainer abilityTags, GameplayAbility requestingAbility, bool enableBlockTags, GameplayTagContainer blockTags, bool executeCancelTags, GameplayTagContainer cancelTags)
        {
            if (enableBlockTags)
            {
                BlockAbilitiesWithTags(blockTags);
            }
            else
            {
                UnBlockAbilitiesWithTags(blockTags);
            }

            if (executeCancelTags)
            {
                CancelAbilities(cancelTags, null, requestingAbility);
            }
        }

        /// <summary>주어진 어빌리티 태그 중 하나라도 막혀 있는지. 막힌 태그의 자식 태그도 막힌다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::AreAbilityTagsBlocked</remarks>
        public virtual bool AreAbilityTagsBlocked(GameplayTagContainer tags)
        {
            return tags.HasAny(_blockedAbilityTags.GetExplicitGameplayTags());
        }

        /// <summary>발동을 알린다(<see cref="OnAbilityActivated"/>). <see cref="GameplayAbility.PreActivate"/>가 부른다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::NotifyAbilityActivated</remarks>
        public virtual void NotifyAbilityActivated(GameplayAbilitySpecHandle handle, GameplayAbility ability)
        {
            OnAbilityActivated?.Invoke(ability);
        }

        /// <summary>커밋을 알린다(<see cref="OnAbilityCommitted"/>). <see cref="GameplayAbility.CommitAbility"/>가 부른다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::NotifyAbilityCommit</remarks>
        public virtual void NotifyAbilityCommit(GameplayAbility ability)
        {
            OnAbilityCommitted?.Invoke(ability);
        }

        /// <summary>발동 실패를 사유와 함께 알린다(<see cref="OnAbilityFailed"/>).</summary>
        /// <remarks>UE: UAbilitySystemComponent::NotifyAbilityFailed</remarks>
        public virtual void NotifyAbilityFailed(GameplayAbilitySpecHandle handle, GameplayAbility ability, GameplayTagContainer failureReason)
        {
            OnAbilityFailed?.Invoke(ability, failureReason);
        }

        /// <summary>어빌리티가 끝났음을 받아 Spec의 활성 횟수를 줄이고, 종료를 알린 뒤, Per Execution 인스턴스면 Spec에서 뺀다. <see cref="GameplayAbility.EndAbility"/>가 부른다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::NotifyAbilityEnded</remarks>
        public virtual void NotifyAbilityEnded(GameplayAbilitySpecHandle handle, GameplayAbility ability, bool wasCancelled)
        {
            // 끝나는 도중 Spec이 해제됐으면 정리할 것이 없다.
            GameplayAbilitySpec spec = FindAbilitySpecFromHandle(handle);
            if (spec == null)
            {
                return;
            }

            if (spec.ActiveCount > 0)
            {
                spec.ActiveCount--;
            }
            else
            {
                Debug.LogError($"[ASC] NotifyAbilityEnded: '{ability.GetType().Name}'의 ActiveCount가 0 이하에서 종료됨.");
            }

            OnAbilityEnded?.Invoke(ability);
            OnAbilityEndedWithData?.Invoke(new AbilityEndedData(ability, handle, wasCancelled));

            // 구독자가 해제를 불렀으면 Spec이 이미 빠지며 인스턴스도 정리됐다.
            spec = FindAbilitySpecFromHandle(handle);
            if (spec == null)
            {
                return;
            }

            if (ability.InstancingPolicy == GameplayAbilityInstancingPolicy.InstancedPerExecution)
            {
                spec.RemoveInstance(ability);
            }
        }

        /// <summary>부여 직후 Per GameObject면 인스턴스를 만들고, 그 인스턴스(Per Execution이면 원형)에 알린다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::OnGiveAbility</remarks>
        protected virtual void OnGiveAbility(GameplayAbilitySpec spec)
        {
            GameplayAbility template = spec.Ability.AbilityTemplate;
            bool instancedPerGameObject = template.InstancingPolicy == GameplayAbilityInstancingPolicy.InstancedPerGameObject;
            if (instancedPerGameObject && spec.GetAbilityInstances().Count == 0)
            {
                CreateNewInstanceOfAbility(spec);
            }

            GameplayAbility primaryInstance = instancedPerGameObject ? spec.GetPrimaryInstance() : null;
            if (primaryInstance != null)
            {
                primaryInstance.OnGiveAbility(AbilityGameObjectInfo, spec);
            }
            else
            {
                template.OnGiveAbility(AbilityGameObjectInfo, spec);
            }
        }

        /// <summary>제거 직전 활성 인스턴스를 모두 끝내고(취소 아님), 대표 인스턴스(Per Execution이면 원형)에 알린 뒤 인스턴스를 떼어낸다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::OnRemoveAbility</remarks>
        protected virtual void OnRemoveAbility(GameplayAbilitySpec spec)
        {
            GameplayAbility template = spec.Ability.AbilityTemplate;
            if (template == null)
            {
                return;
            }

            // 끝날 때 Per Execution 인스턴스는 Spec에서 빠지므로 사본을 돈다.
            var instances = new List<GameplayAbility>(spec.GetAbilityInstances());
            foreach (GameplayAbility instance in instances)
            {
                if (instance.IsActive)
                {
                    instance.EndAbility(instance.CurrentAbilitySpecHandle, instance.CurrentGameObjectInfo, false);
                }
            }

            // Per GameObject인데 인스턴스가 없으면 이미 해제된 것이라 알리지 않는다.
            GameplayAbility primaryInstance = spec.GetPrimaryInstance();
            if (primaryInstance != null)
            {
                primaryInstance.OnRemoveAbility(AbilityGameObjectInfo, spec);
            }
            else if (template.InstancingPolicy != GameplayAbilityInstancingPolicy.InstancedPerGameObject)
            {
                template.OnRemoveAbility(AbilityGameObjectInfo, spec);
            }

            spec.ClearInstances();
        }

        /// <summary>정의의 원형을 복제해 이 ASC 전용 인스턴스를 만들어 Spec에 더한다. 원형의 저장된 필드 값으로 시작한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::CreateNewInstanceOfAbility</remarks>
        protected virtual GameplayAbility CreateNewInstanceOfAbility(GameplayAbilitySpec spec)
        {
            GameplayAbility abilityInstance = SerializedDeepCopy.Clone(spec.Ability.AbilityTemplate);
            abilityInstance.MarkInstantiated();
            spec.AddInstance(abilityInstance);
            return abilityInstance;
        }

        /// <summary>T(또는 그 파생) Set이 이미 등록돼 있으면 그 Set을, 없으면 T를 만들어 등록하고 반환한다. 등록이 거부되면(<see cref="AddSpawnedAttribute"/>) null.</summary>
        /// <remarks>UE: UAbilitySystemComponent::AddSet</remarks>
        public T AddSet<T>() where T : AttributeSet, new()
        {
            foreach (AttributeSet registered in _spawnedAttributeSets)
            {
                if (registered is T existing)
                {
                    return existing;
                }
            }

            var attributeSet = new T();
            return AddSpawnedAttribute(attributeSet) ? attributeSet : null;
        }

        /// <summary>Set을 등록한다. 이미 등록된 인스턴스이거나, 이 Set의 어트리뷰트를 이미 등록된 다른 Set이 가지고 있으면 거부하고 false.</summary>
        /// <remarks>UE: UAbilitySystemComponent::AddSpawnedAttribute</remarks>
        public bool AddSpawnedAttribute(AttributeSet attributeSet)
        {
            if (_spawnedAttributeSets.Contains(attributeSet))
            {
                return false;
            }

            // 핸들 하나가 두 인스턴스를 가리키면 값·aggregator가 갈린다 — 같은 타입이거나 어트리뷰트를 선언한 부모 Set을 공유하는 경우
            foreach (GameplayAttributeHandle attribute in AttributeSet.GetAttributesFromSetClass(attributeSet.GetType()))
            {
                AttributeSet registered = GetAttributeSet(attribute);
                if (registered != null)
                {
                    Debug.LogError($"{attributeSet.GetType().Name} 등록 거부: 어트리뷰트 {attribute}를 이미 등록된 {registered.GetType().Name}이 가지고 있다");
                    return false;
                }
            }

            _spawnedAttributeSets.Add(attributeSet);
            attributeSet.SetOwner(this);
            return true;
        }

        public void RemoveAttributeSet(AttributeSet attributeSet)
        {
            _spawnedAttributeSets.Remove(attributeSet);
        }

        /// <remarks>UE: UAbilitySystemComponent::GetSpawnedAttributes</remarks>
        public IReadOnlyCollection<AttributeSet> GetSpawnedAttributes()
        {
            return _spawnedAttributeSets;
        }

        /// <summary>핸들의 필드를 가진 Set 인스턴스(<see cref="GameplayAttributeHandle.AttributeSetType"/>이거나 그 파생)를 반환한다. 미등록이면 null.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetAttributeSubobject</remarks>
        internal AttributeSet GetAttributeSet(GameplayAttributeHandle handle)
        {
            foreach (AttributeSet attributeSet in _spawnedAttributeSets)
            {
                if (handle.CanAccess(attributeSet))
                {
                    return attributeSet;
                }
            }

            return null;
        }

        public float GetAttributeBaseValue(GameplayAttributeHandle handle)
        {
            return _activeGameplayEffectsContainer.GetAttributeBaseValue(handle);
        }

        public float GetAttributeCurrentValue(GameplayAttributeHandle handle)
        {
            return _activeGameplayEffectsContainer.GetAttributeCurrentValue(handle);
        }

        /// <summary>어트리뷰트의 aggregator를 찾거나 없으면 생성해 반환한다 — 캡처(<see cref="Core.AbilitySystem.Effect.GameplayEffectAttributeCaptureSpec"/>)가 값·의존 추적의 출처로 쓴다.</summary>
        internal AttributeAggregator FindOrCreateAttributeAggregator(GameplayAttributeHandle handle)
        {
            return _activeGameplayEffectsContainer.FindOrCreateAttributeAggregator(handle);
        }

        public void SetAttributeBaseValue(GameplayAttributeHandle handle, float newValue)
        {
            _activeGameplayEffectsContainer.SetAttributeBaseValue(handle, newValue);
        }

        /// <summary>어트리뷰트 CurrentValue가 다시 계산될 때(값이 그대로여도) 울리는 이벤트. 반환값의 <see cref="GameplayAttributeValueChangeEvent.OnValueChange"/>에 구독·해제한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetGameplayAttributeValueChangeDelegate</remarks>
        public GameplayAttributeValueChangeEvent GetGameplayAttributeValueChangeDelegate(GameplayAttributeHandle handle)
        {
            return _activeGameplayEffectsContainer.GetGameplayAttributeValueChangeDelegate(handle);
        }

        /// <summary>소유 태그를 <paramref name="tagContainer"/>에 채운다. 기존 내용은 비운다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetOwnedGameplayTags</remarks>
        public void GetOwnedGameplayTags(GameplayTagContainer tagContainer)
        {
            tagContainer.Reset();
            tagContainer.AppendTags(GetOwnedGameplayTags());
        }

        /// <summary>소유 태그. 읽기 전용으로 쓴다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetOwnedGameplayTags</remarks>
        public GameplayTagContainer GetOwnedGameplayTags()
        {
            return _gameplayTagCountContainer.GetExplicitGameplayTags();
        }

        /// <summary>태그를 가졌는지. 자식 태그만 가져도 부모 태그로 매칭된다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::HasMatchingGameplayTag</remarks>
        public bool HasMatchingGameplayTag(GameplayTag tagToCheck)
        {
            return _gameplayTagCountContainer.HasMatchingGameplayTag(tagToCheck);
        }

        /// <summary>주어진 태그 중 하나라도 가졌는지. 자식 태그만 가져도 부모 태그로 매칭된다. 비어 있으면 false.</summary>
        /// <remarks>UE: UAbilitySystemComponent::HasAnyMatchingGameplayTags</remarks>
        public bool HasAnyMatchingGameplayTags(GameplayTagContainer tagContainer)
        {
            GameplayTagContainer ownedTags = GetOwnedGameplayTags();
            return ownedTags.HasAny(tagContainer);
        }

        /// <summary>태그 개수. 자식 태그 개수를 포함한다(A.B와 A.C가 있으면 A는 2).</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetTagCount</remarks>
        public int GetTagCount(GameplayTag tagToCheck)
        {
            return _gameplayTagCountContainer.GetTagCount(tagToCheck);
        }

        /// <summary>GE 없이 코드가 직접 태그를 더한다. 같은 태그를 여러 번 더했으면 그만큼 빼야 없어진다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::AddLooseGameplayTag</remarks>
        public void AddLooseGameplayTag(GameplayTag gameplayTag, int count = 1)
        {
            _gameplayTagCountContainer.UpdateTagCount(gameplayTag, count);
        }

        /// <remarks>UE: UAbilitySystemComponent::AddLooseGameplayTags</remarks>
        public void AddLooseGameplayTags(GameplayTagContainer gameplayTags, int count = 1)
        {
            _gameplayTagCountContainer.UpdateTagCount(gameplayTags, count);
        }

        /// <remarks>UE: UAbilitySystemComponent::RemoveLooseGameplayTag</remarks>
        public void RemoveLooseGameplayTag(GameplayTag gameplayTag, int count = 1)
        {
            _gameplayTagCountContainer.UpdateTagCount(gameplayTag, -count);
        }

        /// <remarks>UE: UAbilitySystemComponent::RemoveLooseGameplayTags</remarks>
        public void RemoveLooseGameplayTags(GameplayTagContainer gameplayTags, int count = 1)
        {
            _gameplayTagCountContainer.UpdateTagCount(gameplayTags, -count);
        }

        /// <summary>Loose 태그 개수를 <paramref name="newCount"/>로 맞춘다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::SetLooseGameplayTagCount</remarks>
        public void SetLooseGameplayTagCount(GameplayTag gameplayTag, int newCount)
        {
            _gameplayTagCountContainer.SetTagCount(gameplayTag, newCount);
        }

        /// <summary>활성 GE가 부여 태그를 올리고 내릴 때 쓴다. Loose 태그와 같은 개수에 합쳐진다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::UpdateTagMap</remarks>
        internal void UpdateTagMap(GameplayTagContainer container, int countDelta)
        {
            // 부여 태그가 없는 GE가 대부분이라 빈 컨테이너는 개수 갱신 준비(지연 콜백 목록 할당)부터 건너뛴다.
            if (!container.IsEmpty())
            {
                _gameplayTagCountContainer.UpdateTagCount(container, countDelta);
            }
        }

        /// <summary>부여 태그를 주는 활성 GE의 스택 수가 바뀌었을 때 쓴다. 태그 개수는 바꾸지 않고 AnyCountChange 구독자에게만 알린다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::NotifyTagMap_StackCountChange</remarks>
        internal void NotifyTagMapStackCountChange(GameplayTagContainer container)
        {
            foreach (GameplayTag tag in container)
            {
                _gameplayTagCountContainer.NotifyStackCountChange(tag);
            }
        }

        /// <summary>태그 개수가 바뀔 때 부를 콜백을 등록한다. 기본은 태그가 새로 생기거나 완전히 없어질 때만.</summary>
        /// <remarks>UE: UAbilitySystemComponent::RegisterGameplayTagEvent</remarks>
        public void RegisterGameplayTagEvent(GameplayTag tag, OnGameplayEffectTagCountChanged callback, GameplayTagEventType eventType = GameplayTagEventType.NewOrRemoved)
        {
            _gameplayTagCountContainer.RegisterGameplayTagEvent(tag, callback, eventType);
        }

        /// <returns>등록돼 있어서 뺐으면 true.</returns>
        /// <remarks>UE: UAbilitySystemComponent::UnregisterGameplayTagEvent</remarks>
        public bool UnregisterGameplayTagEvent(OnGameplayEffectTagCountChanged callback, GameplayTag tag, GameplayTagEventType eventType = GameplayTagEventType.NewOrRemoved)
        {
            return _gameplayTagCountContainer.UnregisterGameplayTagEvent(callback, tag, eventType);
        }

        /// <summary>자신(this)을 Instigator로 하는 GE 컨텍스트를 만든다. SourceObject(무기·아이템 등)가 필요하면 호출처에서 AddSourceObject로 넣는다.</summary>
        public GameplayEffectContextHandle MakeEffectContext()
        {
            var context = new GameplayEffectContextHandle(new GameplayEffectContext());
            context.AddInstigator(this);
            return context;
        }

        /// <summary>GameplayEffectAsset(SO)로부터 적용 대기 상태의 Spec을 만든다.</summary>
        public GameplayEffectSpec MakeOutgoingSpec(GameplayEffectAsset effect, GameplayEffectContextHandle context = default, float level = 1f)
        {
            if (effect == null)
            {
                Debug.LogWarning($"[ASC] '{name}' 에서 GameplayEffectAsset이 null이라 Spec을 만들 수 없습니다.");
                return null;
            }

            if (!context.IsValid)
            {
                context = MakeEffectContext();
            }

            return new GameplayEffectSpec(effect, context, level);
        }

        /// <summary>GE의 AddBase 모디파이어를 지금 적용해도 어트리뷰트가 음수가 되지 않는지. 어빌리티 코스트 확인에 쓴다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::CanApplyAttributeModifiers</remarks>
        public bool CanApplyAttributeModifiers(GameplayEffectAsset effect, float level, GameplayEffectContextHandle context)
        {
            return _activeGameplayEffectsContainer.CanApplyAttributeModifiers(effect, level, context);
        }

        /// <summary>GameplayEffectAsset SO로 Spec을 생성해 자신에게 적용한다. Instant는 즉시 실행 후 Invalid Handle, Duration/Infinite는 핸들 반환.</summary>
        public ActiveGameplayEffectHandle ApplyGameplayEffectToSelf(GameplayEffectAsset effect, GameplayEffectContextHandle context = default, float level = 1f)
        {
            return ApplyGameplayEffectSpecToSelf(MakeOutgoingSpec(effect, context, level));
        }

        /// <summary>이미 만들어진 Spec을 자신에게 적용한다. 실제 적용·캡처·실행은 컨테이너가 수행한다.</summary>
        public ActiveGameplayEffectHandle ApplyGameplayEffectSpecToSelf(GameplayEffectSpec spec)
        {
            return _activeGameplayEffectsContainer.ApplyGameplayEffectSpec(spec);
        }

        /// <summary>GameplayEffectAsset SO로 Spec을 생성해 대상 ASC에 적용한다(자신이 Instigator). context가 비면 자신을 Instigator로 생성 — AttributeBased Source 캡처용.</summary>
        public ActiveGameplayEffectHandle ApplyGameplayEffectToTarget(GameplayEffectAsset effect, AbilitySystemComponent target, GameplayEffectContextHandle context = default, float level = 1f)
        {
            if (!context.IsValid)
            {
                context = MakeEffectContext();
            }

            return ApplyGameplayEffectSpecToTarget(MakeOutgoingSpec(effect, context, level), target);
        }

        /// <summary>이미 만들어진 Spec을 대상 ASC에 적용한다. 실제 적용은 대상 ASC가 자신에게 수행한다.</summary>
        public ActiveGameplayEffectHandle ApplyGameplayEffectSpecToTarget(GameplayEffectSpec spec, AbilitySystemComponent target)
        {
            if (target == null)
            {
                return ActiveGameplayEffectHandle.Invalid;
            }

            return target.ApplyGameplayEffectSpecToSelf(spec);
        }

        /// <summary>핸들의 활성 GE에서 스택을 <paramref name="stacksToRemove"/>개 뺀다. 0 이하거나 남는 스택이 없으면 GE를 제거한다.</summary>
        /// <returns>핸들의 활성 GE가 있었는지(스택만 뺐어도 true).</returns>
        /// <remarks>UE: UAbilitySystemComponent::RemoveActiveGameplayEffect</remarks>
        public bool RemoveActiveGameplayEffect(ActiveGameplayEffectHandle handle, int stacksToRemove = -1)
        {
            return _activeGameplayEffectsContainer.RemoveActiveGameplayEffect(handle, stacksToRemove);
        }

        /// <summary>
        /// <paramref name="gameplayEffect"/> 에셋으로 걸린 활성 GE에서 스택을 <paramref name="stacksToRemove"/>개씩 뺀다. 0 이하거나 남는 스택이 없으면 GE를 제거한다.
        /// <paramref name="instigatorAbilitySystemComponent"/>를 주면 그 시전자가 건 것만, null이면 누가 걸었든 고른다.
        /// </summary>
        /// <remarks>UE: UAbilitySystemComponent::RemoveActiveGameplayEffectBySourceEffect</remarks>
        public void RemoveActiveGameplayEffectBySourceEffect(GameplayEffectAsset gameplayEffect, AbilitySystemComponent instigatorAbilitySystemComponent, int stacksToRemove = -1)
        {
            if (gameplayEffect == null)
            {
                return;
            }

            var query = new GameplayEffectQuery
            {
                CustomMatchDelegate = effect => IsFromSourceEffect(effect, gameplayEffect, instigatorAbilitySystemComponent),
            };
            RemoveActiveEffects(query, stacksToRemove);
        }

        /// <summary>활성 GE를 끄거나 켠다(제거하지 않음). 켜고 끄는 중에 GE가 제거됐으면 Invalid를 돌려준다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::SetActiveGameplayEffectInhibit</remarks>
        public ActiveGameplayEffectHandle SetActiveGameplayEffectInhibit(ActiveGameplayEffectHandle activeGameplayEffectHandle, bool inhibit)
        {
            return _activeGameplayEffectsContainer.SetActiveGameplayEffectInhibit(activeGameplayEffectHandle, inhibit);
        }

        /// <summary>핸들의 활성 GE. 없으면(제거됐거나 Instant) null.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetActiveGameplayEffect</remarks>
        public ActiveGameplayEffect GetActiveGameplayEffect(ActiveGameplayEffectHandle handle)
        {
            return _activeGameplayEffectsContainer.GetActiveGameplayEffect(handle);
        }

        /// <summary>GE 수명(적용 시각·만료·주기)을 재는 현재 시각 — <see cref="ActiveGameplayEffect.GetTimeRemaining"/>에 넘긴다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::GetWorldTime</remarks>
        public double GetWorldTime()
        {
            return _activeGameplayEffectsContainer.GetWorldTime();
        }

        /// <summary>핸들의 활성 GE 수명 이벤트. 활성 GE가 없으면 null.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetActiveEffectEventSet</remarks>
        public ActiveGameplayEffectEvents GetActiveEffectEventSet(ActiveGameplayEffectHandle handle)
        {
            ActiveGameplayEffect active = _activeGameplayEffectsContainer.GetActiveGameplayEffect(handle);
            return active?.EventSet;
        }

        /// <summary>질의에 맞는 활성 GE 핸들.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetActiveEffects</remarks>
        public List<ActiveGameplayEffectHandle> GetActiveEffects(GameplayEffectQuery query)
        {
            return _activeGameplayEffectsContainer.GetActiveEffects(query);
        }

        /// <summary>Asset Tags가 주어진 태그를 모두 가진 활성 GE 핸들.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetActiveEffectsWithAllTags</remarks>
        public List<ActiveGameplayEffectHandle> GetActiveEffectsWithAllTags(GameplayTagContainer tags)
        {
            return GetActiveEffects(GameplayEffectQuery.MakeQueryMatchAllEffectTags(tags));
        }

        /// <summary>핸들의 활성 GE 스택 수. 활성 GE가 없으면 0.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetCurrentStackCount</remarks>
        public int GetCurrentStackCount(ActiveGameplayEffectHandle handle)
        {
            ActiveGameplayEffect active = _activeGameplayEffectsContainer.GetActiveGameplayEffect(handle);
            return active?.Spec.StackCount ?? 0;
        }

        /// <summary>질의에 맞는 켜진 GE의 스택 수 합.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetAggregatedStackCount</remarks>
        public int GetAggregatedStackCount(GameplayEffectQuery query)
        {
            return _activeGameplayEffectsContainer.GetActiveEffectCount(query);
        }

        /// <summary>질의에 맞는 GE마다 남은 시간. 끝나는 시간이 없는 GE는 <see cref="GameplayEffectConstants.InfiniteDuration"/>.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetActiveEffectsTimeRemaining</remarks>
        public List<float> GetActiveEffectsTimeRemaining(GameplayEffectQuery query)
        {
            return _activeGameplayEffectsContainer.GetActiveEffectsTimeRemaining(query);
        }

        /// <summary>질의에 맞는 GE마다 지속시간. 끝나는 시간이 없는 GE는 <see cref="GameplayEffectConstants.InfiniteDuration"/>.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetActiveEffectsDuration</remarks>
        public List<float> GetActiveEffectsDuration(GameplayEffectQuery query)
        {
            return _activeGameplayEffectsContainer.GetActiveEffectsDuration(query);
        }

        /// <remarks>UE: UAbilitySystemComponent::GetActiveEffectsTimeRemainingAndDuration</remarks>
        public List<(float TimeRemaining, float Duration)> GetActiveEffectsTimeRemainingAndDuration(GameplayEffectQuery query)
        {
            return _activeGameplayEffectsContainer.GetActiveEffectsTimeRemainingAndDuration(query);
        }

        /// <summary>질의에 맞는 GE 중 가장 늦게 끝나는 시각(GE 시계 <see cref="Time.timeAsDouble"/> 기준).</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetActiveEffectsEndTime</remarks>
        public double GetActiveEffectsEndTime(GameplayEffectQuery query)
        {
            return _activeGameplayEffectsContainer.GetActiveEffectsEndTime(query, new List<AbilitySystemComponent>());
        }

        /// <summary>질의에 맞는 GE 중 가장 늦게 끝나는 시각. <paramref name="instigators"/>에 맞는 GE의 시전자를 더한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetActiveEffectsEndTimeWithInstigators</remarks>
        public double GetActiveEffectsEndTimeWithInstigators(GameplayEffectQuery query, List<AbilitySystemComponent> instigators)
        {
            return _activeGameplayEffectsContainer.GetActiveEffectsEndTime(query, instigators);
        }

        /// <remarks>UE: UAbilitySystemComponent::GetActiveEffectsEndTimeAndDuration</remarks>
        public bool GetActiveEffectsEndTimeAndDuration(GameplayEffectQuery query, out double endTime, out float duration)
        {
            return _activeGameplayEffectsContainer.GetActiveEffectsEndTimeAndDuration(query, out endTime, out duration, new List<AbilitySystemComponent>());
        }

        /// <summary>질의에 맞는 활성 GE에서 스택을 <paramref name="stacksToRemove"/>개씩 뺀다. 0 이하거나 남는 스택이 없으면 GE를 제거한다.</summary>
        /// <returns>스택을 빼거나 제거한 GE 수.</returns>
        /// <remarks>UE: UAbilitySystemComponent::RemoveActiveEffects</remarks>
        public int RemoveActiveEffects(GameplayEffectQuery query, int stacksToRemove = -1)
        {
            return _activeGameplayEffectsContainer.RemoveActiveEffects(query, stacksToRemove);
        }

        /// <summary>Asset Tags가 주어진 태그와 하나라도 겹치는 활성 GE를 제거한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::RemoveActiveEffectsWithTags</remarks>
        public int RemoveActiveEffectsWithTags(GameplayTagContainer tags)
        {
            return RemoveActiveEffects(GameplayEffectQuery.MakeQueryMatchAnyEffectTags(tags));
        }

        /// <summary>시전자 Spec 태그가 주어진 태그와 하나라도 겹치는 활성 GE를 제거한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::RemoveActiveEffectsWithSourceTags</remarks>
        public int RemoveActiveEffectsWithSourceTags(GameplayTagContainer tags)
        {
            return RemoveActiveEffects(GameplayEffectQuery.MakeQueryMatchAnySourceSpecTags(tags));
        }

        /// <summary>Owning 태그(Asset+Granted)가 주어진 태그와 하나라도 겹치는 활성 GE를 제거한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::RemoveActiveEffectsWithAppliedTags</remarks>
        public int RemoveActiveEffectsWithAppliedTags(GameplayTagContainer tags)
        {
            return RemoveActiveEffects(GameplayEffectQuery.MakeQueryMatchAnyOwningTags(tags));
        }

        /// <summary>Owning 태그(Asset+Granted)가 주어진 태그와 하나라도 겹치는 활성 GE를 제거한다. UE도 <see cref="RemoveActiveEffectsWithAppliedTags"/>와 같은 질의를 쓴다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::RemoveActiveEffectsWithGrantedTags</remarks>
        public int RemoveActiveEffectsWithGrantedTags(GameplayTagContainer tags)
        {
            return RemoveActiveEffects(GameplayEffectQuery.MakeQueryMatchAnyOwningTags(tags));
        }

        /// <remarks>UE: UAbilitySystemComponent::SetActiveGameplayEffectLevel</remarks>
        public void SetActiveGameplayEffectLevel(ActiveGameplayEffectHandle handle, float newLevel)
        {
            _activeGameplayEffectsContainer.SetActiveGameplayEffectLevel(handle, newLevel);
        }

        /// <remarks>UE: UAbilitySystemComponent::SetActiveGameplayEffectLevelUsingQuery</remarks>
        public void SetActiveGameplayEffectLevelUsingQuery(GameplayEffectQuery query, float newLevel)
        {
            foreach (ActiveGameplayEffectHandle handle in GetActiveEffects(query))
            {
                SetActiveGameplayEffectLevel(handle, newLevel);
            }
        }

        /// <remarks>UE: UAbilitySystemComponent::UpdateActiveGameplayEffectSetByCallerMagnitude</remarks>
        public void UpdateActiveGameplayEffectSetByCallerMagnitude(ActiveGameplayEffectHandle handle, GameplayTag setByCallerTag, float newValue)
        {
            _activeGameplayEffectsContainer.UpdateActiveGameplayEffectSetByCallerMagnitude(handle, setByCallerTag, newValue);
        }

        /// <remarks>UE: UAbilitySystemComponent::UpdateActiveGameplayEffectSetByCallerMagnitudes</remarks>
        public void UpdateActiveGameplayEffectSetByCallerMagnitudes(ActiveGameplayEffectHandle handle, IReadOnlyDictionary<GameplayTag, float> newSetByCallerValues)
        {
            _activeGameplayEffectsContainer.UpdateActiveGameplayEffectSetByCallerMagnitudes(handle, newSetByCallerValues);
        }

        /// <summary>지금 걸려 있는 GE 전부(읽기 전용). 디버그 표시·조회용 — 바꾸려면 Apply/Remove를 쓴다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetActiveGameplayEffects</remarks>
        public IEnumerable<ActiveGameplayEffect> GetActiveGameplayEffects()
        {
            // 컨테이너는 Awake에서 만든다 — 에디터 인스펙터는 Awake 전(프리팹 에셋·꺼진 오브젝트)에도 부른다
            if (_activeGameplayEffectsContainer == null)
            {
                return Array.Empty<ActiveGameplayEffect>();
            }

            return _activeGameplayEffectsContainer.ActiveGameplayEffects.Values;
        }

        /// <remarks>UE: FActiveGameplayEffectsContainer::InternalOnActiveGameplayEffectRemoved → OnAnyGameplayEffectRemovedDelegate</remarks>
        internal void NotifyAnyGameplayEffectRemoved(ActiveGameplayEffect removedEffect)
        {
            OnAnyGameplayEffectRemoved?.Invoke(removedEffect);
        }

        /// <summary>활성 GE의 주기 실행·만료를 처리한다. <see cref="AbilitySystemTicker"/>가 프레임마다 부른다 — 이 ASC가 꺼져 있어도.</summary>
        internal void TickActiveGameplayEffects()
        {
            _activeGameplayEffectsContainer.Tick();
        }

        /// <remarks>UE: UAbilitySystemComponent::OnGameplayEffectAppliedToSelf</remarks>
        internal void NotifyGameplayEffectAppliedToSelf(AbilitySystemComponent source, GameplayEffectSpec specApplied, ActiveGameplayEffectHandle activeHandle)
        {
            OnGameplayEffectAppliedToSelf?.Invoke(source, specApplied, activeHandle);
        }

        /// <remarks>UE: UAbilitySystemComponent::OnPeriodicGameplayEffectExecuteOnSelf</remarks>
        internal void NotifyPeriodicGameplayEffectExecuteOnSelf(AbilitySystemComponent source, GameplayEffectSpec specExecuted, ActiveGameplayEffectHandle activeHandle)
        {
            OnPeriodicGameplayEffectExecuteOnSelf?.Invoke(source, specExecuted, activeHandle);
        }

        /// <summary>aggregator가 dirty해질 때 그 OnDirty가 호출하는 진입점.</summary>
        internal void OnAttributeAggregatorDirty(AttributeAggregator aggregator, GameplayAttributeHandle gameplayAttributeHandle)
        {
            _activeGameplayEffectsContainer.OnAttributeAggregatorDirty(aggregator, gameplayAttributeHandle);
        }

        /// <summary>
        /// 소스 aggregator가 dirty해졌을 때 dirty 전파가 부르는 진입점 — 그에 non-snapshot 의존하는 활성 GE(<paramref name="handle"/>)의 magnitude를 재평가한다.
        /// aggregator는 dependent 핸들만 알아 그 핸들로 소유 ASC를 찾으므로 진입점이 ASC에 있고, 실제 재평가는 컨테이너에 위임한다.
        /// </summary>
        internal void OnMagnitudeDependencyChange(ActiveGameplayEffectHandle handle, AttributeAggregator changedAggregator)
        {
            _activeGameplayEffectsContainer.OnMagnitudeDependencyChange(handle, changedAggregator);
        }

        public bool HasAttributeSetForAttribute(GameplayAttributeHandle attributeHandle)
        {
            return attributeHandle.IsValid && GetAttributeSet(attributeHandle) != null;
        }

        /// <summary>GameObject 정보를 초기화한다. Avatar가 바뀌면 부여된 어빌리티들에 <see cref="GameplayAbility.OnAvatarSet"/>을 알린다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::InitAbilityActorInfo</remarks>
        public void InitAbilityGameObjectInfo(GameObject ownerGameObject, GameObject avatarGameObject)
        {
            if (ownerGameObject == null)
            {
                Debug.LogError("[ASC] InitAbilityGameObjectInfo: ownerGameObject가 null.");
                return;
            }

            bool avatarChanged = avatarGameObject != AbilityGameObjectInfo.AvatarGameObject;

            AbilityGameObjectInfo.InitFromGameObject(ownerGameObject, avatarGameObject, this);

            if (!avatarChanged)
            {
                return;
            }

            using (new ScopedAbilityListLock(this))
            {
                foreach (GameplayAbilitySpec spec in _activatableAbilities.Items)
                {
                    GameplayAbility template = spec.Ability.AbilityTemplate;
                    if (template.InstancingPolicy == GameplayAbilityInstancingPolicy.InstancedPerGameObject)
                    {
                        // 인스턴스가 없으면 이미 해제됐거나, 만들어질 때 OnGiveAbility에서 알린다.
                        GameplayAbility abilityInstance = spec.GetPrimaryInstance();
                        abilityInstance?.OnAvatarSet(AbilityGameObjectInfo, spec);
                    }
                    else
                    {
                        template.OnAvatarSet(AbilityGameObjectInfo, spec);
                    }
                }
            }
        }

        /// <summary>
        /// 어빌리티를 부여한다. Per GameObject면 정의의 원형을 복제해 이 ASC 전용 인스턴스를 만든다(Per Execution은 발동 때). 같은 정의라도 Spec마다 따로 부여된다.
        /// 정의가 null이거나 원형이 비었으면 Invalid. 스코프 락 중이면 보류하고 Spec의 핸들을 돌려준다(락이 풀릴 때 부여).
        /// </summary>
        /// <remarks>UE: UAbilitySystemComponent::GiveAbility</remarks>
        public GameplayAbilitySpecHandle GiveAbility(GameplayAbilitySpec spec)
        {
            if (spec == null || spec.Ability == null)
            {
                Debug.LogError("[ASC] GiveAbility: Spec 또는 어빌리티 정의가 null.");
                return GameplayAbilitySpecHandle.Invalid;
            }

            if (spec.Ability.AbilityTemplate == null)
            {
                Debug.LogError($"[ASC] GiveAbility: '{spec.Ability.name}'의 어빌리티 클래스가 비었거나 찾을 수 없음.");
                return GameplayAbilitySpecHandle.Invalid;
            }

            if (_abilityScopeLockCount > 0)
            {
                _abilityPendingAdds.Add(spec);
                return spec.Handle;
            }

            using (new ScopedAbilityListLock(this))
            {
                _activatableAbilities.Items.Add(spec);
                OnGiveAbility(spec);
            }

            return spec.Handle;
        }

        /// <summary>부여된 어빌리티를 제거한다. 없는 핸들이면 아무것도 하지 않는다. 스코프 락 중이면 보류한다(락이 풀릴 때 제거).</summary>
        /// <remarks>UE: UAbilitySystemComponent::ClearAbility</remarks>
        public void ClearAbility(GameplayAbilitySpecHandle handle)
        {
            for (int i = 0; i < _abilityPendingAdds.Count; i++)
            {
                if (_abilityPendingAdds[i].Handle.Equals(handle))
                {
                    RemoveAtSwap(_abilityPendingAdds, i);
                    return;
                }
            }

            List<GameplayAbilitySpec> items = _activatableAbilities.Items;
            for (int i = 0; i < items.Count; i++)
            {
                GameplayAbilitySpec spec = items[i];
                if (!spec.Handle.Equals(handle))
                {
                    continue;
                }

                if (_abilityScopeLockCount > 0)
                {
                    if (!spec.PendingRemove)
                    {
                        spec.PendingRemove = true;
                        _abilityPendingRemoves.Add(handle);
                    }
                }
                else
                {
                    // OnRemoveAbility가 다시 부여·해제를 부를 수 있어 잠근 채 알리고 지운다.
                    using (new ScopedAbilityListLock(this))
                    {
                        OnRemoveAbility(spec);
                        RemoveAtSwap(items, i);
                    }
                }

                return;
            }
        }

        /// <summary>부여된 어빌리티를 모두 제거한다. 스코프 락 중이면 락이 풀릴 때 처리한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::ClearAllAbilities</remarks>
        public void ClearAllAbilities()
        {
            if (_abilityScopeLockCount > 0)
            {
                _abilityPendingClearAll = true;
                return;
            }

            using (new ScopedAbilityListLock(this))
            {
                foreach (GameplayAbilitySpec spec in _activatableAbilities.Items)
                {
                    OnRemoveAbility(spec);
                }

                _activatableAbilities.Items.Clear();
                _abilityPendingClearAll = false;
            }
        }

        /// <summary>핸들의 Spec. 없으면 null. 기본은 해제가 보류된 Spec까지 찾는다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::FindAbilitySpecFromHandle</remarks>
        public GameplayAbilitySpec FindAbilitySpecFromHandle(GameplayAbilitySpecHandle handle, ConsiderPending considerPending = ConsiderPending.PendingRemove)
        {
            bool considerPendingRemove = (considerPending & ConsiderPending.PendingRemove) != 0;

            foreach (GameplayAbilitySpec spec in _activatableAbilities.Items)
            {
                if (spec.Handle.Equals(handle) && (!spec.PendingRemove || considerPendingRemove))
                {
                    return spec;
                }
            }

            if ((considerPending & ConsiderPending.PendingAdd) != 0)
            {
                foreach (GameplayAbilitySpec spec in _abilityPendingAdds)
                {
                    if (spec.Handle.Equals(handle) && (!spec.PendingRemove || considerPendingRemove))
                    {
                        return spec;
                    }
                }
            }

            return null;
        }

        /// <summary>정의로 부여된 첫 Spec. 없으면 null.</summary>
        /// <remarks>UE: UAbilitySystemComponent::FindAbilitySpecFromClass</remarks>
        public GameplayAbilitySpec FindAbilitySpecFromAsset(GameplayAbilityAsset ability)
        {
            foreach (GameplayAbilitySpec spec in _activatableAbilities.Items)
            {
                if (spec.Ability != null && spec.Ability == ability)
                {
                    return spec;
                }
            }

            return null;
        }

        /// <summary>부여된 어빌리티 전체(읽기 전용).</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetActivatableAbilities</remarks>
        public IReadOnlyList<GameplayAbilitySpec> GetActivatableAbilities()
        {
            return _activatableAbilities.Items;
        }

        /// <summary>
        /// 어빌리티 발동을 시도한다. 해제 대기 중이거나, Owner·Avatar가 없거나, <see cref="GameplayAbility.CanActivateAbility"/>가 거부하거나, Per GameObject가 이미 활성이면 false.
        /// 그중 <see cref="GameplayAbility.CanActivateAbility"/> 거부만 <see cref="OnAbilityFailed"/>로 실패 사유와 함께 알린다.
        /// Per Execution은 발동마다 새 인스턴스를 만들어 여러 개가 동시에 활성일 수 있다.
        /// true면 <see cref="GameplayAbility.ActivateAbility"/>까지 불린 것이다(그 안에서 이미 끝났을 수도 있다).
        /// </summary>
        /// <remarks>UE: UAbilitySystemComponent::TryActivateAbility</remarks>
        public bool TryActivateAbility(GameplayAbilitySpecHandle handle)
        {
            GameplayAbilitySpec spec = FindAbilitySpecFromHandle(handle);
            if (spec == null)
            {
                Debug.LogWarning("[ASC] TryActivateAbility: 없는 핸들.");
                return false;
            }

            if (spec.PendingRemove)
            {
                return false;
            }

            if (AbilityGameObjectInfo.OwnerGameObject == null || AbilityGameObjectInfo.AvatarGameObject == null)
            {
                return false;
            }

            // 발동 중 콜백이 부여·해제를 불러도 이 Spec이 목록에서 빠지지 않게 잠근다.
            using (new ScopedAbilityListLock(this))
            {
                GameplayAbility template = spec.Ability.AbilityTemplate;
                bool instancedPerGameObject = template.InstancingPolicy == GameplayAbilityInstancingPolicy.InstancedPerGameObject;

                // Per Execution은 아직 인스턴스가 없어 원형이 판단한다.
                GameplayAbility instancedAbility = spec.GetPrimaryInstance();
                GameplayAbility abilitySource = instancedAbility ?? template;
                _internalTryActivateAbilityFailureTags.Reset();
                if (!abilitySource.CanActivateAbility(handle, AbilityGameObjectInfo, _internalTryActivateAbilityFailureTags))
                {
                    // 재정의한 조건이 사유 없이 거부해도 거부됐다는 사실은 알린다.
                    if (_internalTryActivateAbilityFailureTags.IsEmpty())
                    {
                        GameplayAbilitiesSettings settings = GameplayAbilitiesSettings.Get();
                        _internalTryActivateAbilityFailureTags.AddTag(settings.ActivateFailCanActivateAbilityTag);
                    }

                    NotifyAbilityFailed(handle, abilitySource, _internalTryActivateAbilityFailureTags);
                    return false;
                }

                if (instancedPerGameObject)
                {
                    // 인스턴스가 하나라 활성 중에 다시 발동하면 진행 중인 상태를 덮어쓴다.
                    if (spec.IsActive)
                    {
                        return false;
                    }

                    if (instancedAbility == null)
                    {
                        Debug.LogWarning($"[ASC] TryActivateAbility: '{spec.Ability.name}'의 인스턴스가 없음.");
                        return false;
                    }
                }
                else
                {
                    instancedAbility = CreateNewInstanceOfAbility(spec);
                }

                instancedAbility.CallActivateAbility(handle, AbilityGameObjectInfo);
            }

            return true;
        }

        /// <summary>입력이 눌렸다. InputID가 같은 Spec마다 활성이면 어빌리티에 눌림을 전달하고, 비활성이면 발동을 시도한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::AbilityLocalInputPressed</remarks>
        public void AbilityLocalInputPressed(int inputID)
        {
            using (new ScopedAbilityListLock(this))
            {
                foreach (GameplayAbilitySpec spec in _activatableAbilities.Items)
                {
                    if (spec.InputID != inputID || spec.Ability == null)
                    {
                        continue;
                    }

                    spec.InputPressed = true;
                    if (spec.IsActive)
                    {
                        AbilitySpecInputPressed(spec);
                    }
                    else
                    {
                        TryActivateAbility(spec.Handle);
                    }
                }
            }
        }

        /// <summary>입력이 떼졌다. InputID가 같은 Spec 중 활성인 것의 어빌리티에 뗌을 전달한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::AbilityLocalInputReleased</remarks>
        public void AbilityLocalInputReleased(int inputID)
        {
            using (new ScopedAbilityListLock(this))
            {
                foreach (GameplayAbilitySpec spec in _activatableAbilities.Items)
                {
                    if (spec.InputID != inputID)
                    {
                        continue;
                    }

                    spec.InputPressed = false;
                    if (spec.IsActive)
                    {
                        AbilitySpecInputReleased(spec);
                    }
                }
            }
        }

        /// <summary>정의로 부여된 Spec들을 모두 취소한다(활성 중인 것만 실제로 끝난다).</summary>
        /// <remarks>UE: UAbilitySystemComponent::CancelAbility</remarks>
        public void CancelAbility(GameplayAbilityAsset ability)
        {
            using (new ScopedAbilityListLock(this))
            {
                foreach (GameplayAbilitySpec spec in _activatableAbilities.Items)
                {
                    if (spec.Ability == ability)
                    {
                        CancelAbilitySpec(spec);
                    }
                }
            }
        }

        /// <summary>핸들의 어빌리티를 취소한다. 없는 핸들이거나 비활성이면 아무것도 하지 않는다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::CancelAbilityHandle</remarks>
        public void CancelAbilityHandle(GameplayAbilitySpecHandle handle)
        {
            using (new ScopedAbilityListLock(this))
            {
                foreach (GameplayAbilitySpec spec in _activatableAbilities.Items)
                {
                    if (spec.Handle.Equals(handle))
                    {
                        CancelAbilitySpec(spec);
                        return;
                    }
                }
            }
        }

        /// <summary>활성 중인 어빌리티를 모두 취소한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::CancelAllAbilities</remarks>
        public void CancelAllAbilities()
        {
            using (new ScopedAbilityListLock(this))
            {
                foreach (GameplayAbilitySpec spec in _activatableAbilities.Items)
                {
                    if (spec.IsActive)
                    {
                        CancelAbilitySpec(spec);
                    }
                }
            }
        }

        /// <summary>
        /// 어빌리티 태그로 활성 어빌리티를 취소한다. <paramref name="withTags"/> 중 하나라도 가지고 <paramref name="withoutTags"/>는 하나도 없는 것만 취소한다(null이면 그 조건은 통과).
        /// <paramref name="ignore"/> 인스턴스는 취소하지 않는다.
        /// </summary>
        /// <remarks>UE: UAbilitySystemComponent::CancelAbilities</remarks>
        public void CancelAbilities(GameplayTagContainer withTags = null, GameplayTagContainer withoutTags = null, GameplayAbility ignore = null)
        {
            using (new ScopedAbilityListLock(this))
            {
                foreach (GameplayAbilitySpec spec in _activatableAbilities.Items)
                {
                    if (!spec.IsActive || spec.Ability == null)
                    {
                        continue;
                    }

                    GameplayAbility template = spec.Ability.AbilityTemplate;
                    GameplayTagContainer abilityTags = template.AssetTags;
                    bool withTagPass = withTags == null || abilityTags.HasAny(withTags);
                    bool withoutTagPass = withoutTags == null || !abilityTags.HasAny(withoutTags);
                    if (withTagPass && withoutTagPass)
                    {
                        CancelAbilitySpec(spec, ignore);
                    }
                }
            }
        }

        /// <summary>어빌리티 태그를 막는다. 막은 만큼 풀어야 풀린다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::BlockAbilitiesWithTags</remarks>
        public void BlockAbilitiesWithTags(GameplayTagContainer tags)
        {
            _blockedAbilityTags.UpdateTagCount(tags, 1);
        }

        /// <remarks>UE: UAbilitySystemComponent::UnBlockAbilitiesWithTags</remarks>
        public void UnBlockAbilitiesWithTags(GameplayTagContainer tags)
        {
            _blockedAbilityTags.UpdateTagCount(tags, -1);
        }

        /// <summary>지금 막혀 있는 어빌리티 태그. 읽기 전용으로 쓴다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::GetBlockedAbilityTags</remarks>
        public GameplayTagContainer GetBlockedAbilityTags()
        {
            return _blockedAbilityTags.GetExplicitGameplayTags();
        }

        /// <remarks>UE: UAbilitySystemComponent::IncrementAbilityListLock</remarks>
        public void IncrementAbilityListLock()
        {
            _abilityScopeLockCount++;
        }

        /// <summary>락을 하나 푼다. 마지막 락이 풀리면 보류된 전체 해제, 또는 부여·해제를 처리한다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::DecrementAbilityListLock</remarks>
        public void DecrementAbilityListLock()
        {
            if (--_abilityScopeLockCount != 0)
            {
                return;
            }

            if (_abilityPendingClearAll)
            {
                ClearAllAbilities();

                // 전체 해제는 수명 끝 정리일 가능성이 커서 같은 락 안의 부여보다 우선한다.
                if (_abilityPendingAdds.Count > 0)
                {
                    Debug.LogWarning("[ASC] 같은 스코프 락 안에서 GiveAbility와 ClearAllAbilities가 함께 호출돼 보류된 부여를 버리고 전체 해제를 우선한다.");
                    _abilityPendingAdds.Clear();
                }

                _abilityPendingRemoves.Clear();
            }
            else if (_abilityPendingAdds.Count > 0 || _abilityPendingRemoves.Count > 0)
            {
                // 처리 중 다시 보류될 수 있어 먼저 비운 사본을 돈다.
                var adds = new List<GameplayAbilitySpec>(_abilityPendingAdds);
                var removes = new List<GameplayAbilitySpecHandle>(_abilityPendingRemoves);
                _abilityPendingAdds.Clear();
                _abilityPendingRemoves.Clear();

                foreach (GameplayAbilitySpec spec in adds)
                {
                    GiveAbility(spec);
                }

                foreach (GameplayAbilitySpecHandle handle in removes)
                {
                    ClearAbility(handle);
                }
            }
        }

        // UE TArray::RemoveAtSwap — 마지막 요소를 빈 자리로 옮겨 지운다(순서 보존 안 함).
        private static void RemoveAtSwap<T>(List<T> list, int index)
        {
            int last = list.Count - 1;
            list[index] = list[last];
            list.RemoveAt(last);
        }

        private static bool IsFromSourceEffect(ActiveGameplayEffect effect, GameplayEffectAsset gameplayEffect, AbilitySystemComponent instigatorAbilitySystemComponent)
        {
            GameplayEffectSpec spec = effect.Spec;
            if (spec.Definition != gameplayEffect)
            {
                return false;
            }

            if (ReferenceEquals(instigatorAbilitySystemComponent, null))
            {
                return true;
            }

            GameplayEffectContextHandle context = spec.Context;
            return ReferenceEquals(context.GetInstigator(), instigatorAbilitySystemComponent);
        }

        /// <summary>파괴 직전에 활성 어빌리티를 모두 취소하고 부여된 어빌리티를 모두 해제한다 — 어빌리티가 취소·해제 콜백에서 정리할 기회를 준다.</summary>
        /// <remarks>UE: UAbilitySystemComponent::DestroyActiveState</remarks>
        private void DestroyActiveState()
        {
            // 씬 언로드처럼 함께 파괴되는 중이면 Owner가 먼저 사라졌을 수 있어, 그땐 취소 콜백이 죽은 Owner를 만지지 않게 건너뛴다.
            if (AbilityGameObjectInfo.OwnerGameObject != null && AbilityGameObjectInfo.AbilitySystemComponent != null)
            {
                CancelAllAbilities();
            }

            // 취소가 건너뛰어졌어도 해제는 남은 활성 인스턴스를 EndAbility로 끝낸다.
            ClearAllAbilities();
        }

        /// <remarks>UE: UAbilitySystemComponent::CancelAbilitySpec</remarks>
        private void CancelAbilitySpec(GameplayAbilitySpec spec, GameplayAbility ignore = null)
        {
            // 취소로 끝난 Per Execution 인스턴스는 Spec에서 빠지므로 사본을 돈다.
            var instances = new List<GameplayAbility>(spec.GetAbilityInstances());
            foreach (GameplayAbility instance in instances)
            {
                if (instance != ignore)
                {
                    instance.CancelAbility(spec.Handle, AbilityGameObjectInfo);
                }
            }
        }
    }
}
