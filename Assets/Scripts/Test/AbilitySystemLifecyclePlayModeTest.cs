using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Core.AbilitySystem;
using Core.AbilitySystem.Abilities;
using Core.AbilitySystem.Attribute;
using Core.AbilitySystem.Effect;
using Core.AbilitySystem.Tag;
using Game.Character;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.SceneManagement;

namespace Test
{
    /// <summary>
    /// PlayMode에서 ASC가 붙은 GameObject의 복제(Instantiate)·파괴가 UE와 같은 결과를 내는지 본다 — Awake·OnDestroy는 Play 중에만 불려 에디터 셀프체크로는 못 본다.
    /// C: 복제 — 설정(소유 컴포넌트의 초기 스탯 GE)은 따라가고, 실행 중 상태(현재 값·어빌리티·GE·태그)는 따라가지 않는다.
    /// D: 파괴 — 활성 어빌리티는 모두 취소되고, 부여된 어빌리티는 모두 해제된다.
    /// X: ASC 간 연결 — 라이브 캡처로 이어진 상대 ASC가 파괴돼도 남은 쪽이 에러 없이 돈다.
    /// LS: 스택 중 복제·파괴·비활성 — 대상·시전자 GameObject 복제와 파괴, ASC 컴포넌트만 파괴, 라이브 캡처 시전자 교체, 꺼져 있어도 GE가 도는지(UE TimerManager대로)와 Tick 자리.
    /// TK: 중앙 Tick(D40) — 등록·해제 짝, 콜백 예외 격리, 씬 언로드·DontDestroyOnLoad, timeScale 일시정지, 이전 Play의 등록이 남지 않음.
    /// EP: 스택 지속 시간 연장·최대 지속 시간 — 실제 시간이 흐르고 중앙 Tick이 늘어난(잘린) 끝 시각에 만료시키는지.
    /// 정의는 리플렉션으로 메모리에 만든다(에셋 파일 없음). Play 중인 씬에 이 컴포넌트만 붙이면 → <c>[LifecyclePlayMode Self-Check] passed N / failed N</c>.
    /// </summary>
    public sealed class AbilitySystemLifecyclePlayModeTest : MonoBehaviour
    {
        // GameplayAbilitySelfCheck의 native 테스트 태그(에디터 어셈블리)를 이름으로 찾는다
        private const string LooseTagName = "Test.GA.Owned";

        private const float Eps = 0.001f;
        private const string IntendedExceptionMessage = "TK-1 의도한 콜백 예외";
        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const float ExtendBaseDuration = 0.6f;
        private const float ExtendReapplyDelay = 0.3f;
        private const float ExtendMaxDuration = 0.7f;
        private const float ExtendSpeedPerStack = 10f;

        private readonly List<ScriptableObject> _created = new();
        private int _passed;
        private int _failed;
        private int _errorLogs;
        private int _intendedExceptions;
        private int _probeUpdateFrame = -1;
        private int _probeLateUpdateFrame = -1;
        private int _probeCoroutineFrame = -1;

        private IEnumerator Start()
        {
            GameplayTag looseTag = GameplayTag.RequestGameplayTag(LooseTagName);
            if (!looseTag.IsValid())
            {
                Debug.LogError("[LifecyclePlayMode Self-Check] 테스트 태그를 찾지 못해 중단 — 에디터에서 Play해야 한다(native 태그가 에디터 어셈블리에 있다).");
                yield break;
            }

            Application.logMessageReceived += CountErrorLogs;

            CheckNoStaleRegistration();

            yield return CloneKeepsConfigOnly(looseTag);
            yield return DestroyCancelsAndClearsAbilities();
            yield return DestroyedPeerIsDroppedFromLiveCapture();
            yield return CloneLeavesStackOnSource();
            yield return InstigatorCloneAndDestroyWhileStacked();
            yield return LiveCaptureFollowsLatestStackInstigator();
            yield return DestroyWhileStacked();
            yield return DeactivateWhileStacked();
            yield return TicksWhileOff();
            yield return TickSurvivesDestroyAndSpawnInCallback();
            yield return TickRunsAfterUpdate();
            yield return RegistrationFollowsLifecycle();
            yield return RegistrationFollowsScenes();
            yield return PausesWithTimeScale();
            yield return TickIsolatesCallbackException();
            yield return ExtendDurationExpiresOnTicker();
            yield return ExtendThenRemoveSingleRestartsOnTicker();
            yield return MaxDurationCapsExtendOnTicker();

            Application.logMessageReceived -= CountErrorLogs;

            foreach (ScriptableObject obj in _created)
            {
                Destroy(obj);
            }

            Debug.Log($"[LifecyclePlayMode Self-Check] passed {_passed} / failed {_failed}");
        }

        private void Update()
        {
            _probeUpdateFrame = Time.frameCount;
        }

        private void LateUpdate()
        {
            _probeLateUpdateFrame = Time.frameCount;
        }

        private IEnumerator CloneKeepsConfigOnly(GameplayTag looseTag)
        {
            GameplayEffectAsset defaultAttributes = MakeEffect(GameplayEffectType.Instant, MakeModifier(CharacterAttributeSet.StaminaAttribute, 50f), MakeModifier(CharacterAttributeSet.SpeedAttribute, 10f));
            AbilitySystemComponent source = MakeDummy("Lifecycle_Source", defaultAttributes);

            // 초기 스탯 GE는 Start에서 적용된다
            yield return null;
            Check("C-0 원본은 초기 스탯 GE로 초기화(Stamina 50, Speed 10)", Approx(Stamina(source), 50f) && Approx(Speed(source), 10f));

            source.SetAttributeBaseValue(CharacterAttributeSet.StaminaAttribute, 33f);
            source.AddLooseGameplayTag(looseTag);
            source.GiveAbility(new GameplayAbilitySpec(MakeAbilityAsset(new LingeringAbility { Name = "CloneSource" })));
            source.ApplyGameplayEffectToSelf(MakeEffect(GameplayEffectType.Infinite, MakeModifier(CharacterAttributeSet.SpeedAttribute, 5f)));

            GameObject cloneObject = Instantiate(source.gameObject);
            cloneObject.name = "Lifecycle_Clone";
            var clone = cloneObject.GetComponent<AbilitySystemComponent>();
            yield return null;

            Check("C-1 복제본 어트리뷰트는 원본 현재값(33·15)이 아니라 설정 초기값(Stamina 50, Speed 10)", Approx(Stamina(clone), 50f) && Approx(Speed(clone), 10f) && Approx(Stamina(source), 33f) && Approx(Speed(source), 15f));
            Check("C-2 복제본엔 어빌리티·태그·GE가 없음", clone.GetActivatableAbilities().Count == 0 && clone.GetTagCount(looseTag) == 0 && source.GetActivatableAbilities().Count == 1 && source.GetTagCount(looseTag) == 1);
            Check("C-3 복제본 GameObject 정보는 자기 자신(Owner·Avatar·ASC)", clone.AbilityGameObjectInfo.OwnerGameObject == cloneObject && clone.AbilityGameObjectInfo.AvatarGameObject == cloneObject && clone.AbilityGameObjectInfo.AbilitySystemComponent == clone);
            Check("C-4 설정(초기 스탯 GE)은 같은 에셋을 가리킴", GetPrivateField(cloneObject.GetComponent<TrainingDummy>(), "_defaultAttributes") == (object)defaultAttributes);

            clone.SetAttributeBaseValue(CharacterAttributeSet.StaminaAttribute, 1f);
            clone.ApplyGameplayEffectToSelf(MakeEffect(GameplayEffectType.Infinite, MakeModifier(CharacterAttributeSet.SpeedAttribute, 100f)));
            Check("C-5 복제본을 바꿔도 원본은 그대로(Stamina 33, Speed 15)", Approx(Stamina(source), 33f) && Approx(Speed(source), 15f) && Approx(Stamina(clone), 1f) && Approx(Speed(clone), 110f));

            Destroy(source.gameObject);
            Destroy(cloneObject);
            yield return null;
        }

        private IEnumerator DestroyCancelsAndClearsAbilities()
        {
            LingeringAbility.Log.Clear();
            AbilitySystemComponent asc = MakeAsc("Lifecycle_Destroy");

            GameplayAbilitySpecHandle actorHandle = asc.GiveAbility(new GameplayAbilitySpec(MakeAbilityAsset(new LingeringAbility { Name = "Actor" }, GameplayAbilityInstancingPolicy.InstancedPerGameObject)));
            GameplayAbilitySpecHandle execHandle = asc.GiveAbility(new GameplayAbilitySpec(MakeAbilityAsset(new LingeringAbility { Name = "Exec" })));
            asc.GiveAbility(new GameplayAbilitySpec(MakeAbilityAsset(new LingeringAbility { Name = "Idle" }, GameplayAbilityInstancingPolicy.InstancedPerGameObject)));
            GameplayAbilitySpecHandle reentrantHandle = asc.GiveAbility(new GameplayAbilitySpec(MakeAbilityAsset(new LingeringAbility { Name = "Reentrant", DestroyOwnerOnCancel = true }, GameplayAbilityInstancingPolicy.InstancedPerGameObject)));

            bool activated = asc.TryActivateAbility(actorHandle) && asc.TryActivateAbility(execHandle) && asc.TryActivateAbility(execHandle) && asc.TryActivateAbility(reentrantHandle);
            Check("D-0 Spec 4개 — 활성 발동 4번(Per GameObject 1·Per Execution 2·취소 중 Owner를 다시 파괴하는 것 1), 비활성 1개", activated && asc.GetActivatableAbilities().Count == 4);

            int errorsBefore = _errorLogs;
            Destroy(asc.gameObject);
            yield return null;

            Check("D-1 파괴되면 활성 어빌리티가 모두 취소로 끝남(정상 종료 없음)", Count("Actor.Cancel") == 1 && Count("Exec.Cancel") == 2 && Count("Reentrant.Cancel") == 1 && !LingeringAbility.Log.Exists(entry => entry.EndsWith(".End")));
            Check("D-2 부여된 어빌리티가 모두 해제됨(비활성 포함, Spec마다 OnRemove 1번)", Count("Actor.OnRemove") == 1 && Count("Exec.OnRemove") == 1 && Count("Idle.OnRemove") == 1 && Count("Reentrant.OnRemove") == 1 && asc.GetActivatableAbilities().Count == 0);
            Check("D-3 취소가 해제보다 먼저", LingeringAbility.Log.IndexOf("Actor.Cancel") < LingeringAbility.Log.IndexOf("Actor.OnRemove"));
            Check("D-4 취소 콜백 안에서 Owner를 다시 파괴해도 에러 없이 한 번만 정리", Count("Reentrant.Cancel") == 1 && Count("Reentrant.OnRemove") == 1 && _errorLogs == errorsBefore);
        }

        private IEnumerator DestroyedPeerIsDroppedFromLiveCapture()
        {
            AbilitySystemComponent source = MakeAsc("Lifecycle_LiveSource");
            AbilitySystemComponent target = MakeAsc("Lifecycle_LiveTarget");
            source.SetAttributeBaseValue(CharacterAttributeSet.HealthAttribute, 100f);

            // 대상 Speed += Source Health(라이브) — Source가 바뀌면 대상 GE가 다시 계산된다
            var liveCapture = new GameplayEffectAttributeCaptureDefinition(CharacterAttributeSet.HealthAttribute, AttributeCaptureSource.Source, false);
            GameplayEffectAsset liveEffect = MakeEffect(GameplayEffectType.Infinite, MakeAttributeBasedModifier(CharacterAttributeSet.SpeedAttribute, liveCapture));
            source.ApplyGameplayEffectToTarget(liveEffect, target, source.MakeEffectContext());
            source.SetAttributeBaseValue(CharacterAttributeSet.HealthAttribute, 150f);
            Check("X-1 라이브 캡처 연결 — Source Health 100 → 150이면 대상 Speed 150", Approx(Speed(target), 150f));

            int errorsBefore = _errorLogs;
            Destroy(target.gameObject);
            yield return null;
            source.SetAttributeBaseValue(CharacterAttributeSet.HealthAttribute, 200f);
            Check("X-2 대상 ASC가 파괴된 뒤 Source 값이 바뀌어도 에러 없음(죽은 의존자는 빠짐)", _errorLogs == errorsBefore && Approx(source.GetAttributeCurrentValue(CharacterAttributeSet.HealthAttribute), 200f));

            Destroy(source.gameObject);
            yield return null;
        }

        private IEnumerator CloneLeavesStackOnSource()
        {
            GameplayEffectAsset stacking = MakeStackingEffect(GameplayEffectStackingType.AggregateByTarget, MakeModifier(CharacterAttributeSet.SpeedAttribute, 10f));
            AbilitySystemComponent source = MakeAsc("Lifecycle_StackSource");
            ActiveGameplayEffectHandle handle = source.ApplyGameplayEffectToSelf(stacking);
            source.ApplyGameplayEffectToSelf(stacking);
            source.ApplyGameplayEffectToSelf(stacking);

            GameObject cloneObject = Instantiate(source.gameObject);
            cloneObject.name = "Lifecycle_StackClone";
            var clone = cloneObject.GetComponent<AbilitySystemComponent>();
            clone.AddSpawnedAttribute(new CharacterAttributeSet());
            yield return null;

            Check("LS-1 스택 3인 GE를 가진 GameObject를 복제하면 복제본엔 GE가 없고(Speed 0) 원본은 스택 3 그대로(Speed 30)", CountEffects(clone, stacking) == 0 && Approx(Speed(clone), 0f) && source.GetCurrentStackCount(handle) == 3 && Approx(Speed(source), 30f));

            ActiveGameplayEffectHandle cloneHandle = clone.ApplyGameplayEffectToSelf(stacking);
            source.ApplyGameplayEffectToSelf(stacking);
            Check("LS-2 복제본에 같은 GE를 걸면 따로 스택 1(Speed 10), 원본은 4(Speed 40)", clone.GetCurrentStackCount(cloneHandle) == 1 && Approx(Speed(clone), 10f) && source.GetCurrentStackCount(handle) == 4 && Approx(Speed(source), 40f));

            Destroy(source.gameObject);
            Destroy(cloneObject);
            yield return null;
        }

        private IEnumerator InstigatorCloneAndDestroyWhileStacked()
        {
            GameplayEffectAsset bySource = MakeStackingEffect(GameplayEffectStackingType.AggregateBySource, MakeModifier(CharacterAttributeSet.SpeedAttribute, 1f));
            AbilitySystemComponent target = MakeAsc("Lifecycle_StackTarget");
            AbilitySystemComponent caster = MakeAsc("Lifecycle_StackCaster");
            ActiveGameplayEffectHandle casterHandle = caster.ApplyGameplayEffectToTarget(bySource, target);
            caster.ApplyGameplayEffectToTarget(bySource, target);
            GameplayEffectSpec specBeforeDestroy = caster.MakeOutgoingSpec(bySource);

            GameObject casterCloneObject = Instantiate(caster.gameObject);
            casterCloneObject.name = "Lifecycle_StackCasterClone";
            var casterClone = casterCloneObject.GetComponent<AbilitySystemComponent>();
            yield return null;

            ActiveGameplayEffectHandle cloneHandle = casterClone.ApplyGameplayEffectToTarget(bySource, target);
            Check("LS-3 BySource: 시전자를 복제한 쪽이 걸면 다른 시전자라 따로 — 활성 2(원래 스택 2·복제 1)", !cloneHandle.Equals(casterHandle) && CountEffects(target, bySource) == 2 && target.GetCurrentStackCount(casterHandle) == 2 && target.GetCurrentStackCount(cloneHandle) == 1);

            int errorsBefore = _errorLogs;
            Destroy(caster.gameObject);
            yield return null;

            ActiveGameplayEffectHandle cloneHandle2 = casterClone.ApplyGameplayEffectToTarget(bySource, target);
            ActiveGameplayEffectHandle staleHandle = target.ApplyGameplayEffectSpecToSelf(specBeforeDestroy);
            yield return null;
            bool survivors = target.GetCurrentStackCount(casterHandle) == 2 && cloneHandle2.Equals(cloneHandle) && target.GetCurrentStackCount(cloneHandle) == 2;
            bool staleSeparate = staleHandle.IsValid && !staleHandle.Equals(casterHandle) && CountEffects(target, bySource) == 3;
            Check("LS-4 시전자 파괴 뒤: 그 시전자의 GE는 스택 2로 남고, 복제 시전자는 자기 것에 합쳐 스택 2, 파괴 전에 만든 Spec은 시전자가 비어 합치지 않고 새로 걸림(활성 3, Speed 5), 에러 0", survivors && staleSeparate && Approx(Speed(target), 5f) && _errorLogs == errorsBefore);

            Destroy(target.gameObject);
            Destroy(casterCloneObject);
            yield return null;
        }

        private IEnumerator LiveCaptureFollowsLatestStackInstigator()
        {
            var liveCapture = new GameplayEffectAttributeCaptureDefinition(CharacterAttributeSet.HealthAttribute, AttributeCaptureSource.Source, false);
            GameplayEffectAsset liveStack = MakeStackingEffect(GameplayEffectStackingType.AggregateByTarget, MakeAttributeBasedModifier(CharacterAttributeSet.SpeedAttribute, liveCapture));
            AbilitySystemComponent target = MakeAsc("Lifecycle_LiveStackTarget");
            AbilitySystemComponent first = MakeAsc("Lifecycle_LiveStackFirst");
            AbilitySystemComponent second = MakeAsc("Lifecycle_LiveStackSecond");
            first.SetAttributeBaseValue(CharacterAttributeSet.HealthAttribute, 10f);
            second.SetAttributeBaseValue(CharacterAttributeSet.HealthAttribute, 20f);

            ActiveGameplayEffectHandle handle = first.ApplyGameplayEffectToTarget(liveStack, target, first.MakeEffectContext());
            bool firstIsTen = Approx(Speed(target), 10f);
            second.ApplyGameplayEffectToTarget(liveStack, target, second.MakeEffectContext());
            Check("LS-5 라이브 캡처 GE에 다른 시전자가 겹치면 캡처가 새 시전자 것으로 — Health 20 × 스택 2 = Speed 40", firstIsTen && target.GetCurrentStackCount(handle) == 2 && Approx(Speed(target), 40f));

            first.SetAttributeBaseValue(CharacterAttributeSet.HealthAttribute, 50f);
            bool ignoresOld = Approx(Speed(target), 40f);
            second.SetAttributeBaseValue(CharacterAttributeSet.HealthAttribute, 30f);
            Check("LS-6 이전 시전자 값이 바뀌어도 그대로(40), 새 시전자 Health 30이면 Speed 60 (UE: 겹칠 때 이전 연결을 풀고 새로 건다)", ignoresOld && Approx(Speed(target), 60f));

            int errorsBefore = _errorLogs;
            Destroy(second.gameObject);
            Destroy(first.gameObject);
            yield return null;
            yield return null;
            bool keptValue = Approx(Speed(target), 60f) && target.GetCurrentStackCount(handle) == 2;
            target.RemoveActiveGameplayEffect(handle);
            Check("LS-7 스택 중 두 시전자가 모두 파괴돼도 대상은 에러 없이 마지막 값 유지(Speed 60), 이어 제거하면 Speed 0", keptValue && Approx(Speed(target), 0f) && _errorLogs == errorsBefore);

            Destroy(target.gameObject);
            yield return null;
        }

        private IEnumerator DestroyWhileStacked()
        {
            GameplayEffectAsset periodicStack = MakeStackingEffect(GameplayEffectStackingType.AggregateByTarget, MakeModifier(CharacterAttributeSet.SpeedAttribute, 1f));
            SetPrivateField(periodicStack, "_period", new ScalableFloat(0.05f));
            SetPrivateField(periodicStack, "_executePeriodicEffectOnApplication", true);

            AbilitySystemComponent target = MakeAsc("Lifecycle_StackDestroyTarget");
            ActiveGameplayEffectHandle handle = target.ApplyGameplayEffectToSelf(periodicStack);
            target.ApplyGameplayEffectToSelf(periodicStack);
            target.ApplyGameplayEffectToSelf(periodicStack);
            ActiveGameplayEffectEvents eventSet = target.GetActiveEffectEventSet(handle);
            int removedEvents = 0;
            eventSet.OnEffectRemoved += removed => removedEvents++;
            yield return null;
            yield return null;

            int errorsBefore = _errorLogs;
            Destroy(target.gameObject);
            for (int i = 0; i < 5; i++)
            {
                yield return null;
            }

            Check("LS-8 스택 3인 주기 GE가 걸린 대상 GameObject를 파괴해도 에러 없음, GE 제거 알림 없음(UE DestroyActiveState도 GE를 지우지 않음)", _errorLogs == errorsBefore && removedEvents == 0 && target == null);

            AbilitySystemComponent componentOnly = MakeAsc("Lifecycle_StackComponentDestroy");
            componentOnly.ApplyGameplayEffectToSelf(periodicStack);
            componentOnly.ApplyGameplayEffectToSelf(periodicStack);
            GameObject owner = componentOnly.gameObject;
            yield return null;

            errorsBefore = _errorLogs;
            Destroy(componentOnly);
            for (int i = 0; i < 5; i++)
            {
                yield return null;
            }

            Check("LS-9 스택 중 ASC 컴포넌트만 파괴해도 에러 없음, GameObject는 남음", _errorLogs == errorsBefore && componentOnly == null && owner != null);
            Destroy(owner);
            yield return null;
        }

        // UE는 GE 타이머가 월드 TimerManager에서 돌아 Actor·컴포넌트 상태와 무관하다 — 꺼져 있어도 제때 만료된다.
        private IEnumerator DeactivateWhileStacked()
        {
            GameplayEffectAsset single = MakeStackingEffect(GameplayEffectStackingType.AggregateByTarget, MakeModifier(CharacterAttributeSet.SpeedAttribute, 10f));
            SetPrivateField(single, "_durationMagnitude", MakeScalableMagnitude(0.5f));
            SetPrivateField(single, "_stackExpirationPolicy", GameplayEffectStackingExpirationPolicy.RemoveSingleStackAndRefreshDuration);

            AbilitySystemComponent inactiveObject = MakeAsc("Lifecycle_StackInactive");
            ActiveGameplayEffectHandle objectHandle = inactiveObject.ApplyGameplayEffectToSelf(single);
            inactiveObject.ApplyGameplayEffectToSelf(single);
            inactiveObject.gameObject.SetActive(false);

            AbilitySystemComponent disabledComponent = MakeAsc("Lifecycle_StackDisabled");
            ActiveGameplayEffectHandle componentHandle = disabledComponent.ApplyGameplayEffectToSelf(single);
            disabledComponent.ApplyGameplayEffectToSelf(single);
            disabledComponent.enabled = false;

            int errorsBefore = _errorLogs;
            yield return new WaitForSeconds(0.75f);
            int objectStacksMid = inactiveObject.GetCurrentStackCount(objectHandle);
            int componentStacksMid = disabledComponent.GetCurrentStackCount(componentHandle);

            yield return new WaitForSeconds(0.45f);
            int objectEffectsOff = CountEffects(inactiveObject, single);
            int componentEffectsOff = CountEffects(disabledComponent, single);

            inactiveObject.gameObject.SetActive(true);
            disabledComponent.enabled = true;
            yield return null;
            yield return null;

            Check($"LS-10 스택 2·지속 0.5초·RemoveSingle GE가 걸린 GameObject를 꺼도 만료가 돈다 — 0.75초에 스택 1, 1.2초에 꺼진 채 제거, 다시 켠 뒤 GE 0·Speed 0 (관측 {objectStacksMid}/{objectEffectsOff}/{Speed(inactiveObject)})", objectStacksMid == 1 && objectEffectsOff == 0 && CountEffects(inactiveObject, single) == 0 && Approx(Speed(inactiveObject), 0f));
            Check($"LS-11 같은 GE가 걸린 ASC 컴포넌트를 꺼도 같다 (관측 {componentStacksMid}/{componentEffectsOff}/{Speed(disabledComponent)})", componentStacksMid == 1 && componentEffectsOff == 0 && CountEffects(disabledComponent, single) == 0 && Approx(Speed(disabledComponent), 0f));
            Check("LS-10b 비활성·끔 동안·다시 켠 뒤 에러 없음", _errorLogs == errorsBefore);

            Destroy(inactiveObject.gameObject);
            Destroy(disabledComponent.gameObject);
            yield return null;
        }

        private IEnumerator TicksWhileOff()
        {
            GameplayEffectAsset periodic = MakeEffect(GameplayEffectType.Infinite, MakeModifier(CharacterAttributeSet.SpeedAttribute, 1f));
            SetPrivateField(periodic, "_period", new ScalableFloat(0.1f));
            SetPrivateField(periodic, "_executePeriodicEffectOnApplication", false);

            AbilitySystemComponent poisoned = MakeAsc("Lifecycle_PeriodicInactive");
            int executions = 0;
            poisoned.OnPeriodicGameplayEffectExecuteOnSelf += (source, spec, handle) => executions++;
            poisoned.ApplyGameplayEffectToSelf(periodic);
            poisoned.gameObject.SetActive(false);

            int errorsBefore = _errorLogs;
            yield return new WaitForSeconds(0.55f);
            int executionsOff = executions;
            float speedOff = Speed(poisoned);

            Check($"LS-12 주기 0.1초 GE가 걸린 GameObject를 0.55초 꺼 두면 꺼진 채 4~6번 실행되고 Base에 쌓인다 (관측 실행 {executionsOff}, Speed {speedOff})", executionsOff >= 4 && executionsOff <= 6 && Approx(speedOff, executionsOff));

            AbilitySystemComponent source = MakeAsc("Lifecycle_TickCloneSource");
            GameObject cloneObject = Instantiate(source.gameObject);
            cloneObject.name = "Lifecycle_TickClone";
            var clone = cloneObject.GetComponent<AbilitySystemComponent>();
            clone.AddSpawnedAttribute(new CharacterAttributeSet());
            cloneObject.SetActive(false);

            GameplayEffectAsset brief = MakeEffect(GameplayEffectType.Duration, MakeModifier(CharacterAttributeSet.SpeedAttribute, 5f));
            SetPrivateField(brief, "_durationMagnitude", MakeScalableMagnitude(0.3f));
            clone.ApplyGameplayEffectToSelf(brief);
            bool appliedWhileOff = CountEffects(clone, brief) == 1 && Approx(Speed(clone), 5f);
            yield return new WaitForSeconds(0.5f);

            Check("LS-13 복제한 ASC를 끈 채 지속 0.3초 GE를 걸면 적용(Speed 5)되고 꺼진 채 만료(Speed 0), 원본엔 GE 없음", appliedWhileOff && CountEffects(clone, brief) == 0 && Approx(Speed(clone), 0f) && CountEffects(source, brief) == 0);
            Check("LS-12b 꺼진 채 주기 실행·적용·만료 동안 에러 없음", _errorLogs == errorsBefore);

            Destroy(poisoned.gameObject);
            Destroy(source.gameObject);
            Destroy(cloneObject);
            yield return null;
        }

        private IEnumerator TickSurvivesDestroyAndSpawnInCallback()
        {
            GameplayEffectAsset brief = MakeEffect(GameplayEffectType.Duration, MakeModifier(CharacterAttributeSet.SpeedAttribute, 1f));
            SetPrivateField(brief, "_durationMagnitude", MakeScalableMagnitude(0.1f));

            AbilitySystemComponent destroyer = MakeAsc("Lifecycle_TickDestroyer");
            AbilitySystemComponent victim = MakeAsc("Lifecycle_TickVictim");
            AbilitySystemComponent spawned = null;
            IList registered = TickerRegistered();
            bool destroyerFirst = registered.IndexOf(destroyer) >= 0 && registered.IndexOf(destroyer) < registered.IndexOf(victim);
            int victimRemovals = 0;
            victim.OnAnyGameplayEffectRemoved += removed => victimRemovals++;
            destroyer.ApplyGameplayEffectToSelf(brief);
            victim.ApplyGameplayEffectToSelf(brief);
            destroyer.OnAnyGameplayEffectRemoved += removed =>
            {
                if (spawned != null)
                {
                    return;
                }

                DestroyImmediate(victim.gameObject);
                spawned = MakeAsc("Lifecycle_TickSpawned");
                spawned.ApplyGameplayEffectToSelf(brief);
            };

            int errorsBefore = _errorLogs;
            yield return new WaitForSeconds(0.4f);

            Check($"LS-14 Tick 중 만료 콜백이 다음 차례 ASC를 파괴하고 새 ASC를 만들어도 에러 없음 — 파괴된 쪽은 건너뛰고(만료 처리 0번), 새 ASC는 등록돼 GE가 만료 (전제: 파괴하는 쪽이 먼저 등록 {destroyerFirst}, 관측 파괴된 쪽 만료 {victimRemovals}번)", destroyerFirst && _errorLogs == errorsBefore && victim == null && victimRemovals == 0 && spawned != null && registered.Contains(spawned) && CountEffects(spawned, brief) == 0 && Approx(Speed(spawned), 0f));

            Destroy(destroyer.gameObject);
            if (spawned != null)
            {
                Destroy(spawned.gameObject);
            }

            yield return null;
        }

        private IEnumerator TickRunsAfterUpdate()
        {
            int tickerCount = 0;
            bool lastOfUpdate = false;
            bool afterScriptUpdate = false;
            foreach (PlayerLoopSystem phase in PlayerLoop.GetCurrentPlayerLoop().subSystemList)
            {
                PlayerLoopSystem[] systems = phase.subSystemList ?? Array.Empty<PlayerLoopSystem>();
                int scriptUpdateIndex = -1;
                for (int i = 0; i < systems.Length; i++)
                {
                    if (systems[i].type == typeof(UnityEngine.PlayerLoop.Update.ScriptRunBehaviourUpdate))
                    {
                        scriptUpdateIndex = i;
                    }

                    if (systems[i].type == null || systems[i].type.Name != "AbilitySystemTicker")
                    {
                        continue;
                    }

                    tickerCount++;
                    if (phase.type == typeof(UnityEngine.PlayerLoop.Update))
                    {
                        lastOfUpdate = i == systems.Length - 1;
                        afterScriptUpdate = scriptUpdateIndex >= 0 && scriptUpdateIndex < i;
                    }
                }
            }

            GameplayEffectAsset periodic = MakeEffect(GameplayEffectType.Infinite, MakeModifier(CharacterAttributeSet.SpeedAttribute, 1f));
            SetPrivateField(periodic, "_period", new ScalableFloat(0.05f));
            SetPrivateField(periodic, "_executePeriodicEffectOnApplication", false);

            AbilitySystemComponent asc = MakeAsc("Lifecycle_TickOrder");
            int executions = 0;
            bool everyExecutionBetween = true;
            asc.OnPeriodicGameplayEffectExecuteOnSelf += (source, spec, handle) =>
            {
                executions++;
                if (_probeUpdateFrame != Time.frameCount || _probeCoroutineFrame != Time.frameCount || _probeLateUpdateFrame >= Time.frameCount)
                {
                    everyExecutionBetween = false;
                }
            };
            Coroutine coroutineProbe = StartCoroutine(RecordCoroutineFrames());
            asc.ApplyGameplayEffectToSelf(periodic);
            yield return null;
            bool probeWorks = _probeUpdateFrame == Time.frameCount && _probeLateUpdateFrame < Time.frameCount && _probeCoroutineFrame == Time.frameCount;
            yield return new WaitForSeconds(0.3f);
            StopCoroutine(coroutineProbe);

            Check($"LS-15 Tick은 PlayerLoop에 하나, Update 단계 끝(ScriptRunBehaviourUpdate 뒤) — 주기 실행이 그 프레임 모든 Update·코루틴(yield null) 뒤, LateUpdate 앞에서 일어남 (전제: 코루틴 자리에서 탐지기가 Update·코루틴 뒤, LateUpdate 앞을 가리킴 {probeWorks}, 관측 등록 {tickerCount}, 실행 {executions})", probeWorks && tickerCount == 1 && lastOfUpdate && afterScriptUpdate && executions > 0 && everyExecutionBetween);

            Destroy(asc.gameObject);
            yield return null;
        }

        private void CheckNoStaleRegistration()
        {
            IList registered = TickerRegistered();
            bool allAlive = true;
            var seen = new HashSet<AbilitySystemComponent>();
            foreach (object entry in registered)
            {
                var asc = entry as AbilitySystemComponent;
                if (asc == null || !seen.Add(asc))
                {
                    allAlive = false;
                }
            }

            bool awakeOnesRegistered = true;
            foreach (AbilitySystemComponent asc in FindObjectsByType<AbilitySystemComponent>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!registered.Contains(asc))
                {
                    awakeOnesRegistered = false;
                }
            }

            Check($"TK-5 Play 시작 직후 등록 목록엔 지금 살아 있는 ASC만 한 번씩, 켜진 씬 ASC는 모두 등록 — 이전 Play의 등록이 남지 않음 (관측 등록 {registered.Count})", allAlive && awakeOnesRegistered);
        }

        // yield null 코루틴은 모든 Update 뒤에 재개된다 — Tick이 그보다 뒤인지 보는 탐지기
        private IEnumerator RecordCoroutineFrames()
        {
            while (true)
            {
                _probeCoroutineFrame = Time.frameCount;
                yield return null;
            }
        }

        private IEnumerator RegistrationFollowsLifecycle()
        {
            IList registered = TickerRegistered();
            int baseCount = registered.Count;
            AbilitySystemComponent first = MakeAsc("Lifecycle_RegFirst");
            bool added = registered.Count == baseCount + 1 && registered.Contains(first);

            first.gameObject.SetActive(false);
            bool keptWhileInactive = registered.Count == baseCount + 1;
            first.gameObject.SetActive(true);
            first.enabled = false;
            bool keptWhileDisabled = registered.Count == baseCount + 1;
            first.enabled = true;

            GameObject cloneObject = Instantiate(first.gameObject);
            bool cloneAdded = registered.Count == baseCount + 2 && registered.Contains(cloneObject.GetComponent<AbilitySystemComponent>());

            var dormantObject = new GameObject("Lifecycle_RegDormant");
            dormantObject.SetActive(false);
            dormantObject.AddComponent<AbilitySystemComponent>();
            bool dormantWaits = registered.Count == baseCount + 2;
            dormantObject.SetActive(true);
            bool dormantAddedOnWake = registered.Count == baseCount + 3;

            DestroyImmediate(cloneObject);
            bool immediateRemoved = registered.Count == baseCount + 2;
            Destroy(first);
            Destroy(dormantObject);
            yield return null;
            bool deferredRemoved = registered.Count == baseCount;

            Check($"TK-2 등록·해제 짝 — AddComponent +1, 비활성·끔은 유지, 복제 +1, 비활성으로 만든 ASC는 켤 때 +1, DestroyImmediate −1, 컴포넌트·GameObject Destroy는 그 프레임 끝에 −1 (관측 {added}/{keptWhileInactive}/{keptWhileDisabled}/{cloneAdded}/{dormantWaits}/{dormantAddedOnWake}/{immediateRemoved}/{deferredRemoved})", added && keptWhileInactive && keptWhileDisabled && cloneAdded && dormantWaits && dormantAddedOnWake && immediateRemoved && deferredRemoved);

            GameObject firstOwner = GameObject.Find("Lifecycle_RegFirst");
            if (firstOwner != null)
            {
                Destroy(firstOwner);
            }

            yield return null;
        }

        private IEnumerator RegistrationFollowsScenes()
        {
            GameplayEffectAsset lasting = MakeEffect(GameplayEffectType.Duration, MakeModifier(CharacterAttributeSet.SpeedAttribute, 1f));
            SetPrivateField(lasting, "_durationMagnitude", MakeScalableMagnitude(100f));
            GameplayEffectAsset brief = MakeEffect(GameplayEffectType.Duration, MakeModifier(CharacterAttributeSet.SpeedAttribute, 1f));
            SetPrivateField(brief, "_durationMagnitude", MakeScalableMagnitude(0.2f));

            IList registered = TickerRegistered();
            Scene extraScene = SceneManager.CreateScene("Lifecycle_ExtraScene");
            AbilitySystemComponent inExtra = MakeAsc("Lifecycle_InExtraScene");
            SceneManager.MoveGameObjectToScene(inExtra.gameObject, extraScene);
            inExtra.ApplyGameplayEffectToSelf(lasting);
            int countBefore = registered.Count;
            int errorsBefore = _errorLogs;
            yield return SceneManager.UnloadSceneAsync(extraScene);
            yield return null;

            Check($"TK-3 추가 씬을 언로드하면 그 씬의 ASC가 파괴되고 Tick 대상에서 빠짐 — 등록 −1, 에러 없음 (관측 {countBefore}→{registered.Count})", inExtra == null && registered.Count == countBefore - 1 && _errorLogs == errorsBefore);

            AbilitySystemComponent persistent = MakeAsc("Lifecycle_Persistent");
            DontDestroyOnLoad(persistent.gameObject);
            persistent.ApplyGameplayEffectToSelf(brief);
            yield return new WaitForSeconds(0.4f);

            Check("TK-3b DontDestroyOnLoad로 옮긴 ASC도 등록이 유지되고 지속 0.2초 GE가 만료", registered.Contains(persistent) && CountEffects(persistent, brief) == 0 && _errorLogs == errorsBefore);

            Destroy(persistent.gameObject);
            yield return null;
        }

        // 일시정지(SettingsMenu가 여는 것과 같은 timeScale 0)는 GE 시계도 세운다 — UE 게임 일시정지에서 TimerManager가 멈추는 것과 같다(LevelTick.cpp:1812)
        private IEnumerator PausesWithTimeScale()
        {
            GameplayEffectAsset brief = MakeEffect(GameplayEffectType.Duration, MakeModifier(CharacterAttributeSet.SpeedAttribute, 3f));
            SetPrivateField(brief, "_durationMagnitude", MakeScalableMagnitude(0.3f));

            AbilitySystemComponent asc = MakeAsc("Lifecycle_TimeScale");
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(brief);
            float previousScale = Time.timeScale;
            Time.timeScale = 0f;
            yield return new WaitForSecondsRealtime(0.5f);
            bool heldWhilePaused = CountEffects(asc, brief) == 1 && Approx(Speed(asc), 3f);
            ActiveGameplayEffect active = asc.GetActiveGameplayEffect(handle);
            float remainingWhilePaused = active == null ? -1f : active.GetTimeRemaining(asc.GetWorldTime());
            Time.timeScale = previousScale;
            yield return new WaitForSeconds(0.45f);

            Check($"TK-4 timeScale 0인 동안(실제 0.5초) 지속 0.3초 GE가 남고 남은 시간도 줄지 않음, 되돌리면 이어서 흘러 만료 (관측 멈춘 동안 남은 {remainingWhilePaused:F3}초)", heldWhilePaused && remainingWhilePaused > 0.25f && CountEffects(asc, brief) == 0 && Approx(Speed(asc), 0f));

            Destroy(asc.gameObject);
            yield return null;
        }

        // 변경 전엔 ASC마다 자기 Update라 Unity가 예외를 ASC별로 격리했다 — 중앙 Tick도 한 ASC의 예외가 다른 ASC를 막지 않아야 한다
        private IEnumerator TickIsolatesCallbackException()
        {
            GameplayEffectAsset brief = MakeEffect(GameplayEffectType.Duration, MakeModifier(CharacterAttributeSet.SpeedAttribute, 1f));
            SetPrivateField(brief, "_durationMagnitude", MakeScalableMagnitude(0.1f));

            AbilitySystemComponent thrower = MakeAsc("Lifecycle_TickThrower");
            AbilitySystemComponent next = MakeAsc("Lifecycle_TickAfterThrower");
            IList registered = TickerRegistered();
            bool throwerFirst = registered.IndexOf(thrower) >= 0 && registered.IndexOf(thrower) < registered.IndexOf(next);
            int throwerFrame = -1;
            int nextFrame = -1;
            thrower.OnAnyGameplayEffectRemoved += removed =>
            {
                throwerFrame = Time.frameCount;
                throw new InvalidOperationException(IntendedExceptionMessage);
            };
            next.OnAnyGameplayEffectRemoved += removed => nextFrame = Time.frameCount;
            thrower.ApplyGameplayEffectToSelf(brief);
            next.ApplyGameplayEffectToSelf(brief);

            int errorsBefore = _errorLogs;
            int intendedBefore = _intendedExceptions;
            yield return new WaitForSeconds(0.4f);

            Check($"TK-1 한 ASC의 Tick 콜백에서 예외가 나도 같은 프레임에 뒤 ASC의 GE가 만료, 예외는 1번 기록 — 변경 전(ASC별 Update)과 같게 (전제: 던지는 쪽이 먼저 등록 {throwerFirst}, 관측 프레임 {throwerFrame}/{nextFrame}, 예외 {_intendedExceptions - intendedBefore}번)", throwerFirst && throwerFrame > 0 && nextFrame == throwerFrame && _intendedExceptions - intendedBefore == 1 && _errorLogs == errorsBefore && CountEffects(thrower, brief) == 0);

            Destroy(thrower.gameObject);
            Destroy(next.gameObject);
            yield return null;
        }

        // 셀프체크 ED는 시계를 바꿔 끼우고 Tick을 직접 불렀다 — 여기선 실제 시간이 흐르고 중앙 Tick이 만료시킨다
        private IEnumerator ExtendDurationExpiresOnTicker()
        {
            GameplayEffectAsset extend = MakeExtendEffect(GameplayEffectStackingExpirationPolicy.ClearEntireStack);
            AbilitySystemComponent asc = MakeAsc("Lifecycle_ExtendClear");
            var observed = new ExtendObservation();
            int errorsBefore = _errorLogs;
            yield return ObserveExtendUntilRemoved(asc, extend, observed);

            Check($"EP-1 지속 {ExtendBaseDuration}초 Extend GE를 {ExtendReapplyDelay}초 뒤 다시 걸면 지속 시간 = {ExtendBaseDuration} + 남은 시간 (관측 남은 {observed.RemainingBefore:F3} → {observed.Extended:F3})", observed.Reapplied && Approx(observed.Extended, ExtendBaseDuration + observed.RemainingBefore));
            Check($"EP-2 Refresh였으면 끝났을 시점({ExtendBaseDuration}초 뒤)에도 스택 2·Speed {2 * ExtendSpeedPerStack} 유지 (관측 확인 {observed.SampledPastRefresh}/{observed.HeldPastRefresh})", observed.SampledPastRefresh && observed.HeldPastRefresh);
            Check($"EP-3 중앙 Tick이 늘어난 끝 시각에 통째로 제거, Speed 0 (관측 끝 시각과 차이 {observed.RemovedAt - observed.ExpectedEnd:F4}초, 그 프레임 {observed.RemovedFrameDelta:F4}초)", EndedOnTime(observed.RemovedAt, observed.ExpectedEnd, observed.RemovedFrameDelta) && CountEffects(asc, extend) == 0 && Approx(Speed(asc), 0f));
            Check("EP-7a Extend × ClearEntireStack 동안 에러 없음", _errorLogs == errorsBefore);

            Destroy(asc.gameObject);
            yield return null;
        }

        // UE도 Extend + 만료가 ClearEntireStack이 아니면 경고만 낸다(GameplayEffect.cpp:343) — 스택 하나가 빠지면 늘어난 지속 시간 전체로 다시 시작한다
        private IEnumerator ExtendThenRemoveSingleRestartsOnTicker()
        {
            GameplayEffectAsset extend = MakeExtendEffect(GameplayEffectStackingExpirationPolicy.RemoveSingleStackAndRefreshDuration);
            AbilitySystemComponent asc = MakeAsc("Lifecycle_ExtendRemoveSingle");
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(extend);
            yield return new WaitForSeconds(ExtendReapplyDelay);

            asc.ApplyGameplayEffectToSelf(extend);
            ActiveGameplayEffect active = asc.GetActiveGameplayEffect(handle);
            if (active == null || asc.GetCurrentStackCount(handle) != 2)
            {
                Check("EP-4 전제 불성립 — 다시 걸기 전에 GE가 만료됨(프레임이 너무 느림)", false);
                Destroy(asc.gameObject);
                yield break;
            }

            float extended = active.GetDuration();
            double firstEnd = active.GetEndTime();
            double droppedAt = -1d;
            float droppedFrameDelta = 0f;
            float speedAfterDrop = -1f;
            double removedAt = -1d;
            float removedFrameDelta = 0f;
            ActiveGameplayEffectEvents events = asc.GetActiveEffectEventSet(handle);
            events.OnStackChanged += (changed, newCount, oldCount) =>
            {
                if (oldCount == 2 && newCount == 1)
                {
                    droppedAt = asc.GetWorldTime();
                    droppedFrameDelta = Time.deltaTime;
                    speedAfterDrop = Speed(asc);
                }
            };
            asc.OnAnyGameplayEffectRemoved += removed =>
            {
                removedAt = asc.GetWorldTime();
                removedFrameDelta = Time.deltaTime;
            };

            int errorsBefore = _errorLogs;
            float deadline = Time.time + 2f * extended + 0.5f;
            while (removedAt < 0d && Time.time < deadline)
            {
                yield return null;
            }

            Check($"EP-4 늘어난 끝 시각에 스택 2→1, Speed {ExtendSpeedPerStack} (관측 지속 {extended:F3}, 끝 시각과 차이 {droppedAt - firstEnd:F4}초, 그 프레임 {droppedFrameDelta:F4}초, Speed {speedAfterDrop})", EndedOnTime(droppedAt, firstEnd, droppedFrameDelta) && Approx(speedAfterDrop, ExtendSpeedPerStack));
            Check($"EP-5 스택이 빠진 시각 + 늘어난 지속 시간 {extended:F3}초에 제거, Speed 0 (관측 차이 {removedAt - (droppedAt + extended):F4}초, 그 프레임 {removedFrameDelta:F4}초)", droppedAt >= 0d && EndedOnTime(removedAt, droppedAt + extended, removedFrameDelta) && CountEffects(asc, extend) == 0 && Approx(Speed(asc), 0f));
            Check("EP-7b Extend × RemoveSingle 동안 에러 없음", _errorLogs == errorsBefore);

            Destroy(asc.gameObject);
            yield return null;
        }

        private IEnumerator MaxDurationCapsExtendOnTicker()
        {
            GameplayEffectAsset capped = MakeExtendEffect(GameplayEffectStackingExpirationPolicy.ClearEntireStack);
            SetPrivateField(capped, "_maxDurationMagnitude", MakeScalableMagnitude(ExtendMaxDuration));
            AbilitySystemComponent asc = MakeAsc("Lifecycle_ExtendMax");
            var observed = new ExtendObservation();
            int errorsBefore = _errorLogs;
            yield return ObserveExtendUntilRemoved(asc, capped, observed);

            bool overMax = ExtendBaseDuration + observed.RemainingBefore > ExtendMaxDuration;
            Check($"EP-6 늘어난 {ExtendBaseDuration} + 남은 시간이 최대 {ExtendMaxDuration}초를 넘으면 {ExtendMaxDuration}초로 잘리고 다시 건 시각 + {ExtendMaxDuration}초에 제거 (전제 넘음 {overMax}, 관측 지속 {observed.Extended:F3}, 끝 시각과 차이 {observed.RemovedAt - observed.ExpectedEnd:F4}초, 그 프레임 {observed.RemovedFrameDelta:F4}초)", observed.Reapplied && overMax && Approx(observed.Extended, ExtendMaxDuration) && EndedOnTime(observed.RemovedAt, observed.ExpectedEnd, observed.RemovedFrameDelta) && Approx(Speed(asc), 0f));
            Check("EP-7c Extend + 최대 지속 시간 동안 에러 없음", _errorLogs == errorsBefore);

            Destroy(asc.gameObject);
            yield return null;
        }

        // 걸고 → 잠깐 뒤 다시 걸어 늘어난 지속 시간을 재고 → 중앙 Tick이 통째로 지울 때까지 실제 시간으로 기다린다
        private IEnumerator ObserveExtendUntilRemoved(AbilitySystemComponent asc, GameplayEffectAsset definition, ExtendObservation observed)
        {
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(definition);
            asc.OnAnyGameplayEffectRemoved += removed =>
            {
                observed.RemovedAt = asc.GetWorldTime();
                observed.RemovedFrameDelta = Time.deltaTime;
            };
            yield return new WaitForSeconds(ExtendReapplyDelay);

            ActiveGameplayEffect active = asc.GetActiveGameplayEffect(handle);
            if (active == null)
            {
                yield break;
            }

            observed.RemainingBefore = active.GetTimeRemaining(asc.GetWorldTime());
            asc.ApplyGameplayEffectToSelf(definition);
            double reappliedAt = asc.GetWorldTime();
            observed.Reapplied = asc.GetCurrentStackCount(handle) == 2;
            observed.Extended = active.GetDuration();
            observed.ExpectedEnd = reappliedAt + observed.Extended;

            float deadline = Time.time + observed.Extended + 0.5f;
            while (observed.RemovedAt < 0d && Time.time < deadline)
            {
                yield return null;
                if (!observed.SampledPastRefresh && observed.RemovedAt < 0d && asc.GetWorldTime() - reappliedAt > ExtendBaseDuration + 0.02)
                {
                    observed.SampledPastRefresh = true;
                    observed.HeldPastRefresh = asc.GetCurrentStackCount(handle) == 2 && Approx(Speed(asc), 2 * ExtendSpeedPerStack);
                }
            }
        }

        // 끝 시각을 지난 첫 Tick에 끝나야 한다 — 늦어도 그 프레임 간격 안
        private static bool EndedOnTime(double endedAt, double expectedEnd, float frameDelta)
        {
            double late = endedAt - expectedEnd;
            return endedAt >= 0d && late >= -1e-4 && late <= frameDelta + Eps;
        }

        // Ticker 등록 목록(internal)을 리플렉션으로 본다 — 등록·해제 짝을 관측하는 장치
        private static IList TickerRegistered()
        {
            Type tickerType = typeof(AbilitySystemComponent).Assembly.GetType("Core.AbilitySystem.AbilitySystemTicker");
            return (IList)tickerType.GetField("Registered", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        }

        // 취소·종료·해제를 기록하고, 발동 뒤 스스로 끝나지 않고 활성으로 남는 테스트 어빌리티
        [Serializable]
        private sealed class LingeringAbility : GameplayAbility
        {
            public static readonly List<string> Log = new();

            public string Name;
            public bool DestroyOwnerOnCancel;

            public override void EndAbility(GameplayAbilitySpecHandle handle, GameplayAbilityGameObjectInfo gameObjectInfo, bool wasCancelled)
            {
                if (IsEndAbilityValid(handle, gameObjectInfo))
                {
                    Log.Add(wasCancelled ? $"{Name}.Cancel" : $"{Name}.End");
                    if (wasCancelled && DestroyOwnerOnCancel)
                    {
                        UnityEngine.Object.Destroy(gameObjectInfo.OwnerGameObject);
                    }
                }

                base.EndAbility(handle, gameObjectInfo, wasCancelled);
            }

            public override void OnRemoveAbility(GameplayAbilityGameObjectInfo gameObjectInfo, GameplayAbilitySpec spec)
            {
                Log.Add($"{Name}.OnRemove");
            }
        }

        private sealed class ExtendObservation
        {
            public bool Reapplied;
            public float RemainingBefore;
            public float Extended;
            public double ExpectedEnd;
            public bool SampledPastRefresh;
            public bool HeldPastRefresh;
            public double RemovedAt = -1d;
            public float RemovedFrameDelta;
        }

        private static int Count(string entry)
        {
            return LingeringAbility.Log.FindAll(logged => logged == entry).Count;
        }

        private static AbilitySystemComponent MakeAsc(string name)
        {
            var asc = new GameObject(name).AddComponent<AbilitySystemComponent>();
            asc.AddSpawnedAttribute(new CharacterAttributeSet());
            return asc;
        }

        // 비활성으로 만들어 Awake 전에 설정을 넣고 켠다 — 씬에 놓인 오브젝트가 직렬화된 설정으로 깨어나는 것과 같은 순서.
        private static AbilitySystemComponent MakeDummy(string name, GameplayEffectAsset defaultAttributes)
        {
            var go = new GameObject(name);
            go.SetActive(false);
            var asc = go.AddComponent<AbilitySystemComponent>();
            var dummy = go.AddComponent<TrainingDummy>();
            SetPrivateField(dummy, "_defaultAttributes", defaultAttributes);
            go.SetActive(true);
            return asc;
        }

        private GameplayAbilityAsset MakeAbilityAsset(GameplayAbility template, GameplayAbilityInstancingPolicy policy = GameplayAbilityInstancingPolicy.InstancedPerExecution)
        {
            SetPrivateField(template, "_instancingPolicy", policy);

            var asset = ScriptableObject.CreateInstance<GameplayAbilityAsset>();
            SetPrivateField(asset, "_abilityTemplate", template);

            _created.Add(asset);
            return asset;
        }

        private GameplayEffectAsset MakeEffect(GameplayEffectType type, params GameplayModifier[] modifiers)
        {
            var ge = ScriptableObject.CreateInstance<GameplayEffectAsset>();
            SetPrivateField(ge, "_type", type);
            SetPrivateField(ge, "_modifiers", new List<GameplayModifier>(modifiers));
            ge.OnGameplayEffectChanged();

            _created.Add(ge);
            return ge;
        }

        private GameplayEffectAsset MakeStackingEffect(GameplayEffectStackingType stackingType, GameplayModifier modifier)
        {
            GameplayEffectAsset ge = MakeEffect(GameplayEffectType.Duration, modifier);
            SetPrivateField(ge, "_durationMagnitude", MakeScalableMagnitude(100f));
            SetPrivateField(ge, "_stackingType", stackingType);
            return ge;
        }

        private GameplayEffectAsset MakeExtendEffect(GameplayEffectStackingExpirationPolicy expirationPolicy)
        {
            GameplayEffectAsset ge = MakeStackingEffect(GameplayEffectStackingType.AggregateByTarget, MakeModifier(CharacterAttributeSet.SpeedAttribute, ExtendSpeedPerStack));
            SetPrivateField(ge, "_durationMagnitude", MakeScalableMagnitude(ExtendBaseDuration));
            SetPrivateField(ge, "_stackDurationRefreshPolicy", GameplayEffectStackingDurationPolicy.ExtendDuration);
            SetPrivateField(ge, "_stackExpirationPolicy", expirationPolicy);
            return ge;
        }

        private static int CountEffects(AbilitySystemComponent asc, GameplayEffectAsset definition)
        {
            int count = 0;
            foreach (ActiveGameplayEffect active in asc.GetActiveGameplayEffects())
            {
                if (active.Spec.Definition == definition)
                {
                    count++;
                }
            }

            return count;
        }

        private static GameplayModifier MakeModifier(GameplayAttributeHandle attribute, float magnitude)
        {
            object magnitudeBoxed = default(GameplayEffectModifierMagnitude);
            SetPrivateField(magnitudeBoxed, "_magnitudeCalculationType", MagnitudeCalculationType.ScalableFloat);
            SetPrivateField(magnitudeBoxed, "_scalableFloatMagnitude", new ScalableFloat(magnitude));
            return MakeModifier(attribute, (GameplayEffectModifierMagnitude)magnitudeBoxed);
        }

        private static GameplayModifier MakeAttributeBasedModifier(GameplayAttributeHandle attribute, GameplayEffectAttributeCaptureDefinition captureDefinition)
        {
            var attributeBased = new AttributeBasedFloat();
            SetPrivateField(attributeBased, "_backingAttribute", captureDefinition);
            SetPrivateField(attributeBased, "_captureValueType", AttributeCaptureValueType.CurrentValue);
            SetPrivateField(attributeBased, "_coefficient", new ScalableFloat(1f));

            object magnitudeBoxed = default(GameplayEffectModifierMagnitude);
            SetPrivateField(magnitudeBoxed, "_magnitudeCalculationType", MagnitudeCalculationType.AttributeBased);
            SetPrivateField(magnitudeBoxed, "_attributeBasedMagnitude", attributeBased);
            return MakeModifier(attribute, (GameplayEffectModifierMagnitude)magnitudeBoxed);
        }

        private static GameplayModifier MakeModifier(GameplayAttributeHandle attribute, GameplayEffectModifierMagnitude magnitude)
        {
            object modifierBoxed = default(GameplayModifier);
            SetPrivateField(modifierBoxed, "_attribute", new GameplayAttribute(attribute));
            SetPrivateField(modifierBoxed, "_operation", GameplayModifierOperation.AddBase);
            SetPrivateField(modifierBoxed, "_modifierMagnitude", magnitude);
            return (GameplayModifier)modifierBoxed;
        }

        private static float Stamina(AbilitySystemComponent asc)
        {
            return asc.GetAttributeCurrentValue(CharacterAttributeSet.StaminaAttribute);
        }

        private static float Speed(AbilitySystemComponent asc)
        {
            return asc.GetAttributeCurrentValue(CharacterAttributeSet.SpeedAttribute);
        }

        // 기반 클래스의 private 필드(GameplayAbility의 정책 칸)도 찾도록 상속 계층을 올라간다.
        private static FieldInfo FindPrivateField(Type type, string name)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                FieldInfo field = current.GetField(name, NonPublicInstance);
                if (field != null)
                {
                    return field;
                }
            }

            throw new InvalidOperationException($"필드 '{name}'을 {type.Name}에서 찾지 못함.");
        }

        private static GameplayEffectModifierMagnitude MakeScalableMagnitude(float value)
        {
            object magnitudeBoxed = default(GameplayEffectModifierMagnitude);
            SetPrivateField(magnitudeBoxed, "_magnitudeCalculationType", MagnitudeCalculationType.ScalableFloat);
            SetPrivateField(magnitudeBoxed, "_scalableFloatMagnitude", new ScalableFloat(value));
            return (GameplayEffectModifierMagnitude)magnitudeBoxed;
        }

        private static void SetPrivateField(object target, string name, object value)
        {
            FindPrivateField(target.GetType(), name).SetValue(target, value);
        }

        private static object GetPrivateField(object target, string name)
        {
            return FindPrivateField(target.GetType(), name).GetValue(target);
        }

        private static bool Approx(float a, float b)
        {
            return Mathf.Abs(a - b) < Eps;
        }

        private void Check(string label, bool condition)
        {
            if (condition)
            {
                _passed++;
                Debug.Log($"[LifecyclePlayMode PASS] {label}");
            }
            else
            {
                _failed++;
                Debug.LogError($"[LifecyclePlayMode FAIL] {label}");
            }
        }

        private void CountErrorLogs(string message, string stackTrace, LogType type)
        {
            if (message.Contains(IntendedExceptionMessage))
            {
                _intendedExceptions++;
                return;
            }

            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                if (!message.Contains("[LifecyclePlayMode FAIL]"))
                {
                    _errorLogs++;
                }
            }
        }
    }
}
