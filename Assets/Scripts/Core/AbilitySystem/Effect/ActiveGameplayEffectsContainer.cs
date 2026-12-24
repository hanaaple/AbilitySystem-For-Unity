using System;
using System.Collections.Generic;
using Core.AbilitySystem.Attribute;
using Core.AbilitySystem.Tag;
using UnityEngine;

namespace Core.AbilitySystem.Effect
{
    /// <summary>
    /// 활성 GameplayEffect의 소유·수명·실행·집계를 한 경계에 모은다(ASC는 얇은 위임 래퍼만 남긴다).
    /// 어트리뷰트별 <see cref="AttributeAggregator"/>를 소유하고 CurrentValue는 <see cref="AttributeAggregator.Evaluate"/>로만 계산된다 — persistent(period 0) GE는 aggregator에 mod를 등록/해제, Instant/Periodic은 BaseValue를 영구 변경.
    /// AttributeData의 Base/Current는 aggregator 결과 미러(Inspector·핸들 조회용)이고 저장은 Owner의 <see cref="AttributeSet"/> 책임. 재계산은 <see cref="AttributeAggregator.OnDirty"/> 구독으로 바뀐 어트리뷰트만 몰아 처리한다.
    /// </summary>
    public class ActiveGameplayEffectsContainer
    {
        // 만료 시각과 이만큼 안이면 같은 시각으로 본다 — 만료 판정과 만료 때 마지막 주기 실행 판정에 쓴다(UE: KINDA_SMALL_NUMBER).
        private const double ExpirationTolerance = 1e-4;

        // 활성 이펙트 핸들 발급기. ASC 간 전역 유일성을 위해 static.
        private static int HandleIdCounter;

        private readonly AbilitySystemComponent _owner;
        private readonly Dictionary<ActiveGameplayEffectHandle, ActiveGameplayEffect> _activeGameplayEffects = new();

        // 지연 생성 — 처음 mod를 받거나 base가 바뀔 때 AttributeData.BaseValue로 시드해 만든다.
        private readonly Dictionary<GameplayAttributeHandle, AttributeAggregator> _attributeAggregatorMap = new();

        private readonly Dictionary<GameplayAttributeHandle, GameplayAttributeValueChangeEvent> _attributeValueChangeDelegates = new();

        // ApplyModToAttribute가 Base를 바꾸기 직전에 넣고, 그 변경이 dirty를 거쳐 닿는 InternalUpdateNumericalAttribute가 값 변경 이벤트에 실어 보낸 뒤 비운다.
        // Base 변경 API에 원인 인자가 없어 그 사이를 필드로 건넌다(dirty 전파가 동기라 성립).
        private GameplayEffectModCallbackData _currentModCallbackData;

        // Tick이 도는 활성 GE 사본 — 주기 실행 콜백이 GE를 걸거나 지워 목록이 바뀔 수 있다.
        private readonly List<ActiveGameplayEffect> _tickBuffer = new();

        // Tick에서 만료 핸들을 모으는 스크래치(순회 중 제거 방지).
        private readonly List<ActiveGameplayEffectHandle> _expiredEffects = new();

        // 적용 시각과 Tick 시각을 같은 시계로 재야, 프레임 도중(이 컨테이너의 Tick보다 먼저) 적용된 이펙트가 그 프레임 시간을 잃지 않는다.
        // 큰 시각 값에서도 주기·만료 경계가 흔들리지 않게 double로 잰다(UE FTimerManager도 double)
        private Func<double> _worldTimeSource = () => Time.timeAsDouble;

        /// <summary>이 컨테이너를 가진 ASC(적용 대상).</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::Owner</remarks>
        public AbilitySystemComponent Owner => _owner;

        /// <summary>읽기 전용 뷰 — 에디터 관측 도구가 활성 목록을 훑는 통로.</summary>
        public IReadOnlyDictionary<ActiveGameplayEffectHandle, ActiveGameplayEffect> ActiveGameplayEffects => _activeGameplayEffects;

        public ActiveGameplayEffectsContainer(AbilitySystemComponent owner)
        {
            _owner = owner;
        }

        /// <summary>GE 수명(적용 시각·만료·주기)을 재는 현재 시각. 기본은 <see cref="Time.timeAsDouble"/>.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::GetWorldTime</remarks>
        public double GetWorldTime()
        {
            return _worldTimeSource();
        }

        /// <summary>시각을 읽는 곳을 바꾼다 — Play 모드가 아니라 <see cref="Time.timeAsDouble"/>이 흐르지 않는 에디터 셀프체크가 시간을 직접 흘릴 때 쓴다.</summary>
        internal void SetWorldTimeSource(Func<double> worldTimeSource)
        {
            _worldTimeSource = worldTimeSource;
        }

        /// <summary>핸들의 활성 GE. 없으면(제거됐거나 Instant) null.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::GetActiveGameplayEffect</remarks>
        public ActiveGameplayEffect GetActiveGameplayEffect(ActiveGameplayEffectHandle handle)
        {
            return _activeGameplayEffects.GetValueOrDefault(handle);
        }

        /// <remarks>UE: FActiveGameplayEffectsContainer::GetActiveEffects</remarks>
        public List<ActiveGameplayEffectHandle> GetActiveEffects(GameplayEffectQuery query)
        {
            var handles = new List<ActiveGameplayEffectHandle>();
            foreach (ActiveGameplayEffect effect in _activeGameplayEffects.Values)
            {
                if (query.Matches(effect))
                {
                    handles.Add(effect.Handle);
                }
            }

            return handles;
        }

        /// <summary>질의에 맞는 GE의 스택 수 합. 꺼진 GE는 <paramref name="enforceOnGoingCheck"/>가 true면 세지 않는다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::GetActiveEffectCount</remarks>
        public int GetActiveEffectCount(GameplayEffectQuery query, bool enforceOnGoingCheck = true)
        {
            int count = 0;
            foreach (ActiveGameplayEffect effect in _activeGameplayEffects.Values)
            {
                if ((!effect.IsInhibited || !enforceOnGoingCheck) && query.Matches(effect))
                {
                    count += effect.Spec.StackCount;
                }
            }

            return count;
        }

        /// <remarks>UE: FActiveGameplayEffectsContainer::GetActiveEffectsTimeRemaining</remarks>
        public List<float> GetActiveEffectsTimeRemaining(GameplayEffectQuery query)
        {
            double worldTime = GetWorldTime();
            var times = new List<float>();
            foreach (ActiveGameplayEffect effect in _activeGameplayEffects.Values)
            {
                if (query.Matches(effect))
                {
                    times.Add(effect.GetTimeRemaining(worldTime));
                }
            }

            return times;
        }

        /// <remarks>UE: FActiveGameplayEffectsContainer::GetActiveEffectsDuration</remarks>
        public List<float> GetActiveEffectsDuration(GameplayEffectQuery query)
        {
            var durations = new List<float>();
            foreach (ActiveGameplayEffect effect in _activeGameplayEffects.Values)
            {
                if (query.Matches(effect))
                {
                    durations.Add(effect.GetDuration());
                }
            }

            return durations;
        }

        /// <remarks>UE: FActiveGameplayEffectsContainer::GetActiveEffectsTimeRemainingAndDuration</remarks>
        public List<(float TimeRemaining, float Duration)> GetActiveEffectsTimeRemainingAndDuration(GameplayEffectQuery query)
        {
            double worldTime = GetWorldTime();
            var results = new List<(float TimeRemaining, float Duration)>();
            foreach (ActiveGameplayEffect effect in _activeGameplayEffects.Values)
            {
                if (query.Matches(effect))
                {
                    results.Add((effect.GetTimeRemaining(worldTime), effect.GetDuration()));
                }
            }

            return results;
        }

        /// <summary>
        /// 질의에 맞는 GE 중 가장 늦게 끝나는 시각과 그 지속시간을 낸다. 하나라도 끝나는 시간이 없으면 둘 다 <see cref="GameplayEffectConstants.InfiniteDuration"/>.
        /// <paramref name="instigators"/>에는 맞는 GE의 시전자를 겹치지 않게 더한다.
        /// </summary>
        /// <returns>맞는 GE가 하나라도 있었는지.</returns>
        /// <remarks>UE: FActiveGameplayEffectsContainer::GetActiveEffectsEndTimeAndDuration</remarks>
        public bool GetActiveEffectsEndTimeAndDuration(GameplayEffectQuery query, out double endTime, out float duration, List<AbilitySystemComponent> instigators)
        {
            endTime = 0d;
            duration = 0f;
            bool foundSomething = false;

            foreach (ActiveGameplayEffect effect in _activeGameplayEffects.Values)
            {
                if (!query.Matches(effect))
                {
                    continue;
                }

                foundSomething = true;

                double thisEndTime = effect.GetEndTime();
                if (thisEndTime <= GameplayEffectConstants.InfiniteDuration)
                {
                    endTime = GameplayEffectConstants.InfiniteDuration;
                    duration = GameplayEffectConstants.InfiniteDuration;
                    return true;
                }

                if (thisEndTime > endTime)
                {
                    endTime = thisEndTime;
                    duration = effect.GetDuration();
                }

                GameplayEffectContextHandle context = effect.Spec.Context;
                AbilitySystemComponent instigator = context.GetInstigator();
                if (!instigators.Contains(instigator))
                {
                    instigators.Add(instigator);
                }
            }

            return foundSomething;
        }

        /// <remarks>UE: FActiveGameplayEffectsContainer::GetActiveEffectsEndTime</remarks>
        public double GetActiveEffectsEndTime(GameplayEffectQuery query, List<AbilitySystemComponent> instigators)
        {
            GetActiveEffectsEndTimeAndDuration(query, out double endTime, out _, instigators);
            return endTime;
        }

        /// <summary>질의에 맞는 GE에서 스택을 <paramref name="stacksToRemove"/>개씩 뺀다. 0 이하거나 남는 스택이 없으면 GE를 제거한다.</summary>
        /// <returns>스택을 빼거나 제거한 GE 수.</returns>
        /// <remarks>UE: FActiveGameplayEffectsContainer::RemoveActiveEffects</remarks>
        public int RemoveActiveEffects(GameplayEffectQuery query, int stacksToRemove = -1)
        {
            // 제거가 태그 변화로 다른 GE 제거를 부를 수 있어 먼저 핸들을 모은다. 이미 빠진 핸들은 RemoveActiveGameplayEffect가 false를 낸다
            List<ActiveGameplayEffectHandle> matchedHandles = GetActiveEffects(query);

            int numRemoved = 0;
            foreach (ActiveGameplayEffectHandle handle in matchedHandles)
            {
                if (RemoveActiveGameplayEffect(handle, stacksToRemove))
                {
                    numRemoved++;
                }
            }

            return numRemoved;
        }

        /// <summary>활성 GE의 레벨을 바꾸고 magnitude를 다시 계산해 aggregator에 반영한다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::SetActiveGameplayEffectLevel</remarks>
        public void SetActiveGameplayEffectLevel(ActiveGameplayEffectHandle handle, float newLevel)
        {
            ActiveGameplayEffect effect = GetActiveGameplayEffect(handle);
            if (effect == null || Mathf.Approximately(effect.Spec.Level, newLevel))
            {
                return;
            }

            bool wasPeriodic = effect.Spec.Period > 0f;
            bool modsWereApplied = AreModsApplied(effect);
            effect.Spec.SetLevel(newLevel);
            effect.Spec.CalculateModifierMagnitudes();

            // 주기는 레벨로 정해져, 새 레벨이 주기 GE 여부를 뒤집을 수 있다
            if (wasPeriodic != (effect.Spec.Period > 0f))
            {
                ApplyPeriodicFlip(effect, effect.Spec, modsWereApplied);
                return;
            }

            UpdateAllAggregatorModMagnitudes(effect);
        }

        /// <summary>활성 GE의 SetByCaller 값 하나를 바꾸고 magnitude를 다시 계산해 aggregator에 반영한다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::UpdateActiveGameplayEffectSetByCallerMagnitude</remarks>
        public void UpdateActiveGameplayEffectSetByCallerMagnitude(ActiveGameplayEffectHandle handle, GameplayTag setByCallerTag, float newValue)
        {
            ActiveGameplayEffect effect = GetActiveGameplayEffect(handle);
            if (effect == null)
            {
                return;
            }

            effect.Spec.SetSetByCallerMagnitude(setByCallerTag, newValue);
            effect.Spec.CalculateModifierMagnitudes();
            UpdateAllAggregatorModMagnitudes(effect);
        }

        /// <summary>활성 GE의 SetByCaller 값 여러 개를 바꾸고 magnitude를 한 번만 다시 계산해 aggregator에 반영한다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::UpdateActiveGameplayEffectSetByCallerMagnitudes</remarks>
        public void UpdateActiveGameplayEffectSetByCallerMagnitudes(ActiveGameplayEffectHandle handle, IReadOnlyDictionary<GameplayTag, float> newSetByCallerValues)
        {
            ActiveGameplayEffect effect = GetActiveGameplayEffect(handle);
            if (effect == null)
            {
                return;
            }

            foreach (KeyValuePair<GameplayTag, float> pair in newSetByCallerValues)
            {
                effect.Spec.SetSetByCallerMagnitude(pair.Key, pair.Value);
            }

            effect.Spec.CalculateModifierMagnitudes();
            UpdateAllAggregatorModMagnitudes(effect);
        }

        /// <summary>
        /// GE의 AddBase 모디파이어를 지금 적용해도 어트리뷰트가 음수가 되지 않는지(코스트 확인용). 다른 연산은 보지 않고, 어트리뷰트 세트가 없는 어트리뷰트는 건너뛴다.
        /// </summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::CanApplyAttributeModifiers</remarks>
        public bool CanApplyAttributeModifiers(GameplayEffectAsset effect, float level, GameplayEffectContextHandle context)
        {
            var spec = new GameplayEffectSpec(effect, context, level);
            spec.CalculateModifierMagnitudes();

            IReadOnlyList<GameplayModifier> modifiers = effect.Modifiers;
            for (int i = 0; i < spec.Modifiers.Length; i++)
            {
                GameplayModifier modifier = modifiers[i];
                if (modifier.Operation != GameplayModifierOperation.AddBase)
                {
                    continue;
                }

                GameplayAttributeHandle attribute = modifier.ToResolvedAttribute();
                if (!attribute.IsValid || _owner.GetAttributeSet(attribute) == null)
                {
                    continue;
                }

                float currentValue = GetAttributeCurrentValue(attribute);
                float costValue = spec.Modifiers[i].EvaluatedMagnitude;
                if (currentValue + costValue < 0f)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Spec을 Owner에게 적용한다. Instant는 즉시 실행 후 Invalid Handle 반환, Duration/Infinite는 핸들 반환 — 거부되거나 적용 중에 GE가 지워졌으면 Invalid.
        /// 적용 경계에서 spec을 한 번 복제해 Target(Owner)을 캡처한다 — 같은 spec을 여러 대상에 적용해도 캡처값이 섞이지 않고, 한 복사본이 캡처→실행→저장을 관통한다.
        /// </summary>
        public ActiveGameplayEffectHandle ApplyGameplayEffectSpec(GameplayEffectSpec spec)
        {
            if (spec == null)
            {
                return ActiveGameplayEffectHandle.Invalid;
            }

            GameplayEffectAsset def = spec.Definition;

            if (!def.CanApply(this, spec))
            {
                return ActiveGameplayEffectHandle.Invalid;
            }

            GameplayEffectSpec appliedSpec = spec.Clone();

            // 대상 태그를 먼저 모아야 아래 magnitude 계산(캡처 평가)이 Target 태그 조건을 판정할 수 있다
            CaptureTargetActorTags(appliedSpec);
            appliedSpec.CaptureAttributeDataFromTarget(_owner);

            if (def.Type == GameplayEffectType.Instant)
            {
                ExecuteActiveEffectsFrom(appliedSpec);
                def.OnApplied(this, appliedSpec);
                _owner.NotifyGameplayEffectAppliedToSelf(appliedSpec.Context.GetInstigator(), appliedSpec, ActiveGameplayEffectHandle.Invalid);
                return ActiveGameplayEffectHandle.Invalid;
            }

            // 같은 GE가 이미 걸려 있으면 새로 만들지 않고 그 GE에 스택을 더한다
            ActiveGameplayEffect stackable = FindStackableActiveGameplayEffect(appliedSpec);
            if (stackable != null)
            {
                return ApplyToExistingStack(stackable, appliedSpec);
            }

            var handle = new ActiveGameplayEffectHandle(++HandleIdCounter, _owner);
            var active = new ActiveGameplayEffect(handle, appliedSpec, _owner, GetWorldTime());
            _activeGameplayEffects.Add(active.Handle, active);

            // UE는 새로 만들 때도 스택 수 0에서 넘치는지 처리한다 — 상한과 상관없이 OverflowEffects를 걸고, 거부되면 효과를 건 적 없는 이 GE를 지우거나(Clear) 남긴 채 실패한다
            if (!HandleActiveGameplayEffectStackOverflow(active, 0, appliedSpec) || !_activeGameplayEffects.ContainsKey(active.Handle))
            {
                return ActiveGameplayEffectHandle.Invalid;
            }

            if (def.StackLimitCount > 0)
            {
                appliedSpec.SetStackCount(Mathf.Min(appliedSpec.StackCount, def.StackLimitCount));
            }

            CalculateFinalDuration(appliedSpec, 0f);

            InternalOnActiveGameplayEffectAdded(active);

            def.OnApplied(this, appliedSpec);
            _owner.NotifyGameplayEffectAppliedToSelf(appliedSpec.Context.GetInstigator(), appliedSpec, handle);

            // UE는 이 실행을 다음 틱으로 미뤄 부여 태그·OnApplied·적용 알림이 먼저다. 바로 실행하는 우리도 그 뒤에 둬 같은 상태·순서를 보게 한다.
            if (appliedSpec.Period > 0f && def.ExecutePeriodicEffectOnApplication)
            {
                InternalExecutePeriodicGameplayEffect(active);
            }

            return handle;
        }

        /// <summary>
        /// 핸들의 활성 GE에서 스택을 <paramref name="stacksToRemove"/>개 뺀다. 0 이하거나 남는 스택이 없으면 GE를 제거하고 Owner에 건 효과(modifier·부여 태그)를 거둔다.
        /// </summary>
        /// <returns>핸들의 활성 GE가 있었는지(스택만 뺐어도 true).</returns>
        /// <remarks>UE: FActiveGameplayEffectsContainer::RemoveActiveGameplayEffect</remarks>
        public bool RemoveActiveGameplayEffect(ActiveGameplayEffectHandle handle, int stacksToRemove = -1)
        {
            if (!handle.IsValid || !_activeGameplayEffects.TryGetValue(handle, out ActiveGameplayEffect active))
            {
                return false;
            }

            int startingStackCount = active.Spec.StackCount;
            if (stacksToRemove > 0 && startingStackCount > stacksToRemove)
            {
                active.Spec.SetStackCount(startingStackCount - stacksToRemove);
                OnStackCountChange(active, startingStackCount, active.Spec.StackCount);
                return true;
            }

            _activeGameplayEffects.Remove(handle);

            // 꺼진 GE는 끌 때 이미 효과를 거뒀다
            if (!active.IsInhibited)
            {
                RemoveActiveGameplayEffectGrantedTagsAndModifiers(active);
            }

            // UE InternalOnActiveGameplayEffectRemoved처럼 효과를 거둔 뒤 알린다
            active.EventSet.BroadcastEffectRemoved(active);
            _owner.NotifyAnyGameplayEffectRemoved(active);

            return true;
        }

        /// <summary>활성 GE를 끄거나 켠다. 끄면 modifier·부여 태그를 거두고 켜면 다시 건다. 제거하지는 않는다.</summary>
        /// <returns>계속 쓸 수 있는 핸들. 효과를 걸거나 거두는 중에 GE가 제거됐으면 Invalid.</returns>
        /// <remarks>UE: UAbilitySystemComponent::SetActiveGameplayEffectInhibit</remarks>
        internal ActiveGameplayEffectHandle SetActiveGameplayEffectInhibit(ActiveGameplayEffectHandle handle, bool inhibit)
        {
            if (!handle.IsValid || !_activeGameplayEffects.TryGetValue(handle, out ActiveGameplayEffect active))
            {
                Debug.LogError("[ASC] SetActiveGameplayEffectInhibit에 활성 GE가 아닌 핸들이 들어왔습니다.");
                return ActiveGameplayEffectHandle.Invalid;
            }

            if (active.IsInhibited != inhibit)
            {
                active.IsInhibited = inhibit;

                if (inhibit)
                {
                    RemoveActiveGameplayEffectGrantedTagsAndModifiers(active);
                }
                else
                {
                    AddActiveGameplayEffectGrantedTagsAndModifiers(active);
                }

                // 부여 태그가 바뀌면 태그 이벤트를 받은 쪽이 이 GE를 제거할 수 있다
                if (!_activeGameplayEffects.ContainsKey(handle))
                {
                    return ActiveGameplayEffectHandle.Invalid;
                }
            }

            return handle;
        }

        /// <summary>
        /// 활성 이펙트의 주기 실행과 Duration 만료를 처리한다. <see cref="AbilitySystemTicker"/>가 프레임마다 ASC를 거쳐 부른다.
        /// 이펙트마다 적용(또는 지난 Tick) 뒤에 흐른 시간만 센다 — 같은 프레임에 이 Tick보다 먼저 적용된 이펙트는 0초가 흐른 것으로 본다.
        /// Tick 도중 걸린 이펙트는 다음 Tick부터 처리하고, 아직 처리하지 않았는데 제거된 이펙트는 건너뛴다.
        /// </summary>
        public void Tick()
        {
            if (_activeGameplayEffects.Count == 0)
            {
                return;
            }

            double worldTime = GetWorldTime();
            _expiredEffects.Clear();
            _tickBuffer.Clear();
            _tickBuffer.AddRange(_activeGameplayEffects.Values);

            foreach (ActiveGameplayEffect active in _tickBuffer)
            {
                if (!_activeGameplayEffects.ContainsKey(active.Handle))
                {
                    continue;
                }

                GameplayEffectAsset def = active.Spec.Definition;

                // 다음 실행 시각을 절대값으로 예약하고 그 시각을 넘으면 실행한다 — 경과를 쌓지 않아 경계가 오차에 흔들리지 않는다.
                // 한 Tick에 여러 주기가 지났으면 밀린 만큼 실행한다.
                float period = active.Spec.Period;
                if (period > 0f && worldTime > active.NextPeriodWorldTime)
                {
                    int callCount = (int)((worldTime - active.NextPeriodWorldTime) / period) + 1;
                    active.NextPeriodWorldTime += callCount * (double)period;
                    for (int i = 0; i < callCount && _activeGameplayEffects.ContainsKey(active.Handle); i++)
                    {
                        InternalExecutePeriodicGameplayEffect(active);
                    }

                    if (!_activeGameplayEffects.ContainsKey(active.Handle))
                    {
                        continue;
                    }
                }

                if (IsDurationExpired(active, worldTime))
                {
                    if (def.StackExpirationPolicy == GameplayEffectStackingExpirationPolicy.RefreshDuration)
                    {
                        RestartActiveGameplayEffectDuration(active);
                    }
                    else
                    {
                        _expiredEffects.Add(active.Handle);
                    }
                }
            }

            _tickBuffer.Clear();

            foreach (ActiveGameplayEffectHandle expired in _expiredEffects)
            {
                ExpireActiveGameplayEffect(expired, worldTime);
            }
        }

        /// <summary>Duration GE가 만료 시각을 지났거나 그 시각과 거의 같은지.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::CheckDuration의 IsNearlyZero 판정</remarks>
        private static bool IsDurationExpired(ActiveGameplayEffect active, double worldTime)
        {
            GameplayEffectAsset def = active.Spec.Definition;
            return def.Type == GameplayEffectType.Duration && active.GetEndTime() - worldTime <= ExpirationTolerance;
        }

        /// <summary>
        /// 지속 시간이 끝난 GE를 만료 정책대로 처리한다 — 스택 하나만 빼고 지속 시간을 다시 시작하거나(마지막 스택이면 제거), 통째로 제거한다.
        /// 이 GE가 사라지는 경우(통째로 제거, 마지막 스택)에 다음 주기 실행이 만료 시각과 겹치면 지우기 전에 한 번 실행한다.
        /// </summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::CheckDuration의 만료 분기·CheckForFinalPeriodicExec</remarks>
        private void ExpireActiveGameplayEffect(ActiveGameplayEffectHandle handle, double worldTime)
        {
            ActiveGameplayEffect active = GetActiveGameplayEffect(handle);

            // 같은 Tick에 먼저 만료된 GE의 콜백이 이 GE를 지웠거나 지속 시간을 갱신했을 수 있다.
            if (active == null || !IsDurationExpired(active, worldTime))
            {
                return;
            }

            GameplayEffectAsset def = active.Spec.Definition;
            bool removesEffect = def.StackExpirationPolicy == GameplayEffectStackingExpirationPolicy.ClearEntireStack || active.Spec.StackCount == 1;
            if (removesEffect && active.Spec.Period > 0f && active.NextPeriodWorldTime - worldTime <= ExpirationTolerance)
            {
                InternalExecutePeriodicGameplayEffect(active);

                // 마지막 실행이 이 GE를 지웠을 수 있다(대상이 죽어 정리되는 등).
                if (!_activeGameplayEffects.ContainsKey(handle))
                {
                    return;
                }
            }

            if (def.StackExpirationPolicy == GameplayEffectStackingExpirationPolicy.RemoveSingleStackAndRefreshDuration)
            {
                RemoveActiveGameplayEffect(handle, 1);
                RestartActiveGameplayEffectDuration(active);
            }
            else
            {
                RemoveActiveGameplayEffect(handle);
            }
        }

        /// <summary>어트리뷰트의 CurrentValue를 재계산한다. <paramref name="gameplayAttributeHandle"/>는 구독 시 캡처해 넘긴다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::OnAttributeAggregatorDirty</remarks>
        internal void OnAttributeAggregatorDirty(AttributeAggregator aggregator, GameplayAttributeHandle gameplayAttributeHandle)
        {
            // UE처럼 Source/Target 태그 없이 계산한다. 소유 태그에 따라 켜고 끄는 것은 GE 단위 Ongoing Tag Requirements가 맡는다
            float newValue = aggregator.Evaluate(default);

            AttributeSet attributeSet = _owner.GetAttributeSet(gameplayAttributeHandle);
            if (attributeSet == null)
            {
                return;
            }

            InternalUpdateNumericalAttribute(gameplayAttributeHandle, attributeSet, newValue);
        }

        /// <summary>어트리뷰트의 값 변경 이벤트를 찾거나 없으면 만들어 반환한다 — 구독자는 반환값에 핸들러를 건다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::GetGameplayAttributeValueChangeDelegate</remarks>
        public GameplayAttributeValueChangeEvent GetGameplayAttributeValueChangeDelegate(GameplayAttributeHandle attributeHandle)
        {
            if (!_attributeValueChangeDelegates.TryGetValue(attributeHandle, out GameplayAttributeValueChangeEvent attributeChanged))
            {
                attributeChanged = new GameplayAttributeValueChangeEvent();
                _attributeValueChangeDelegates.Add(attributeHandle, attributeChanged);
            }

            return attributeChanged;
        }

        /// <summary>
        /// <paramref name="changedAggregator"/>에 non-snapshot으로 의존하는 활성 GE의 magnitude를 라이브로 재평가하고,
        /// 대상 aggregator에서 그 GE의 mod를 빼고 다시 넣어 반영한다. 그 갱신이 대상을 dirty시켜 재계산·연쇄된다.
        /// </summary>
        internal void OnMagnitudeDependencyChange(ActiveGameplayEffectHandle handle, AttributeAggregator changedAggregator)
        {
            if (!handle.IsValid || !_activeGameplayEffects.TryGetValue(handle, out ActiveGameplayEffect activeEffect))
            {
                return;
            }

            GameplayEffectSpec spec = activeEffect.Spec;
            GameplayEffectAsset def = spec.Definition;

            // 꺼진 GE·주기 GE는 aggregator에 mod가 없어 magnitude만 갱신한다
            bool mustUpdateAttributeAggregators = !activeEffect.IsInhibited && spec.Period <= 0f;

            HashSet<GameplayAttributeHandle> attributesToUpdate = new HashSet<GameplayAttributeHandle>();

            for (int modIdx = 0; modIdx < spec.Modifiers.Length; modIdx++)
            {
                GameplayModifier modifierDefinition = def.Modifiers[modIdx];
                GameplayEffectModifierMagnitude modifierMagnitude = modifierDefinition.ModifierMagnitude;

                if (modifierMagnitude.AttemptRecalculateMagnitudeFromDependentAggregatorChange(spec, changedAggregator, out float recalculatedMagnitude))
                {
                    spec.Modifiers[modIdx].EvaluatedMagnitude = recalculatedMagnitude;

                    if (mustUpdateAttributeAggregators)
                    {
                        attributesToUpdate.Add(modifierDefinition.ToResolvedAttribute());
                    }
                }
            }

            UpdateAggregatorModMagnitudes(attributesToUpdate, activeEffect);
        }

        /// <summary>어트리뷰트의 aggregator를 찾거나, 없으면 현재 <c>AttributeData.BaseValue</c>로 시드해 지연 생성한다.</summary>
        internal AttributeAggregator FindOrCreateAttributeAggregator(GameplayAttributeHandle handle)
        {
            AttributeAggregator aggregator = FindAggregator(handle);
            if (aggregator == null)
            {
                float seedBase = handle.GetBaseValue(_owner.GetAttributeSet(handle));

                aggregator = new AttributeAggregator(seedBase);

                aggregator.OnDirty += dirtied => _owner.OnAttributeAggregatorDirty(dirtied, handle);

                _attributeAggregatorMap.Add(handle, aggregator);
            }

            return aggregator;
        }

        /// <summary>어트리뷰트의 BaseValue를 반환 — aggregator가 있으면 그 진실을, 없으면 미러(AttributeData)를 읽는다.</summary>
        public float GetAttributeBaseValue(GameplayAttributeHandle handle)
        {
            if (_attributeAggregatorMap.TryGetValue(handle, out AttributeAggregator aggregator))
            {
                return aggregator.GetBaseValue();
            }

            return handle.GetBaseValue(_owner.GetAttributeSet(handle));
        }

        /// <summary>
        /// 어트리뷰트의 CurrentValue를 반환 — 저장값(AttributeData)을 읽는다. aggregator 계산값이 아닌 이유: 저장 직전 <see cref="AttributeSet.PreAttributeChange"/>가
        /// 고친 값(클램프 등)이 조회에도 보여야 한다. 저장값은 aggregator가 바뀔 때마다 <see cref="InternalUpdateNumericalAttribute"/>가 동기로 갱신한다.
        /// </summary>
        /// <remarks>UE: UAbilitySystemComponent::GetNumericAttribute</remarks>
        public float GetAttributeCurrentValue(GameplayAttributeHandle handle)
        {
            return handle.GetCurrentValue(_owner.GetAttributeSet(handle));
        }

        public void SetAttributeBaseValue(GameplayAttributeHandle attributeHandle, float newBaseValue)
        {
            AttributeSet attributeSet = _owner.GetAttributeSet(attributeHandle);

            if (attributeSet == null)
            {
                return;
            }

            float oldBaseValue = 0f;

            attributeSet.PreAttributeBaseChange(attributeHandle, ref newBaseValue);

            oldBaseValue = attributeHandle.GetBaseValue(attributeSet);
            attributeHandle.SetBaseValueRaw(attributeSet, newBaseValue);

            AttributeAggregator aggregator = FindAggregator(attributeHandle);
            if (aggregator != null)
            {
                oldBaseValue = aggregator.GetBaseValue();
                aggregator.SetBaseValue(newBaseValue);
            }
            else
            {
                // aggregator가 없으면 걸린 mod도 없어 CurrentValue가 곧 BaseValue다
                InternalUpdateNumericalAttribute(attributeHandle, attributeSet, newBaseValue);
            }

            attributeSet.PostAttributeBaseChange(attributeHandle, oldBaseValue, newBaseValue);
        }

        /// <summary>스택 설정상 spec과 합쳐질 활성 GE. 같은 정의이고, AggregateBySource면 시전자 ASC까지 같아야 한다. 없으면 null.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::FindStackableActiveGameplayEffect</remarks>
        private ActiveGameplayEffect FindStackableActiveGameplayEffect(GameplayEffectSpec spec)
        {
            GameplayEffectAsset def = spec.Definition;
            GameplayEffectStackingType stackingType = def.StackingType;
            if (stackingType == GameplayEffectStackingType.None || def.Type == GameplayEffectType.Instant)
            {
                return null;
            }

            AbilitySystemComponent source = spec.Context.GetInstigator();
            foreach (ActiveGameplayEffect active in _activeGameplayEffects.Values)
            {
                if (active.Spec.Definition != def)
                {
                    continue;
                }

                if (stackingType == GameplayEffectStackingType.AggregateByTarget || (source != null && source == active.Spec.Context.GetInstigator()))
                {
                    return active;
                }
            }

            return null;
        }

        /// <summary>합쳐지는 GE에 새 적용의 스택을 더하고(상한까지) Spec을 새 적용 것으로 바꾼 뒤, 정책대로 지속 시간·주기를 다시 센다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::ApplyGameplayEffectSpec의 스택 분기</remarks>
        private ActiveGameplayEffectHandle ApplyToExistingStack(ActiveGameplayEffect stackable, GameplayEffectSpec appliedSpec)
        {
            GameplayEffectAsset def = stackable.Spec.Definition;

            int startingStackCount = stackable.Spec.StackCount;
            int newStackCount = startingStackCount + appliedSpec.StackCount;
            int stackLimit = def.StackLimitCount;

            bool stackCountAtLimit = startingStackCount == stackLimit;
            bool willOverflowStacks = stackLimit > 0 && newStackCount > stackLimit;

            if (stackCountAtLimit || willOverflowStacks)
            {
                bool allowApplication = HandleActiveGameplayEffectStackOverflow(stackable, startingStackCount, appliedSpec);
                if (!allowApplication || !_activeGameplayEffects.ContainsKey(stackable.Handle))
                {
                    return ActiveGameplayEffectHandle.Invalid;
                }
            }

            if (stackLimit > 0)
            {
                newStackCount = Mathf.Min(newStackCount, stackLimit);
            }

            // Spec을 바꾸면 남은 시간이 새 Spec 기준이 되므로 먼저 받아 둔다
            float carryOverDuration = 0f;
            if (def.StackDurationRefreshPolicy == GameplayEffectStackingDurationPolicy.ExtendDuration)
            {
                carryOverDuration = stackable.GetTimeRemaining(GetWorldTime());
            }

            appliedSpec.SetStackCount(newStackCount);
            ReplaceStackedSpec(stackable, appliedSpec);

            if (def.StackDurationRefreshPolicy != GameplayEffectStackingDurationPolicy.NeverRefresh)
            {
                RestartActiveGameplayEffectDuration(stackable);
            }

            CalculateFinalDuration(appliedSpec, carryOverDuration);

            bool resetPeriod = def.StackPeriodResetPolicy == GameplayEffectStackingPeriodPolicy.ResetOnSuccessfulApplication && stackable.Spec.Period > 0f;
            if (resetPeriod)
            {
                stackable.NextPeriodWorldTime = GetWorldTime() + stackable.Spec.Period;
            }

            // ReplaceStackedSpec이 새 스택 수로 mod를 이미 다시 걸어 알림만 한다
            ActiveGameplayEffectHandle handle = stackable.Handle;
            BroadcastStackCountChange(stackable, startingStackCount);

            def.OnApplied(this, appliedSpec);
            _owner.NotifyGameplayEffectAppliedToSelf(appliedSpec.Context.GetInstigator(), appliedSpec, handle);

            // UE는 주기를 다시 걸 때 "적용 시 실행"도 다시 예약한다
            if (resetPeriod && def.ExecutePeriodicEffectOnApplication && _activeGameplayEffects.ContainsKey(handle))
            {
                InternalExecutePeriodicGameplayEffect(stackable);
            }

            return handle;
        }

        /// <summary>스택 수가 바뀐 GE의 mod를 새 스택 수로 다시 걸고, 바뀌었음을 알린다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::OnStackCountChange</remarks>
        private void OnStackCountChange(ActiveGameplayEffect active, int oldStackCount, int newStackCount)
        {
            if (oldStackCount != newStackCount)
            {
                UpdateAllAggregatorModMagnitudes(active);
            }

            BroadcastStackCountChange(active, oldStackCount);
        }

        /// <summary>부여 태그의 AnyCountChange 구독자와 GE의 스택 이벤트에 스택 수가 바뀌었음을 알린다.</summary>
        private void BroadcastStackCountChange(ActiveGameplayEffect active, int oldStackCount)
        {
            GameplayEffectSpec spec = active.Spec;
            GameplayEffectAsset def = spec.Definition;
            _owner.NotifyTagMapStackCountChange(def.GetGrantedTags());

            ActiveGameplayEffectEvents eventSet = active.EventSet;
            eventSet.BroadcastStackChanged(active.Handle, spec.StackCount, oldStackCount);
        }

        /// <summary>스택이 상한을 넘는 적용을 처리한다 — OverflowEffects를 걸고, 거부하면서 Clear면 기존 GE를 지운다.</summary>
        /// <param name="oldStackCount">적용 전 스택 수. 새로 만드는 GE면 0.</param>
        /// <returns>새 적용을 이어 갈지.</returns>
        /// <remarks>UE: FActiveGameplayEffectsContainer::HandleActiveGameplayEffectStackOverflow</remarks>
        private bool HandleActiveGameplayEffectStackOverflow(ActiveGameplayEffect activeStackable, int oldStackCount, GameplayEffectSpec overflowingSpec)
        {
            GameplayEffectAsset def = activeStackable.Spec.Definition;
            bool allowOverflowApplication = !def.DenyOverflowApplication;
            bool atStackLimit = oldStackCount == def.StackLimitCount;
            bool refreshToLimit = !atStackLimit && !def.ClearStackOnOverflow;

            foreach (GameplayEffectAsset overflowEffect in def.OverflowEffects)
            {
                if (overflowEffect != null)
                {
                    _owner.ApplyGameplayEffectSpecToSelf(new GameplayEffectSpec(overflowEffect, overflowingSpec));
                }
            }

            if (!allowOverflowApplication && def.ClearStackOnOverflow)
            {
                RemoveActiveGameplayEffect(activeStackable.Handle);
            }

            return allowOverflowApplication || refreshToLimit;
        }

        /// <summary>
        /// 합쳐지는 GE의 Spec을 새 적용의 Spec으로 바꾼다 — 레벨·컨텍스트·SetByCaller 값·magnitude가 새 적용 기준이 된다.
        /// 걸려 있는 mod는 핸들로 찾아 새 magnitude로 다시 걸고, 라이브 캡처 연결도 새 Spec 것으로 옮긴다. 꺼진 GE는 다시 켤 때 새 Spec으로 건다.
        /// </summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::ApplyGameplayEffectSpec의 스택 분기(ExistingStackableGE->Spec = Spec)</remarks>
        private void ReplaceStackedSpec(ActiveGameplayEffect stackable, GameplayEffectSpec appliedSpec)
        {
            GameplayEffectSpec oldSpec = stackable.Spec;
            bool modsWereApplied = AreModsApplied(stackable);
            stackable.Spec = appliedSpec;

            // 주기는 레벨로 정해져, 레벨이 다른 적용이 주기 GE 여부를 뒤집을 수 있다
            if ((oldSpec.Period > 0f) != (appliedSpec.Period > 0f))
            {
                ApplyPeriodicFlip(stackable, oldSpec, modsWereApplied);
                return;
            }

            if (modsWereApplied)
            {
                oldSpec.CapturedRelevantAttributes.UnregisterLinkedAggregatorCallbacks(stackable.Handle);
                appliedSpec.CapturedRelevantAttributes.RegisterLinkedAggregatorCallbacks(stackable.Handle);
                UpdateAllAggregatorModMagnitudes(stackable);
            }
        }

        /// <summary>
        /// 주기 GE 여부가 뒤집힌 활성 GE의 mod·캡처 연결을 새 상태에 맞춰 넣거나 뺀다. 주기 시계는 지금부터 다시 센다.
        /// 부여 태그는 주기와 무관하게 걸려 있으므로 건드리지 않는다 — 뺐다 넣으면 태그 이벤트가 헛돌아 태그 조건 GE·어빌리티가 반응한다.
        /// </summary>
        /// <param name="oldSpec">뒤집히기 전에 mod·연결을 걸었던 Spec. 같은 Spec의 레벨만 바뀌었으면 현재 Spec.</param>
        /// <param name="modsWereApplied">뒤집히기 전 <see cref="AreModsApplied"/>.</param>
        private void ApplyPeriodicFlip(ActiveGameplayEffect active, GameplayEffectSpec oldSpec, bool modsWereApplied)
        {
            ActiveGameplayEffectHandle handle = active.Handle;
            if (modsWereApplied)
            {
                RemoveSpecMods(handle, oldSpec);
                oldSpec.CapturedRelevantAttributes.UnregisterLinkedAggregatorCallbacks(handle);
            }
            else if (AreModsApplied(active))
            {
                AddSpecMods(handle, active.Spec);
                active.Spec.CapturedRelevantAttributes.RegisterLinkedAggregatorCallbacks(handle);
            }

            // 주기 아님으로 걸려 있던 동안의 시간을 밀린 실행으로 치지 않는다
            active.NextPeriodWorldTime = GetWorldTime() + active.Spec.Period;
        }

        /// <summary>mod·캡처 연결이 aggregator에 걸려 있는지 — <see cref="AddActiveGameplayEffectGrantedTagsAndModifiers"/>가 거는 조건과 같다.</summary>
        private static bool AreModsApplied(ActiveGameplayEffect active)
        {
            return !active.IsInhibited && active.Spec.Period <= 0f;
        }

        /// <summary>
        /// 적용되는 Spec의 지속 시간을 확정한다 — 정의로 다시 계산하고(잠긴 Spec은 그대로), 넘겨받은 남은 시간을 더하고, 이 Spec으로 계산한 최대 지속 시간에서 자른다(0 이하면 제한 없음).
        /// Duration 타입이 아니거나 지속 시간이 0이면 그대로 둔다. Target 캡처 뒤에 불러야 지속 시간·최대 지속 시간의 캡처 계산이 된다.
        /// </summary>
        /// <param name="carryOverDuration">합쳐지는 GE에서 넘겨받은 남은 시간(ExtendDuration). 0 이하면 더하지 않는다.</param>
        /// <remarks>UE: FActiveGameplayEffectsContainer::ApplyGameplayEffectSpec의 지속 시간 계산(재계산·CarryOverDuration·MaxDuration)</remarks>
        private static void CalculateFinalDuration(GameplayEffectSpec appliedSpec, float carryOverDuration)
        {
            GameplayEffectAsset def = appliedSpec.Definition;
            if (def.Type != GameplayEffectType.Duration)
            {
                return;
            }

            // 대상 어트리뷰트로 정하는 지속 시간은 Target 캡처를 마친 지금 계산된다
            if (appliedSpec.AttemptCalculateDurationFromDef(out float defDuration))
            {
                appliedSpec.SetDuration(defDuration, false);
            }

            float finalDuration = appliedSpec.Duration;
            if (finalDuration <= 0f)
            {
                return;
            }

            if (carryOverDuration > 0f)
            {
                finalDuration += carryOverDuration;
            }

            // 새 적용 Spec의 레벨·SetByCaller로 계산한 값이 이전 적용 것보다 우선한다. 계산하지 못하면(캡처 없음) 0 = 제한 없음
            appliedSpec.AttemptCalculateMaxDurationFromDef(out float maxDuration);
            if (maxDuration > 0f && finalDuration > maxDuration)
            {
                finalDuration = maxDuration;
            }

            // UE는 잠긴 Spec이면 이 값을 Spec에 넣지 못하고 만료 타이머에만 쓴다. 여기선 만료를 Spec 지속 시간으로 판정하므로 잠금과 상관없이 넣는다
            appliedSpec.SetFinalDuration(finalDuration);
        }

        /// <summary>지속 시간을 지금부터 다시 센다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::RestartActiveGameplayEffectDuration</remarks>
        private void RestartActiveGameplayEffectDuration(ActiveGameplayEffect active)
        {
            active.StartWorldTime = GetWorldTime();
        }

        /// <summary>새 활성 GE를 GE Component에 알리고, 켜져야 하는지에 따라 효과를 건다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::InternalOnActiveGameplayEffectAdded</remarks>
        private void InternalOnActiveGameplayEffectAdded(ActiveGameplayEffect active)
        {
            GameplayEffectAsset def = active.Spec.Definition;
            bool shouldBeActive = def.OnAddedToActiveContainer(this, active);

            // 꺼진 상태에서 시작해야 켤 때 상태 변화로 보고 효과를 건다
            active.IsInhibited = true;
            SetActiveGameplayEffectInhibit(active.Handle, !shouldBeActive);
        }

        /// <summary>
        /// 활성 GE의 효과를 Owner에 건다 — period 0이면 modifier를 aggregator에 등록(등록이 OnDirty를 울려 CurrentValue가 재계산됨), period와 상관없이 부여 태그를 올린다.
        /// <see cref="RemoveActiveGameplayEffectGrantedTagsAndModifiers"/>와 짝 — 한쪽에 넣은 것은 다른 쪽에서 빼야 한다.
        /// </summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::AddActiveGameplayEffectGrantedTagsAndModifiers</remarks>
        private void AddActiveGameplayEffectGrantedTagsAndModifiers(ActiveGameplayEffect active)
        {
            ActiveGameplayEffectHandle handle = active.Handle;
            GameplayEffectSpec spec = active.Spec;
            GameplayEffectAsset def = spec.Definition;

            if (spec.Period <= 0f)
            {
                AddSpecMods(handle, spec);

                spec.CapturedRelevantAttributes.RegisterLinkedAggregatorCallbacks(handle);
            }

            GameplayTagContainer grantedTags = def.GetGrantedTags();
            _owner.UpdateTagMap(grantedTags, 1);
        }

        /// <summary>활성 GE가 Owner에 건 효과를 거둔다 — period 0이면 modifier 해제 후 영향 어트리뷰트 재계산, 부여 태그를 내린다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::RemoveActiveGameplayEffectGrantedTagsAndModifiers</remarks>
        private void RemoveActiveGameplayEffectGrantedTagsAndModifiers(ActiveGameplayEffect active)
        {
            ActiveGameplayEffectHandle handle = active.Handle;
            GameplayEffectSpec spec = active.Spec;
            GameplayEffectAsset def = spec.Definition;

            if (spec.Period <= 0f)
            {
                RemoveSpecMods(handle, spec);

                // 등록했던 의존자 콜백을 해제한다 — 안 하면 소스 aggregator가 죽은 핸들을 계속 통지하려 한다.
                spec.CapturedRelevantAttributes.UnregisterLinkedAggregatorCallbacks(handle);
            }

            GameplayTagContainer grantedTags = def.GetGrantedTags();
            _owner.UpdateTagMap(grantedTags, -1);
        }

        /// <summary>주기 GE를 한 번 실행한다. 꺼진 GE는 실행하지 않는다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::InternalExecutePeriodicGameplayEffect</remarks>
        private void InternalExecutePeriodicGameplayEffect(ActiveGameplayEffect active)
        {
            if (!active.IsInhibited)
            {
                ExecuteActiveEffectsFrom(active.Spec);
                _owner.NotifyPeriodicGameplayEffectExecuteOnSelf(active.Spec.Context.GetInstigator(), active.Spec, active.Handle);
            }
        }

        /// <summary>
        /// Instant/Periodic GE의 Execute 경로 — Modifier와 Execution을 적용한다. Modifier는 배열 순서대로 BaseValue에
        /// 순차 적용돼 같은 어트리뷰트면 순서가 결과에 영향(persistent와 달리 BaseValue를 영구 변경).
        /// Source·Target 태그 조건을 못 맞춘 modifier는 건너뛴다. Target 태그와 magnitude는 실행할 때마다 다시 읽고 계산한다.
        /// </summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::ExecuteActiveEffectsFrom</remarks>
        private void ExecuteActiveEffectsFrom(GameplayEffectSpec spec)
        {
            CaptureTargetActorTags(spec);
            spec.CalculateModifierMagnitudes();

            TagContainerAggregator capturedSourceTags = spec.CapturedSourceTags;
            TagContainerAggregator capturedTargetTags = spec.CapturedTargetTags;
            GameplayTagContainer sourceActorTags = capturedSourceTags.GetActorTags();
            GameplayTagContainer targetActorTags = capturedTargetTags.GetActorTags();

            // 슬롯은 magnitude만 들고 identity(대상·연산)는 정의가 든다 — 같은 인덱스로 짝지어 읽는다.
            for (int i = 0; i < spec.Modifiers.Length; i++)
            {
                GameplayModifier modDef = spec.Definition.Modifiers[i];

                if (!RequirementsMetOrEmpty(modDef.SourceTags, sourceActorTags) || !RequirementsMetOrEmpty(modDef.TargetTags, targetActorTags))
                {
                    continue;
                }

                GameplayModifierEvaluatedData evaluatedData = new GameplayModifierEvaluatedData(modDef.ToResolvedAttribute(), spec.GetModifierMagnitude(i), modDef.Operation);
                InternalExecuteMod(spec, evaluatedData);
            }

            RunExecutions(spec);

            GameplayEffectAsset def = spec.Definition;
            def.OnExecuted(this, spec);
        }

        private static bool RequirementsMetOrEmpty(GameplayTagRequirements requirements, IReadOnlyGameplayTagContainer tags)
        {
            return requirements == null || requirements.IsEmpty() || requirements.RequirementsMet(tags);
        }

        /// <summary>Spec의 Target 액터 태그를 Owner의 지금 소유 태그로 다시 채운다.</summary>
        // UE는 적용(ApplyGameplayEffectSpec)과 실행(ExecuteActiveEffectsFrom) 양쪽에서 같은 두 줄로 한다
        private void CaptureTargetActorTags(GameplayEffectSpec spec)
        {
            TagContainerAggregator capturedTargetTags = spec.CapturedTargetTags;
            GameplayTagContainer targetActorTags = capturedTargetTags.GetActorTags();
            _owner.GetOwnedGameplayTags(targetActorTags);
        }

        /// <summary>
        /// Execution을 하나씩 실행하고 각 출력을 다음 Execution 전에 반영한다 — Execution[1]은 Execution[0]이 바꾼 어트리뷰트를 본다.
        /// params·output이 루프 내부 지역 변수라 execution 간 출력 누적은 불가능하다.
        /// </summary>
        private void RunExecutions(GameplayEffectSpec spec)
        {
            GameplayEffectAsset definition = spec.Definition;
            foreach (GameplayEffectExecutionDefinition executionDefinition in definition.Executions)
            {
                var execution = GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(executionDefinition.CalculationClass);
                if (execution == null)
                {
                    continue;
                }

                // execution 스코프 지역 변수. 호출당 소량 할당은 스코프 명확성을 위해 감수한다.
                GameplayEffectExecutionParameters execParams = new GameplayEffectExecutionParameters(_owner, spec, executionDefinition.CalculationModifiers);
                GameplayEffectExecutionOutput execOutput = GameplayEffectExecutionOutput.Create();

                execution.Execute(execParams, execOutput);

                bool applyStackCountToEmittedMods = !execOutput.IsStackCountHandledManually;
                int specStackCount = spec.StackCount;
                foreach (GameplayModifierEvaluatedData evaluatedData in execOutput.OutputModifiers)
                {
                    GameplayModifierEvaluatedData stackedData = evaluatedData;
                    if (applyStackCountToEmittedMods && specStackCount > 1)
                    {
                        float stackedMagnitude = GameplayEffectUtilities.ComputeStackedModifierMagnitude(evaluatedData.Magnitude, specStackCount, evaluatedData.Operation);
                        stackedData = new GameplayModifierEvaluatedData(evaluatedData.Handle, stackedMagnitude, evaluatedData.Operation);
                    }

                    InternalExecuteMod(spec, stackedData);
                }
            }
        }

        /// <summary>
        /// 평가 끝난 modifier 1건을 실행한다 — 대상 Set의 <see cref="AttributeSet.PreGameplayEffectExecute"/>가 수치를 고치거나 버릴 기회를 갖고,
        /// 적용 뒤 <see cref="AttributeSet.PostGameplayEffectExecute"/>가 후처리한다. Execute 경로의 유일한 쓰기 지점 —
        /// Modifier와 Execution 출력이 같은 경로를 타야 연산 지원 범위·훅 호출이 어긋나지 않는다.
        /// </summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::InternalExecuteMod</remarks>
        private void InternalExecuteMod(GameplayEffectSpec spec, GameplayModifierEvaluatedData evaluatedData)
        {
            // 존재하지 않는 어트리뷰트(무효 핸들 등)면 미러가 없으므로 건너뛴다.
            AttributeSet attributeSet = _owner.GetAttributeSet(evaluatedData.Handle);
            if (attributeSet == null)
            {
                return;
            }

            GameplayEffectModCallbackData executeData = new GameplayEffectModCallbackData(spec, evaluatedData, _owner);

            if (!attributeSet.PreGameplayEffectExecute(executeData))
            {
                return;
            }

            // Pre가 고쳤을 수 있으니 executeData에서 다시 읽는다
            GameplayModifierEvaluatedData finalData = executeData.EvaluatedData;
            ApplyModToAttribute(finalData.Handle, finalData.Operation, finalData.Magnitude, executeData);

            attributeSet.PostGameplayEffectExecute(executeData);
        }

        /// <summary>modifier 1건을 BaseValue에 적용한다. 원인(<paramref name="modData"/>)은 이 변경의 값 변경 이벤트에 실린다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::ApplyModToAttribute</remarks>
        private void ApplyModToAttribute(GameplayAttributeHandle gameplayAttributeHandle, GameplayModifierOperation modifierOperation, float modifierMagnitude, GameplayEffectModCallbackData modData)
        {
            // Pre가 대상을 바꿨을 수 있어 다시 거른다
            if (!_owner.HasAttributeSetForAttribute(gameplayAttributeHandle))
            {
                return;
            }

            _currentModCallbackData = modData;

            float baseValue = GetAttributeBaseValue(gameplayAttributeHandle);
            float newBaseValue = AttributeAggregator.ExecModOnBaseValue(baseValue, modifierOperation, modifierMagnitude);

            SetAttributeBaseValue(gameplayAttributeHandle, newBaseValue);

            // 남아 있으면 이 변경이 InternalUpdateNumericalAttribute까지 닿지 않은 것 — 다음 변경에 엉뚱한 원인이 실리지 않게 비운다
            if (_currentModCallbackData != null)
            {
                Debug.LogWarning($"ActiveGameplayEffectsContainer.ApplyModToAttribute: 원인 정보가 값 변경 이벤트에 실리지 않았습니다 — {gameplayAttributeHandle}");
                _currentModCallbackData = null;
            }
        }

        /// <summary>
        /// 어트리뷰트의 CurrentValue를 쓰고 값 변경 이벤트를 부른다. 값이 그대로여도 부른다 — 구독자가 "적용됐지만 안 바뀜"(0 데미지 등)도 받는다.
        /// 쓰기 앞뒤로 <see cref="AttributeSet.PreAttributeChange"/>·<see cref="AttributeSet.PostAttributeChange"/>를 부르고, Pre가 고친 값을 쓰고 알린다.
        /// </summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::InternalUpdateNumericalAttribute</remarks>
        private void InternalUpdateNumericalAttribute(GameplayAttributeHandle gameplayAttributeHandle, AttributeSet attributeSet, float newValue)
        {
            float oldValue = gameplayAttributeHandle.GetCurrentValue(attributeSet);
            attributeSet.PreAttributeChange(gameplayAttributeHandle, ref newValue);
            gameplayAttributeHandle.SetCurrentValueRaw(attributeSet, newValue);
            attributeSet.PostAttributeChange(gameplayAttributeHandle, oldValue, newValue);

            // 비우기 전에 지역 변수로 받는다 — 구독자가 GE를 적용해 원인 필드를 다시 채워도 이번 이벤트의 원인은 그대로다
            GameplayEffectModCallbackData modData = _currentModCallbackData;

            if (_attributeValueChangeDelegates.TryGetValue(gameplayAttributeHandle, out GameplayAttributeValueChangeEvent attributeChanged))
            {
                attributeChanged.Broadcast(new OnAttributeChangeData(gameplayAttributeHandle, newValue, oldValue, modData));
            }

            _currentModCallbackData = null;
        }

        /// <summary>GE의 모든 modifier 대상 aggregator에 지금 magnitude를 다시 건다. 주기 GE·꺼진 GE는 aggregator에 mod가 없어 건너뛴다.</summary>
        /// <remarks>UE: FActiveGameplayEffectsContainer::UpdateAllAggregatorModMagnitudes</remarks>
        private void UpdateAllAggregatorModMagnitudes(ActiveGameplayEffect activeEffect)
        {
            GameplayEffectSpec spec = activeEffect.Spec;
            GameplayEffectAsset def = spec.Definition;
            if (spec.Period > 0f || activeEffect.IsInhibited)
            {
                return;
            }

            var attributesToUpdate = new HashSet<GameplayAttributeHandle>();
            foreach (GameplayModifier modifier in def.Modifiers)
            {
                attributesToUpdate.Add(modifier.ToResolvedAttribute());
            }

            UpdateAggregatorModMagnitudes(attributesToUpdate, activeEffect);
        }

        private void UpdateAggregatorModMagnitudes(HashSet<GameplayAttributeHandle> attributesToUpdate, ActiveGameplayEffect activeEffect)
        {
            foreach (GameplayAttributeHandle attributeHandle in attributesToUpdate)
            {
                if (!_owner || _owner.HasAttributeSetForAttribute(attributeHandle) == false)
                {
                    continue;
                }

                AttributeAggregator aggregator = FindOrCreateAttributeAggregator(attributeHandle);

                aggregator.UpdateAggregatorMod(activeEffect, attributeHandle);
            }
        }

        /// <summary>어트리뷰트의 aggregator를 찾아 반환한다. 없으면 null — 생성하지 않는다.</summary>
        private AttributeAggregator FindAggregator(GameplayAttributeHandle handle)
        {
            return _attributeAggregatorMap.GetValueOrDefault(handle);
        }

        /// <summary>
        /// persistent spec의 각 modifier를 대상 어트리뷰트 aggregator 채널에 등록한다(identity는 정의에서 인덱스로 읽는다).
        /// 태그 조건은 여기서 거르지 않고 mod와 함께 넘겨, 평가할 때마다 판정한다.
        /// </summary>
        private void AddSpecMods(ActiveGameplayEffectHandle source, GameplayEffectSpec spec)
        {
            IReadOnlyList<GameplayModifier> defs = spec.Definition.Modifiers;
            IReadOnlyList<GameplayModifierSpec> mods = spec.Modifiers;

            for (int i = 0; i < mods.Count; i++)
            {
                GameplayAttributeHandle handle = defs[i].ToResolvedAttribute();
                if (!handle.IsValid)
                {
                    continue;
                }

                AttributeAggregator aggregator = FindOrCreateAttributeAggregator(handle);
                aggregator.AddAggregatorMod(source, defs[i].Operation, spec.GetModifierMagnitude(i), defs[i].SourceTags, defs[i].TargetTags);
            }
        }

        /// <summary>해당 활성 이펙트가 등록했던 mod를 각 대상 aggregator에서 해제한다(remove/만료 시).</summary>
        private void RemoveSpecMods(ActiveGameplayEffectHandle source, GameplayEffectSpec spec)
        {
            foreach (GameplayModifier def in spec.Definition.Modifiers)
            {
                GameplayAttributeHandle handle = def.ToResolvedAttribute();
                if (handle.IsValid && _attributeAggregatorMap.TryGetValue(handle, out AttributeAggregator aggregator))
                {
                    aggregator.RemoveAggregatorMod(source);
                }
            }
        }
    }
}
