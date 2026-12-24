using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Character;
using Core.AbilitySystem;
using Core.AbilitySystem.Attribute;
using Core.AbilitySystem.Effect;
using Core.AbilitySystem.GameplayEffectComponents;
using Core.AbilitySystem.Tag;
using UnityEditor;
using UnityEngine;

namespace Test.Editor
{
    // 클릭 한 번으로 GE Component 호출(이벤트 함수)과 GE 켜고 끄기(inhibit)가 UE 5.6처럼 동작하는지 검증하는 에디터 전용 셀프체크(Play 모드 불필요).
    // 호출을 기록하는 테스트 전용 Component(RecordingComponent)를 GE에 넣어 본다.
    // A: 호출 순서·인자 / B: CanApply 차단 / C: OnAddedToActiveContainer 결과와 inhibit / D: 꺼진 주기 GE
    // E: Asset Tags Component — 상속 태그 계산(InheritedTagContainer), GE 캐시, Spec 태그, 판정 경로
    // F: Granted Tags / G: Target Tag Requirements / H: GameplayEffectQuery·ASC 질의·제거 API / I: Remove Other Component
    public static class GameplayEffectComponentSelfCheck
    {
        private const float Eps = 0.001f;
        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [NativeTag] private static readonly NativeGameplayTag GrantedTag = new("Test.GEComponent.Granted");
        [NativeTag] private static readonly NativeGameplayTag AssetParentTag = new("Test.GEComponent.Asset");
        [NativeTag] private static readonly NativeGameplayTag AssetChildTag = new("Test.GEComponent.Asset.Child");
        [NativeTag] private static readonly NativeGameplayTag OtherTag = new("Test.GEComponent.Other");

        [MenuItem("Tools/Ability System/Run GE Component Self-Check")]
        public static void Run()
        {
            int passed = 0;
            int failed = 0;

            void Check(string label, bool condition)
            {
                if (condition)
                {
                    passed++;
                    Debug.Log($"[GEComponent PASS] {label}");
                }
                else
                {
                    failed++;
                    Debug.LogError($"[GEComponent FAIL] {label}");
                }
            }

            GameplayTag grantedTag = GrantedTag.GetTag();
            var assetTags = new AssetTestTags(AssetParentTag.GetTag(), AssetChildTag.GetTag(), OtherTag.GetTag());
            Check("0-1 native 태그 Test.GEComponent.Granted 유효", grantedTag.IsValid());
            Check("0-2 native 태그 Test.GEComponent.Asset·Asset.Child·Other 유효", assetTags.IsValid());
            if (!grantedTag.IsValid() || !assetTags.IsValid())
            {
                Debug.LogError($"[GEComponent Self-Check] 테스트 태그 준비 실패로 중단 — passed {passed} / failed {failed}");
                return;
            }

            GameObject go = new GameObject("GameplayEffectComponentSelfCheck_Temp");
            try
            {
                AbilitySystemComponent asc = go.AddComponent<AbilitySystemComponent>();
                EnsureInitialized(asc);
                AddCharacterSet(asc, 100f);

                var registered = (System.Collections.IList)typeof(AbilitySystemComponent).Assembly.GetType("Core.AbilitySystem.AbilitySystemTicker").GetField("Registered", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                Check($"TK-8 에디트 모드에서 깨운(Awake) ASC는 Tick 대상에 등록되지 않음 — Play 밖에선 Ticker가 돌지 않는다 (D40, 관측 등록 {registered.Count})", !registered.Contains(asc));

                RunCallOrderChecks(asc, Check);
                RunCanApplyChecks(asc, Check);
                RunInhibitChecks(asc, grantedTag, Check);
                RunPeriodicInhibitChecks(asc, Check);
                RunInheritedTagContainerChecks(assetTags, Check);
                RunAssetTagsChecks(asc, assetTags, Check);
                RunGrantedTagsChecks(asc, assetTags, Check);
                RunTargetTagRequirementsChecks(asc, assetTags, Check);
                RunEffectQueryChecks(asc, assetTags, Check);
                RunRemoveOtherChecks(asc, assetTags, Check);
                RunStackingChecks(asc, grantedTag, Check);
                RunStackExpirationChecks(asc, grantedTag, Check);
                RunStackOverflowChecks(asc, grantedTag, assetTags, Check);
                RunStackCountChecks(asc, grantedTag, Check);
                RunStackMatchingEdgeChecks(asc, grantedTag, assetTags, Check);
                RunStackPeriodPolicyChecks(asc, Check);
                RunStackOverflowEdgeChecks(asc, grantedTag, Check);
                RunStackExpirationEdgeChecks(asc, grantedTag, Check);
                RunStackDurationExtendChecks(asc, grantedTag, Check);
                RunDurationMagnitudeChecks(asc, grantedTag, Check);
                RunStackCountEdgeChecks(asc, grantedTag, Check);
                RunFactorInStackCountChecks(asc, grantedTag, Check);
                RunStackInhibitChecks(asc, grantedTag, Check);
                RunFinalPeriodicExecutionChecks(asc, Check);
                RunRemoveBySourceEffectChecks(asc, grantedTag, Check);
                RunTickModificationChecks(Check);
            }
            catch (Exception e)
            {
                Check($"ASC 검사 중 예외: {e.GetType().Name} — {e.Message}", false);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }

            Debug.Log($"[GEComponent Self-Check] passed {passed} / failed {failed}");
        }

        // 받은 호출을 "이름.함수" 꼴로 공유 로그에 남기고, 인자를 들고 있는 테스트 전용 Component
        [Serializable]
        private sealed class RecordingComponent : GameplayEffectComponent
        {
            public bool AllowApply = true;
            public bool ShouldBeActive = true;

            public GameplayEffectSpec CanApplySpec;
            public ActiveGameplayEffect AddedActive;
            public bool AddedWasInContainer;
            public GameplayEffectSpec ExecutedSpec;
            public GameplayEffectSpec AppliedSpec;
            public readonly List<ActiveGameplayEffectsContainer> Containers = new();

            private readonly string _name;
            private readonly List<string> _log;

            public RecordingComponent(string name, List<string> log)
            {
                _name = name;
                _log = log;
            }

            public override bool CanGameplayEffectApply(ActiveGameplayEffectsContainer activeGameplayEffectsContainer, GameplayEffectSpec spec)
            {
                _log.Add($"{_name}.CanApply");
                Containers.Add(activeGameplayEffectsContainer);
                CanApplySpec = spec;
                return AllowApply;
            }

            public override bool OnActiveGameplayEffectAdded(ActiveGameplayEffectsContainer activeGameplayEffectsContainer, ActiveGameplayEffect activeGameplayEffect)
            {
                _log.Add($"{_name}.Added");
                Containers.Add(activeGameplayEffectsContainer);
                AddedActive = activeGameplayEffect;
                IReadOnlyDictionary<ActiveGameplayEffectHandle, ActiveGameplayEffect> activeEffects = activeGameplayEffectsContainer.ActiveGameplayEffects;
                AddedWasInContainer = activeEffects.ContainsKey(activeGameplayEffect.Handle);
                return ShouldBeActive;
            }

            public override void OnGameplayEffectExecuted(ActiveGameplayEffectsContainer activeGameplayEffectsContainer, GameplayEffectSpec spec)
            {
                _log.Add($"{_name}.Executed");
                Containers.Add(activeGameplayEffectsContainer);
                ExecutedSpec = spec;
            }

            public override void OnGameplayEffectApplied(ActiveGameplayEffectsContainer activeGameplayEffectsContainer, GameplayEffectSpec spec)
            {
                _log.Add($"{_name}.Applied");
                Containers.Add(activeGameplayEffectsContainer);
                AppliedSpec = spec;
            }

            public override void OnGameplayEffectChanged()
            {
                _log.Add($"{_name}.Changed");
            }
        }

        // ── A. 호출 순서·인자 ──
        private static void RunCallOrderChecks(AbilitySystemComponent asc, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            List<string> log = new List<string>();

            // Instant
            RecordingComponent instantRecorder = new RecordingComponent("R", log);
            GameplayEffectAsset instant = MakeGameplayEffect(GameplayEffectType.Instant, new GameplayEffectComponent[] { instantRecorder }, MakeModifier(health, 30f));
            GameplayEffectSpec instantSpec = asc.MakeOutgoingSpec(instant);
            ActiveGameplayEffectHandle instantHandle = asc.ApplyGameplayEffectSpecToSelf(instantSpec);

            check("A-1 Instant: CanApply → Executed → Applied", IsLog(log, "R.CanApply", "R.Executed", "R.Applied"));
            check("A-2 Instant: Invalid 핸들, Base 130", !instantHandle.IsValid && IsBaseAndCurrent(asc, health, 130f));
            check("A-3 CanApply는 넘긴 Spec 원본을 받고, 모든 호출이 이 ASC의 컨테이너를 받는다", ReferenceEquals(instantRecorder.CanApplySpec, instantSpec) && AllSame(instantRecorder.Containers, container));
            check("A-4 Executed·Applied는 적용 때 만든 같은 복사본을 받는다", instantRecorder.ExecutedSpec != null && ReferenceEquals(instantRecorder.ExecutedSpec, instantRecorder.AppliedSpec) && !ReferenceEquals(instantRecorder.AppliedSpec, instantSpec));
            SetBase(asc, health, 100f);

            // Infinite(period 0)
            log.Clear();
            RecordingComponent infiniteRecorder = new RecordingComponent("R", log);
            GameplayEffectAsset infinite = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { infiniteRecorder }, MakeModifier(health, 50f));
            ActiveGameplayEffectHandle infiniteHandle = asc.ApplyGameplayEffectToSelf(infinite);
            ActiveGameplayEffect addedActive = infiniteRecorder.AddedActive;

            check("A-5 Infinite(period 0): CanApply → Added → Applied, Executed 없음", IsLog(log, "R.CanApply", "R.Added", "R.Applied"));
            check("A-6 Added는 반환 핸들의 활성 GE를, 이미 활성 목록에 든 채로 받는다", addedActive != null && addedActive.Handle.Equals(infiniteHandle) && infiniteRecorder.AddedWasInContainer);
            check("A-7 Added가 true면 켜진 채 시작: IsInhibited false, Current 150", addedActive != null && !addedActive.IsInhibited && Approx(asc.GetAttributeCurrentValue(health), 150f));

            log.Clear();
            bool removed = asc.RemoveActiveGameplayEffect(infiniteHandle);
            check("A-8 제거: Component 호출 없음(UE에 제거 훅 없음), Current 100", removed && log.Count == 0 && Approx(asc.GetAttributeCurrentValue(health), 100f));

            // Periodic(적용 시 실행)
            log.Clear();
            RecordingComponent periodicRecorder = new RecordingComponent("R", log);
            GameplayEffectAsset periodic = MakePeriodicEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { periodicRecorder }, MakeModifier(health, 10f));
            ActiveGameplayEffectHandle periodicHandle = asc.ApplyGameplayEffectToSelf(periodic);

            check("A-9 Periodic(적용 시 실행): CanApply → Added → Applied → Executed, Base 110", IsLog(log, "R.CanApply", "R.Added", "R.Applied", "R.Executed") && IsBaseAndCurrent(asc, health, 110f));

            log.Clear();
            AdvanceTime(container, 1.1f);
            check("A-10 주기 1회: Executed만, Base 120", IsLog(log, "R.Executed") && IsBaseAndCurrent(asc, health, 120f));

            asc.RemoveActiveGameplayEffect(periodicHandle);
            SetBase(asc, health, 100f);

            // Component 여러 개 + 타입을 고르지 않은 빈 칸
            log.Clear();
            RecordingComponent first = new RecordingComponent("R1", log);
            RecordingComponent second = new RecordingComponent("R2", log);
            GameplayEffectAsset multi = MakeGameplayEffect(GameplayEffectType.Instant, new GameplayEffectComponent[] { first, null, second });
            asc.ApplyGameplayEffectToSelf(multi);

            check("A-11 Component 여러 개·빈 칸: 함수마다 목록 순서대로 부르고 빈 칸은 건너뛴다", IsLog(log, "R1.CanApply", "R2.CanApply", "R1.Executed", "R2.Executed", "R1.Applied", "R2.Applied"));

            log.Clear();
            multi.OnGameplayEffectChanged();
            check("A-12 GE의 OnGameplayEffectChanged가 Component마다 전달된다", IsLog(log, "R1.Changed", "R2.Changed"));

            UnityEngine.Object.DestroyImmediate(instant);
            UnityEngine.Object.DestroyImmediate(infinite);
            UnityEngine.Object.DestroyImmediate(periodic);
            UnityEngine.Object.DestroyImmediate(multi);
        }

        // ── B. CanApply 차단 ──
        private static void RunCanApplyChecks(AbilitySystemComponent asc, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            List<string> log = new List<string>();

            RecordingComponent blocker = new RecordingComponent("B1", log) { AllowApply = false };
            RecordingComponent after = new RecordingComponent("B2", log);
            GameplayEffectAsset instant = MakeGameplayEffect(GameplayEffectType.Instant, new GameplayEffectComponent[] { blocker, after }, MakeModifier(health, 30f));
            ActiveGameplayEffectHandle instantHandle = asc.ApplyGameplayEffectToSelf(instant);

            check("B-1 Instant CanApply false: 적용 안 됨(Base 100), 뒤 Component의 CanApply를 포함해 다른 호출 없음", !instantHandle.IsValid && IsLog(log, "B1.CanApply") && IsBaseAndCurrent(asc, health, 100f));

            log.Clear();
            int activeCountBefore = container.ActiveGameplayEffects.Count;
            GameplayEffectAsset infinite = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { blocker }, MakeModifier(health, 50f));
            ActiveGameplayEffectHandle infiniteHandle = asc.ApplyGameplayEffectToSelf(infinite);

            check("B-2 Infinite CanApply false: Invalid 핸들, 활성 목록에 안 들어감, Added·Applied 없음, Current 100", !infiniteHandle.IsValid && container.ActiveGameplayEffects.Count == activeCountBefore && IsLog(log, "B1.CanApply") && Approx(asc.GetAttributeCurrentValue(health), 100f));

            UnityEngine.Object.DestroyImmediate(instant);
            UnityEngine.Object.DestroyImmediate(infinite);
        }

        // ── C. OnAddedToActiveContainer 결과와 inhibit ──
        private static void RunInhibitChecks(AbilitySystemComponent asc, GameplayTag grantedTag, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            IReadOnlyDictionary<ActiveGameplayEffectHandle, ActiveGameplayEffect> activeEffects = container.ActiveGameplayEffects;
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            List<string> log = new List<string>();

            RecordingComponent off = new RecordingComponent("C1", log) { ShouldBeActive = false };
            RecordingComponent on = new RecordingComponent("C2", log);
            GameplayEffectAsset ge = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { off, on }, MakeModifier(health, 50f));
            GrantTag(ge, grantedTag);
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge);

            check("C-1 한 Component가 Added에서 false여도 나머지 Component의 Added를 부른다", IsLog(log, "C1.CanApply", "C2.CanApply", "C1.Added", "C2.Added", "C1.Applied", "C2.Applied"));

            bool isActive = activeEffects.TryGetValue(handle, out ActiveGameplayEffect active);
            check("C-2 꺼진 채 시작: 핸들 유효, 활성 목록에 있음, IsInhibited true", handle.IsValid && isActive && active.IsInhibited);
            check("C-3 꺼진 GE는 modifier·부여 태그를 걸지 않는다: Current 100, 태그 0", IsCurrentAndTag(asc, health, 100f, grantedTag, 0));

            ActiveGameplayEffectHandle returned = asc.SetActiveGameplayEffectInhibit(handle, false);
            check("C-4 켜기: 같은 핸들 반환, IsInhibited false, Current 150, 태그 1", returned.Equals(handle) && isActive && !active.IsInhibited && IsCurrentAndTag(asc, health, 150f, grantedTag, 1));

            returned = asc.SetActiveGameplayEffectInhibit(handle, false);
            check("C-5 켜진 GE를 다시 켜기: 같은 핸들, 두 번 걸지 않음(Current 150, 태그 1)", returned.Equals(handle) && IsCurrentAndTag(asc, health, 150f, grantedTag, 1));

            returned = asc.SetActiveGameplayEffectInhibit(handle, true);
            check("C-6 끄기: 제거되지 않고 효과만 거둠(활성 목록에 있음, Current 100, 태그 0)", returned.Equals(handle) && activeEffects.ContainsKey(handle) && active.IsInhibited && IsCurrentAndTag(asc, health, 100f, grantedTag, 0));

            // 같은 태그를 Loose로 1개 넣어 두면, 꺼진 GE 제거가 태그를 한 번 더 빼는지 개수로 드러난다
            asc.AddLooseGameplayTag(grantedTag);
            log.Clear();
            bool removed = asc.RemoveActiveGameplayEffect(handle);
            check("C-7 꺼진 GE 제거: true, 거둔 효과를 또 거두지 않음(Loose 태그 1개 그대로, Current 100), Component 호출 없음", removed && !activeEffects.ContainsKey(handle) && IsCurrentAndTag(asc, health, 100f, grantedTag, 1) && log.Count == 0);
            asc.RemoveLooseGameplayTag(grantedTag);

            // 켜진 채 시작한 GE의 부여 태그
            RecordingComponent always = new RecordingComponent("C3", log);
            GameplayEffectAsset granting = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { always }, MakeModifier(health, 50f));
            GrantTag(granting, grantedTag);
            ActiveGameplayEffectHandle grantingHandle = asc.ApplyGameplayEffectToSelf(granting);
            bool grantedWhileActive = IsCurrentAndTag(asc, health, 150f, grantedTag, 1);
            asc.RemoveActiveGameplayEffect(grantingHandle);
            check("C-8 켜진 GE: 부여 태그 1·Current 150 → 제거 후 0·100", grantedWhileActive && IsCurrentAndTag(asc, health, 100f, grantedTag, 0));

            // 켜는 중 부여 태그 이벤트가 GE를 제거하는 경우(UE는 Invalid 핸들로 알린다)
            RecordingComponent offAgain = new RecordingComponent("C4", log) { ShouldBeActive = false };
            GameplayEffectAsset selfRemoving = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { offAgain }, MakeModifier(health, 50f));
            GrantTag(selfRemoving, grantedTag);
            ActiveGameplayEffectHandle selfRemovingHandle = asc.ApplyGameplayEffectToSelf(selfRemoving);

            void RemoveOnGranted(GameplayTag tag, int newCount)
            {
                if (newCount > 0)
                {
                    asc.RemoveActiveGameplayEffect(selfRemovingHandle);
                }
            }

            asc.RegisterGameplayTagEvent(grantedTag, RemoveOnGranted);
            returned = asc.SetActiveGameplayEffectInhibit(selfRemovingHandle, false);
            asc.UnregisterGameplayTagEvent(RemoveOnGranted, grantedTag);
            check("C-9 켜는 중 태그 이벤트가 GE를 제거: Invalid 반환, 활성 목록에 없음, 태그 0, Current 100", !returned.IsValid && !activeEffects.ContainsKey(selfRemovingHandle) && IsCurrentAndTag(asc, health, 100f, grantedTag, 0));

            UnityEngine.Object.DestroyImmediate(ge);
            UnityEngine.Object.DestroyImmediate(granting);
            UnityEngine.Object.DestroyImmediate(selfRemoving);
        }

        // ── D. 꺼진 주기 GE ──
        private static void RunPeriodicInhibitChecks(AbilitySystemComponent asc, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            List<string> log = new List<string>();

            RecordingComponent off = new RecordingComponent("D1", log) { ShouldBeActive = false };
            GameplayEffectAsset periodic = MakePeriodicEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { off }, MakeModifier(health, 10f));
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(periodic);

            check("D-1 꺼진 채 시작한 주기 GE: Applied는 부르지만 적용 시 실행은 안 함(Base 100)", IsLog(log, "D1.CanApply", "D1.Added", "D1.Applied") && IsBaseAndCurrent(asc, health, 100f));

            log.Clear();
            AdvanceTime(container, 1.1f);
            check("D-2 꺼진 동안 주기가 와도 실행 안 함(Executed 없음, Base 100)", log.Count == 0 && IsBaseAndCurrent(asc, health, 100f));

            asc.SetActiveGameplayEffectInhibit(handle, false);
            AdvanceTime(container, 1f);
            check("D-3 켠 뒤 주기: Executed, Base 110", IsLog(log, "D1.Executed") && IsBaseAndCurrent(asc, health, 110f));

            asc.RemoveActiveGameplayEffect(handle);
            SetBase(asc, health, 100f);

            UnityEngine.Object.DestroyImmediate(periodic);
        }

        // ── S. GE 스택(같은 GE를 다시 걸면 새로 만들지 않고 스택을 더하고 갱신) ──
        private static void RunStackingChecks(AbilitySystemComponent asc, GameplayTag grantedTag, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            GameObject otherGo = new GameObject("GameplayEffectComponentSelfCheck_OtherSource");
            try
            {
                AbilitySystemComponent other = otherGo.AddComponent<AbilitySystemComponent>();
                EnsureInitialized(other);
                AddCharacterSet(other, 100f);

                GameplayEffectAsset none = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.None);
                ActiveGameplayEffectHandle n1 = asc.ApplyGameplayEffectToSelf(none);
                ActiveGameplayEffectHandle n2 = asc.ApplyGameplayEffectToSelf(none);
                check("S-1 스택 None: 두 번 걸면 활성 GE 2개", !n1.Equals(n2) && CountActive(asc, none) == 2);
                asc.RemoveActiveGameplayEffect(n1);
                asc.RemoveActiveGameplayEffect(n2);

                GameplayEffectAsset byTarget = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                ActiveGameplayEffectHandle t1 = asc.ApplyGameplayEffectToSelf(byTarget);
                AdvanceTime(container, 3f);
                ActiveGameplayEffectHandle t2 = other.ApplyGameplayEffectToTarget(byTarget, asc);
                check("S-2 ByTarget: 다른 시전자가 다시 걸어도 같은 핸들·활성 1개", t1.Equals(t2) && CountActive(asc, byTarget) == 1);
                check("S-3 Refresh: 다시 건 뒤 남은 시간이 처음(4초)으로", Approx(asc.GetActiveGameplayEffect(t1).GetTimeRemaining(container.GetWorldTime()), 4f));
                check("S-4 스택 2: modifier는 스택 수만큼(Current 120), 부여 태그는 GE 하나라 1", asc.GetCurrentStackCount(t1) == 2 && Approx(asc.GetAttributeCurrentValue(health), 120f) && asc.GetTagCount(grantedTag) == 1);
                AdvanceTime(container, 3.5f);
                check("S-5 처음 적용 기준(6.5초)이 아니라 갱신 기준이라 아직 걸려 있음", asc.GetActiveGameplayEffect(t1) != null);
                AdvanceTime(container, 1f);
                check("S-6 갱신 기준 4초가 지나면 끝남 — modifier·태그 거둠", asc.GetActiveGameplayEffect(t1) == null && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0);

                GameplayEffectAsset neverRefresh = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                SetPrivateField(neverRefresh, "_stackDurationRefreshPolicy", GameplayEffectStackingDurationPolicy.NeverRefresh);
                ActiveGameplayEffectHandle r1 = asc.ApplyGameplayEffectToSelf(neverRefresh);
                AdvanceTime(container, 3f);
                asc.ApplyGameplayEffectToSelf(neverRefresh);
                check("S-7 NeverRefresh: 다시 걸어도 남은 시간 그대로(1초)", Approx(asc.GetActiveGameplayEffect(r1).GetTimeRemaining(container.GetWorldTime()), 1f) && CountActive(asc, neverRefresh) == 1);
                asc.RemoveActiveGameplayEffect(r1);

                GameplayEffectAsset bySource = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateBySource);
                ActiveGameplayEffectHandle s1 = asc.ApplyGameplayEffectToSelf(bySource);
                ActiveGameplayEffectHandle s2 = other.ApplyGameplayEffectToTarget(bySource, asc);
                ActiveGameplayEffectHandle s3 = other.ApplyGameplayEffectToTarget(bySource, asc);
                check("S-8 BySource: 시전자가 다르면 따로, 같으면 합침(활성 2개)", !s1.Equals(s2) && s2.Equals(s3) && CountActive(asc, bySource) == 2);
                asc.RemoveActiveGameplayEffect(s1);
                asc.RemoveActiveGameplayEffect(s2);

                GameplayEffectAsset periodic = MakePeriodicEffect(GameplayEffectType.Infinite, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 10f));
                SetPrivateField(periodic, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
                SetBase(asc, health, 100f);
                ActiveGameplayEffectHandle p1 = asc.ApplyGameplayEffectToSelf(periodic);
                AdvanceTime(container, 0.5f);
                asc.ApplyGameplayEffectToSelf(periodic);
                check("S-9 주기 리셋: 다시 걸면 적용 시 실행을 스택 2로 또 함(110 + 20 = Base 130)", Approx(asc.GetAttributeBaseValue(health), 130f));
                AdvanceTime(container, 0.6f);
                check("S-10 리셋한 뒤 1초가 안 지나 주기 실행 없음(Base 130)", Approx(asc.GetAttributeBaseValue(health), 130f));
                AdvanceTime(container, 0.5f);
                check("S-11 리셋 기준 1초가 지나 스택 2로 주기 실행(Base 150)", Approx(asc.GetAttributeBaseValue(health), 150f));
                asc.RemoveActiveGameplayEffect(p1);
                SetBase(asc, health, 100f);

                UnityEngine.Object.DestroyImmediate(none);
                UnityEngine.Object.DestroyImmediate(byTarget);
                UnityEngine.Object.DestroyImmediate(neverRefresh);
                UnityEngine.Object.DestroyImmediate(bySource);
                UnityEngine.Object.DestroyImmediate(periodic);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(otherGo);
            }
        }

        private static void RunStackExpirationChecks(AbilitySystemComponent asc, GameplayTag grantedTag, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;

            GameplayEffectAsset clear = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            ActiveGameplayEffectHandle c1 = asc.ApplyGameplayEffectToSelf(clear);
            asc.ApplyGameplayEffectToSelf(clear);
            AdvanceTime(container, 4.1f);
            bool isDefaultClear = clear.StackExpirationPolicy == GameplayEffectStackingExpirationPolicy.ClearEntireStack;
            check("X-1 기본값 ClearEntireStack: 스택 2여도 4초가 지나면 통째로 끝남 — modifier·태그 거둠", isDefaultClear && asc.GetActiveGameplayEffect(c1) == null && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0);

            GameplayEffectAsset refresh = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(refresh, "_stackExpirationPolicy", GameplayEffectStackingExpirationPolicy.RefreshDuration);
            ActiveGameplayEffectHandle f1 = asc.ApplyGameplayEffectToSelf(refresh);
            AdvanceTime(container, 4.1f);
            ActiveGameplayEffect refreshed = asc.GetActiveGameplayEffect(f1);
            bool isRestarted = refreshed != null && Approx(refreshed.GetTimeRemaining(container.GetWorldTime()), 4f);
            check("X-2 RefreshDuration: 4초가 지나도 남고 남은 시간이 다시 4초 — modifier·태그 유지", isRestarted && Approx(asc.GetAttributeCurrentValue(health), 110f) && asc.GetTagCount(grantedTag) == 1);
            AdvanceTime(container, 4.1f);
            check("X-3 RefreshDuration: 한 번 더 지나도 남음", asc.GetActiveGameplayEffect(f1) != null && Approx(asc.GetAttributeCurrentValue(health), 110f));
            asc.RemoveActiveGameplayEffect(f1);
            check("X-4 RefreshDuration GE를 직접 지우면 modifier·태그 거둠", asc.GetActiveGameplayEffect(f1) == null && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0);

            GameplayEffectAsset single = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(single, "_stackExpirationPolicy", GameplayEffectStackingExpirationPolicy.RemoveSingleStackAndRefreshDuration);
            ActiveGameplayEffectHandle g1 = asc.ApplyGameplayEffectToSelf(single);
            AdvanceTime(container, 4.1f);
            check("X-5 RemoveSingleStackAndRefreshDuration: 스택 1이면 끝날 때 제거", asc.GetActiveGameplayEffect(g1) == null && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0);

            ActiveGameplayEffectHandle g2 = asc.ApplyGameplayEffectToSelf(single);
            asc.ApplyGameplayEffectToSelf(single);
            AdvanceTime(container, 4.1f);
            ActiveGameplayEffect oneStackLeft = asc.GetActiveGameplayEffect(g2);
            bool restarted = oneStackLeft != null && asc.GetCurrentStackCount(g2) == 1 && Approx(oneStackLeft.GetTimeRemaining(container.GetWorldTime()), 4f);
            check("X-5b RemoveSingleStackAndRefreshDuration 스택 2: 끝나면 스택 하나만 빠지고 지속 시간 다시 4초 — Current 110, 태그 1", restarted && Approx(asc.GetAttributeCurrentValue(health), 110f) && asc.GetTagCount(grantedTag) == 1);
            AdvanceTime(container, 4.1f);
            check("X-5c 남은 스택 1도 끝나면 제거 — Current 100, 태그 0", asc.GetActiveGameplayEffect(g2) == null && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0);

            GameplayEffectAsset noStacking = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.None);
            SetPrivateField(noStacking, "_stackExpirationPolicy", GameplayEffectStackingExpirationPolicy.RefreshDuration);
            ActiveGameplayEffectHandle n1 = asc.ApplyGameplayEffectToSelf(noStacking);
            AdvanceTime(container, 4.1f);
            check("X-6 Stacking None이어도 RefreshDuration이면 남음(UE CheckDuration은 스택 종류를 보지 않음)", asc.GetActiveGameplayEffect(n1) != null);
            asc.RemoveActiveGameplayEffect(n1);

            GameplayEffectAsset periodic = MakePeriodicEffect(GameplayEffectType.Duration, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 10f));
            SetPrivateField(periodic, "_durationMagnitude", MakeScalableMagnitude(4f));
            SetPrivateField(periodic, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(periodic, "_stackExpirationPolicy", GameplayEffectStackingExpirationPolicy.RefreshDuration);
            SetBase(asc, health, 100f);
            ActiveGameplayEffectHandle p1 = asc.ApplyGameplayEffectToSelf(periodic);
            AdvanceTime(container, 4.1f);
            check("X-7 주기 + RefreshDuration: 4초가 지나도 남고 적용 1 + 주기 4회(Base 150)", asc.GetActiveGameplayEffect(p1) != null && Approx(asc.GetAttributeBaseValue(health), 150f));
            AdvanceTime(container, 0.95f);
            check("X-8 RefreshDuration은 주기 시계를 건드리지 않음 — 5초 실행이 그대로(Base 160)", Approx(asc.GetAttributeBaseValue(health), 160f));
            asc.RemoveActiveGameplayEffect(p1);
            SetBase(asc, health, 100f);

            UnityEngine.Object.DestroyImmediate(clear);
            UnityEngine.Object.DestroyImmediate(refresh);
            UnityEngine.Object.DestroyImmediate(single);
            UnityEngine.Object.DestroyImmediate(noStacking);
            UnityEngine.Object.DestroyImmediate(periodic);
        }

        // 기대값은 UE 5.8 코드대로(유저 확정) — 새로 만들 때도 overflow 처리(GameplayEffect.cpp:4360), 합칠 때는 상한에 찼거나 넘칠 때(:4239-4245), 처리 함수 :3701
        private static void RunStackOverflowChecks(AbilitySystemComponent asc, GameplayTag grantedTag, AssetTestTags tags, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            var created = new List<GameplayEffectAsset>();

            GameplayEffectAsset burst = MakeGameplayEffect(GameplayEffectType.Instant, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 5f));
            created.Add(burst);

            GameplayEffectAsset MakeOverflowEffect(int stackLimit, bool withBurst, bool deny, bool clear)
            {
                GameplayEffectAsset ge = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                SetPrivateField(ge, "_stackLimitCount", stackLimit);
                SetPrivateField(ge, "_overflowEffects", withBurst ? new List<GameplayEffectAsset> { burst } : new List<GameplayEffectAsset>());
                SetPrivateField(ge, "_denyOverflowApplication", deny);
                SetPrivateField(ge, "_clearStackOnOverflow", clear);
                created.Add(ge);
                return ge;
            }

            void Reset(ActiveGameplayEffectHandle handle)
            {
                asc.RemoveActiveGameplayEffect(handle);
                SetBase(asc, health, 100f);
            }

            SetBase(asc, health, 100f);

            GameplayEffectAsset unlimited = MakeOverflowEffect(0, true, false, false);
            ActiveGameplayEffectHandle u1 = asc.ApplyGameplayEffectToSelf(unlimited);
            bool burstOnFirst = u1.IsValid && Approx(asc.GetAttributeBaseValue(health), 105f) && Approx(asc.GetAttributeCurrentValue(health), 115f);
            ActiveGameplayEffectHandle u2 = asc.ApplyGameplayEffectToSelf(unlimited);
            check("O-1 상한 0: 처음 걸 때 OverflowEffects 실행(Base 105), 다시 걸면 스택 2이고 overflow 아님(Base 105 그대로, 같은 핸들)", burstOnFirst && u1.Equals(u2) && asc.GetCurrentStackCount(u1) == 2 && Approx(asc.GetAttributeBaseValue(health), 105f));
            Reset(u1);

            GameplayEffectAsset limitOne = MakeOverflowEffect(1, true, false, false);
            ActiveGameplayEffectHandle l1 = asc.ApplyGameplayEffectToSelf(limitOne);
            AdvanceTime(container, 1f);
            ActiveGameplayEffectHandle l2 = asc.ApplyGameplayEffectToSelf(limitOne);
            bool refreshed = asc.GetActiveGameplayEffect(l1) != null && Approx(asc.GetActiveGameplayEffect(l1).GetTimeRemaining(container.GetWorldTime()), 4f);
            check("O-2 상한 1: 처음·다시 걸 때 모두 OverflowEffects 실행(Base 110), 거부 없음이라 시간 갱신, 스택은 1 그대로", l1.Equals(l2) && Approx(asc.GetAttributeBaseValue(health), 110f) && refreshed && asc.GetCurrentStackCount(l1) == 1);
            Reset(l1);

            GameplayEffectAsset limitTwo = MakeOverflowEffect(2, true, false, false);
            ActiveGameplayEffectHandle t1 = asc.ApplyGameplayEffectToSelf(limitTwo);
            asc.ApplyGameplayEffectToSelf(limitTwo);
            bool notOverflowAtTwo = asc.GetCurrentStackCount(t1) == 2 && Approx(asc.GetAttributeBaseValue(health), 105f);
            asc.ApplyGameplayEffectToSelf(limitTwo);
            check("O-3 상한 2: 두 번째는 스택 2로 넘치지 않고(Base 105), 세 번째는 상한에 차 있어 overflow(Base 110) — 스택 2 그대로", notOverflowAtTwo && Approx(asc.GetAttributeBaseValue(health), 110f) && asc.GetCurrentStackCount(t1) == 2);
            Reset(t1);

            ActiveGameplayEffectHandle w1 = asc.ApplyGameplayEffectToSelf(limitTwo);
            GameplayEffectSpec tripleSpec = asc.MakeOutgoingSpec(limitTwo, default, 1f);
            tripleSpec.SetStackCount(3);
            asc.ApplyGameplayEffectSpecToSelf(tripleSpec);
            check("O-3b 상한 2, 스택 1에 스택 3짜리를 걸면 넘쳐 overflow(Base 110) 뒤 상한까지만 — 스택 2, Current 130", Approx(asc.GetAttributeBaseValue(health), 110f) && asc.GetCurrentStackCount(w1) == 2 && Approx(asc.GetAttributeCurrentValue(health), 130f));
            Reset(w1);

            ActiveGameplayEffectHandle w2 = asc.ApplyGameplayEffectSpecToSelf(tripleSpec);
            check("O-3c 상한 2, 스택 3짜리로 새로 걸면 상한까지만 — 스택 2, Current 125(Base 105)", asc.GetCurrentStackCount(w2) == 2 && Approx(asc.GetAttributeBaseValue(health), 105f) && Approx(asc.GetAttributeCurrentValue(health), 125f));
            Reset(w2);

            GameplayEffectAsset deny = MakeOverflowEffect(1, false, true, false);
            ActiveGameplayEffectHandle d1 = asc.ApplyGameplayEffectToSelf(deny);
            AdvanceTime(container, 1f);
            ActiveGameplayEffectHandle d2 = asc.ApplyGameplayEffectToSelf(deny);
            ActiveGameplayEffect denied = asc.GetActiveGameplayEffect(d1);
            bool notRefreshed = denied != null && Approx(denied.GetTimeRemaining(container.GetWorldTime()), 3f);
            check("O-4 상한 1 + Deny: 처음은 걸리고, 다시 걸면 거부(Invalid) — 시간 갱신 없음(남은 3초)", d1.IsValid && !d2.IsValid && notRefreshed && CountActive(asc, deny) == 1);
            Reset(d1);

            GameplayEffectAsset denyClear = MakeOverflowEffect(1, true, true, true);
            ActiveGameplayEffectHandle c1 = asc.ApplyGameplayEffectToSelf(denyClear);
            check("O-5 상한 1 + Deny + Clear: 처음 걸자마자 지워지고 거부 — OverflowEffects만 실행(Base·Current 105, 태그 0)", !c1.IsValid && CountActive(asc, denyClear) == 0 && IsBaseAndCurrent(asc, health, 105f) && asc.GetTagCount(grantedTag) == 0);
            SetBase(asc, health, 100f);

            GameplayEffectAsset denyUnlimited = MakeOverflowEffect(0, false, true, false);
            ActiveGameplayEffectHandle z1 = asc.ApplyGameplayEffectToSelf(denyUnlimited);
            ActiveGameplayEffect leftover = null;
            foreach (ActiveGameplayEffect active in asc.GetActiveGameplayEffects())
            {
                if (active.Spec.Definition == denyUnlimited)
                {
                    leftover = active;
                }
            }

            bool leftInhibited = leftover != null && leftover.IsInhibited && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0;
            check("O-6 상한 0 + Deny: 처음 걸 때 거부(Invalid)되지만 GE는 효과 없이 꺼진 채 남음", !z1.IsValid && leftInhibited);
            if (leftover != null)
            {
                asc.RemoveActiveGameplayEffect(leftover.Handle);
            }

            check("O-6b 남은 GE를 지워도 효과를 건 적이 없어 그대로(Current 100, 태그 0)", Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0);

            GameplayEffectAsset original = MakeGameplayEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { MakeAssetTagsComponent(tags.Parent) }, MakeModifier(health, 1f));
            original.OnGameplayEffectChanged();
            GameplayEffectAsset linkedDef = MakeGameplayEffect(GameplayEffectType.Instant, new GameplayEffectComponent[] { MakeAssetTagsComponent(tags.Other) }, MakeModifier(health, 1f));
            linkedDef.OnGameplayEffectChanged();
            created.Add(original);
            created.Add(linkedDef);
            GameplayEffectSpec originalSpec = asc.MakeOutgoingSpec(original, default, 3f);
            originalSpec.SetSetByCallerMagnitude(tags.Child, 7f);
            var linkedSpec = new GameplayEffectSpec(linkedDef, originalSpec);
            bool carried = Approx(linkedSpec.Level, 3f) && Approx(linkedSpec.GetSetByCallerMagnitude(tags.Child, false), 7f) && linkedSpec.Context.GetInstigator() == asc;
            check("O-7 이어 거는 Spec: 레벨·SetByCaller·시전자 그대로, Spec 태그는 원래 GE의 Asset Tags 빼고 새 GE 것만({Other})", carried && IsExactly(linkedSpec.CapturedSourceTags.GetSpecTags(), tags.Other));

            SetBase(asc, health, 100f);
            foreach (GameplayEffectAsset ge in created)
            {
                UnityEngine.Object.DestroyImmediate(ge);
            }
        }

        // ── K. 스택 수 — 더하기·빼기·알림·magnitude 쌓기 ──
        private static void RunStackCountChecks(AbilitySystemComponent asc, GameplayTag grantedTag, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            SetBase(asc, health, 100f);

            GameplayEffectAsset stacking = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            var query = new GameplayEffectQuery { EffectDefinition = stacking };

            ActiveGameplayEffectHandle h1 = asc.ApplyGameplayEffectToSelf(stacking);

            var stackEvents = new List<(int New, int Old)>();
            ActiveGameplayEffectEvents eventSet = asc.GetActiveEffectEventSet(h1);
            eventSet.OnStackChanged += (handle, newCount, oldCount) => stackEvents.Add((newCount, oldCount));

            int newOrRemovedEvents = 0;
            var anyChangeCounts = new List<int>();
            OnGameplayEffectTagCountChanged onNewOrRemoved = (tag, count) => newOrRemovedEvents++;
            OnGameplayEffectTagCountChanged onAnyChange = (tag, count) => anyChangeCounts.Add(count);
            asc.RegisterGameplayTagEvent(grantedTag, onNewOrRemoved, GameplayTagEventType.NewOrRemoved);
            asc.RegisterGameplayTagEvent(grantedTag, onAnyChange, GameplayTagEventType.AnyCountChange);

            asc.ApplyGameplayEffectToSelf(stacking);
            asc.ApplyGameplayEffectToSelf(stacking);
            check("K-1 같은 GE 세 번 → 스택 3, modifier 3배(Current 130), 켜진 GE 스택 합 3", asc.GetCurrentStackCount(h1) == 3 && Approx(asc.GetAttributeCurrentValue(health), 130f) && asc.GetAggregatedStackCount(query) == 3);
            check("K-2 부여 태그 개수는 GE 하나라 1 — 생김·없어짐 이벤트 0, 개수 변화 이벤트는 스택이 바뀔 때마다 개수 1로", asc.GetTagCount(grantedTag) == 1 && newOrRemovedEvents == 0 && anyChangeCounts.Count == 2 && anyChangeCounts.TrueForAll(count => count == 1));
            check("K-3 OnStackChanged(새, 이전) — (2, 1), (3, 2)", stackEvents.Count == 2 && stackEvents[0] == (2, 1) && stackEvents[1] == (3, 2));

            bool removedOne = asc.RemoveActiveGameplayEffect(h1, 1);
            check("K-4 스택 하나만 빼기 → true, 스택 2, Current 120, OnStackChanged(2, 3)", removedOne && asc.GetCurrentStackCount(h1) == 2 && Approx(asc.GetAttributeCurrentValue(health), 120f) && stackEvents.Count == 3 && stackEvents[2] == (2, 3));
            int removedCount = asc.RemoveActiveEffects(query, 1);
            check("K-5 질의로 스택 하나씩 빼기 → GE 1개, 스택 1, Current 110", removedCount == 1 && asc.GetCurrentStackCount(h1) == 1 && Approx(asc.GetAttributeCurrentValue(health), 110f));
            asc.RemoveActiveGameplayEffect(h1, 5);
            check("K-6 남은 스택보다 많이 빼면 제거 — Current 100, 태그 0(없어짐 이벤트 1)", asc.GetActiveGameplayEffect(h1) == null && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0 && newOrRemovedEvents == 1);
            asc.UnregisterGameplayTagEvent(onNewOrRemoved, grantedTag, GameplayTagEventType.NewOrRemoved);
            asc.UnregisterGameplayTagEvent(onAnyChange, grantedTag, GameplayTagEventType.AnyCountChange);

            GameplayEffectSpec tripleSpec = asc.MakeOutgoingSpec(stacking, default, 1f);
            tripleSpec.SetStackCount(3);
            ActiveGameplayEffectHandle h2 = asc.ApplyGameplayEffectSpecToSelf(tripleSpec);
            bool createdWithThree = asc.GetCurrentStackCount(h2) == 3 && Approx(asc.GetAttributeCurrentValue(health), 130f);
            asc.ApplyGameplayEffectSpecToSelf(tripleSpec);
            check("K-7 스택 수 3인 Spec으로 새로 걸면 스택 3(Current 130), 한 번 더 걸면 6(Current 160)", createdWithThree && asc.GetCurrentStackCount(h2) == 6 && Approx(asc.GetAttributeCurrentValue(health), 160f));
            asc.RemoveActiveGameplayEffect(h2);

            GameplayEffectAsset instant = MakeGameplayEffect(GameplayEffectType.Instant, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 5f));
            GameplayEffectSpec instantSpec = asc.MakeOutgoingSpec(instant, default, 1f);
            instantSpec.SetStackCount(3);
            asc.ApplyGameplayEffectSpecToSelf(instantSpec);
            check("K-8 Instant도 Spec 스택 수만큼 쌓아 실행(+5 × 3, Base 115)", Approx(asc.GetAttributeBaseValue(health), 115f));
            SetBase(asc, health, 100f);

            bool stackedByOperation = Approx(GameplayEffectUtilities.ComputeStackedModifierMagnitude(10f, 3, GameplayModifierOperation.AddBase), 30f)
                && Approx(GameplayEffectUtilities.ComputeStackedModifierMagnitude(1.5f, 2, GameplayModifierOperation.MultiplyAdditive), 2f)
                && Approx(GameplayEffectUtilities.ComputeStackedModifierMagnitude(1.5f, 2, GameplayModifierOperation.DivideAdditive), 2f)
                && Approx(GameplayEffectUtilities.ComputeStackedModifierMagnitude(1.5f, 2, GameplayModifierOperation.MultiplyCompound), 2.25f)
                && Approx(GameplayEffectUtilities.ComputeStackedModifierMagnitude(5f, 3, GameplayModifierOperation.Override), 5f)
                && Approx(GameplayEffectUtilities.ComputeStackedModifierMagnitude(10f, 0, GameplayModifierOperation.AddBase), 0f);
            check("K-9 연산별 쌓기 — AddBase 10×3=30, MultiplyAdditive·DivideAdditive 1.5 두 스택=2, MultiplyCompound 1.5²=2.25, Override 그대로, 스택 0이면 0", stackedByOperation);

            UnityEngine.Object.DestroyImmediate(stacking);
            UnityEngine.Object.DestroyImmediate(instant);
        }

        // ── S 추가. 합칠 대상·Spec 교체·정의 복제와 파괴 ──
        private static void RunStackMatchingEdgeChecks(AbilitySystemComponent asc, GameplayTag grantedTag, AssetTestTags tags, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            var created = new List<GameplayEffectAsset>();
            GameObject otherGo = new GameObject("GameplayEffectComponentSelfCheck_OtherSource2");
            try
            {
                AbilitySystemComponent other = otherGo.AddComponent<AbilitySystemComponent>();
                EnsureInitialized(other);
                AddCharacterSet(other, 100f);
                SetBase(asc, health, 100f);

                GameplayEffectAsset first = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                GameplayEffectAsset second = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                created.Add(first);
                created.Add(second);
                ActiveGameplayEffectHandle f1 = asc.ApplyGameplayEffectToSelf(first);
                ActiveGameplayEffectHandle s1 = asc.ApplyGameplayEffectToSelf(second);
                check("S-12 ByTarget이어도 정의가 다르면 따로 — 각 스택 1, Current 120", !f1.Equals(s1) && asc.GetCurrentStackCount(f1) == 1 && asc.GetCurrentStackCount(s1) == 1 && Approx(asc.GetAttributeCurrentValue(health), 120f));
                asc.RemoveActiveGameplayEffect(f1);
                asc.RemoveActiveGameplayEffect(s1);

                GameplayEffectAsset bySource = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateBySource);
                created.Add(bySource);
                ActiveGameplayEffectHandle n1 = asc.ApplyGameplayEffectSpecToSelf(new GameplayEffectSpec(bySource, new GameplayEffectContextHandle(new GameplayEffectContext())));
                ActiveGameplayEffectHandle n2 = asc.ApplyGameplayEffectSpecToSelf(new GameplayEffectSpec(bySource, new GameplayEffectContextHandle(new GameplayEffectContext())));
                check("S-13 BySource에 시전자 없는 Spec은 합치지 않음(UE: SourceASC가 있어야 비교) — 활성 2", n1.IsValid && n2.IsValid && !n1.Equals(n2) && CountActive(asc, bySource) == 2);
                asc.RemoveActiveGameplayEffect(n1);
                asc.RemoveActiveGameplayEffect(n2);

                GameplayEffectAsset infinite = MakePersistentEffect(GameplayEffectType.Infinite, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 10f));
                SetPrivateField(infinite, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
                SetPrivateField(infinite, "_stackExpirationPolicy", GameplayEffectStackingExpirationPolicy.RemoveSingleStackAndRefreshDuration);
                created.Add(infinite);
                ActiveGameplayEffectHandle i1 = asc.ApplyGameplayEffectToSelf(infinite);
                AdvanceTime(container, 200f);
                ActiveGameplayEffectHandle i2 = asc.ApplyGameplayEffectToSelf(infinite);
                check("S-14 Infinite ByTarget(만료 정책 RemoveSingle): 200초가 지나도 남고 다시 걸면 같은 핸들·스택 2(Current 120)", i1.Equals(i2) && asc.GetCurrentStackCount(i1) == 2 && Approx(asc.GetAttributeCurrentValue(health), 120f));
                asc.RemoveActiveGameplayEffect(i1);

                GameplayEffectAsset instant = MakeGameplayEffect(GameplayEffectType.Instant, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 10f));
                SetPrivateField(instant, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
                SetPrivateField(instant, "_stackLimitCount", 1);
                created.Add(instant);
                ActiveGameplayEffectHandle x1 = asc.ApplyGameplayEffectToSelf(instant);
                ActiveGameplayEffectHandle x2 = asc.ApplyGameplayEffectToSelf(instant);
                check("S-15 Instant는 스택 설정(ByTarget·상한 1)이 있어도 매번 실행 — Base 120, 활성 0, 핸들 Invalid", !x1.IsValid && !x2.IsValid && Approx(asc.GetAttributeBaseValue(health), 120f) && CountActive(asc, instant) == 0);
                SetBase(asc, health, 100f);

                GameplayEffectAsset neverAtLimit = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                SetPrivateField(neverAtLimit, "_stackLimitCount", 1);
                SetPrivateField(neverAtLimit, "_stackDurationRefreshPolicy", GameplayEffectStackingDurationPolicy.NeverRefresh);
                created.Add(neverAtLimit);
                ActiveGameplayEffectHandle r1 = asc.ApplyGameplayEffectToSelf(neverAtLimit);
                AdvanceTime(container, 1f);
                ActiveGameplayEffectHandle r2 = asc.ApplyGameplayEffectToSelf(neverAtLimit);
                ActiveGameplayEffect notRefreshed = asc.GetActiveGameplayEffect(r1);
                check("S-16 NeverRefresh + 상한 1: 상한에서 다시 걸려도 남은 시간 그대로(3초), 스택 1", r1.Equals(r2) && notRefreshed != null && Approx(notRefreshed.GetTimeRemaining(container.GetWorldTime()), 3f) && asc.GetCurrentStackCount(r1) == 1);
                asc.RemoveActiveGameplayEffect(r1);

                GameplayEffectAsset byCaller = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                SetPrivateField(byCaller, "_modifiers", new List<GameplayModifier> { MakeSetByCallerModifier(health, tags.Child) });
                created.Add(byCaller);
                GameplayEffectSpec tenSpec = asc.MakeOutgoingSpec(byCaller, default, 1f);
                tenSpec.SetSetByCallerMagnitude(tags.Child, 10f);
                ActiveGameplayEffectHandle b1 = asc.ApplyGameplayEffectSpecToSelf(tenSpec);
                bool firstIsTen = Approx(asc.GetAttributeCurrentValue(health), 110f);
                GameplayEffectSpec twentySpec = other.MakeOutgoingSpec(byCaller, default, 1f);
                twentySpec.SetSetByCallerMagnitude(tags.Child, 20f);
                ActiveGameplayEffectHandle b2 = other.ApplyGameplayEffectSpecToTarget(twentySpec, asc);
                ActiveGameplayEffect replaced = asc.GetActiveGameplayEffect(b1);
                check("S-18 합칠 때 Spec을 새 적용 것으로 바꿈(UE ExistingStackableGE->Spec = Spec) — SetByCaller 20 × 스택 2 = Current 140", firstIsTen && b1.Equals(b2) && asc.GetCurrentStackCount(b1) == 2 && Approx(asc.GetAttributeCurrentValue(health), 140f));
                check("S-19 합친 GE의 시전자도 새 적용 것(other)", replaced != null && replaced.Spec.Context.GetInstigator() == other);
                check("S-20 호출측 Spec은 그대로 — 스택 1(합친 스택 수는 복사본에 씀)", tenSpec.StackCount == 1 && twentySpec.StackCount == 1);
                asc.RemoveActiveGameplayEffect(b1);

                GameplayEffectAsset original = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                GameplayEffectAsset copy = UnityEngine.Object.Instantiate(original);
                created.Add(original);
                created.Add(copy);
                ActiveGameplayEffectHandle o1 = asc.ApplyGameplayEffectToSelf(original);
                ActiveGameplayEffectHandle c1 = asc.ApplyGameplayEffectToSelf(copy);
                check("S-21 정의를 복제(Instantiate)한 GE는 원본과 합치지 않음 — 각 활성 1·스택 1", !o1.Equals(c1) && CountActive(asc, original) == 1 && CountActive(asc, copy) == 1 && asc.GetCurrentStackCount(o1) == 1);
                asc.RemoveActiveGameplayEffect(o1);
                asc.RemoveActiveGameplayEffect(c1);

                GameplayEffectAsset doomed = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                ActiveGameplayEffectHandle d1 = asc.ApplyGameplayEffectToSelf(doomed);
                asc.ApplyGameplayEffectToSelf(doomed);
                UnityEngine.Object.DestroyImmediate(doomed);
                bool survivedDestroy = asc.GetCurrentStackCount(d1) == 2 && Approx(asc.GetAttributeCurrentValue(health), 120f);
                AdvanceTime(container, 4.1f);
                check("S-22 스택 중 정의(ScriptableObject)가 파괴돼도 예외 없이 그대로(스택 2·Current 120), 만료되면 modifier·태그 거둠", survivedDestroy && asc.GetActiveGameplayEffect(d1) == null && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(otherGo);
                foreach (GameplayEffectAsset ge in created)
                {
                    UnityEngine.Object.DestroyImmediate(ge);
                }

                SetBase(asc, health, 100f);
            }
        }

        // ── SP. 주기 정책 × 스택 ──
        private static void RunStackPeriodPolicyChecks(AbilitySystemComponent asc, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            SetBase(asc, health, 100f);

            GameplayEffectAsset neverReset = MakePeriodicEffect(GameplayEffectType.Infinite, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 10f));
            SetPrivateField(neverReset, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(neverReset, "_stackPeriodResetPolicy", GameplayEffectStackingPeriodPolicy.NeverReset);
            ActiveGameplayEffectHandle n1 = asc.ApplyGameplayEffectToSelf(neverReset);
            AdvanceTime(container, 0.5f);
            asc.ApplyGameplayEffectToSelf(neverReset);
            check("SP-1 NeverReset: 다시 걸 때 적용 시 실행을 하지 않음(Base 110), 스택 2", Approx(asc.GetAttributeBaseValue(health), 110f) && asc.GetCurrentStackCount(n1) == 2);
            AdvanceTime(container, 0.6f);
            check("SP-2 NeverReset: 처음 시계대로 1초에 스택 2로 실행(Base 130)", Approx(asc.GetAttributeBaseValue(health), 130f));
            asc.RemoveActiveGameplayEffect(n1);
            SetBase(asc, health, 100f);

            GameplayEffectAsset resetNoExec = MakePeriodicEffect(GameplayEffectType.Infinite, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 10f));
            SetPrivateField(resetNoExec, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(resetNoExec, "_executePeriodicEffectOnApplication", false);
            ActiveGameplayEffectHandle r1 = asc.ApplyGameplayEffectToSelf(resetNoExec);
            AdvanceTime(container, 0.5f);
            asc.ApplyGameplayEffectToSelf(resetNoExec);
            bool noExecOnReapply = Approx(asc.GetAttributeBaseValue(health), 100f) && asc.GetCurrentStackCount(r1) == 2;
            AdvanceTime(container, 0.6f);
            bool oldClockDropped = Approx(asc.GetAttributeBaseValue(health), 100f);
            AdvanceTime(container, 0.5f);
            check("SP-3 Reset + 적용 시 실행 끔: 다시 걸 때 실행 없음, 원래 1초 실행 사라짐, 다시 건 때부터 1초에 스택 2로(Base 120)", noExecOnReapply && oldClockDropped && Approx(asc.GetAttributeBaseValue(health), 120f));
            asc.RemoveActiveGameplayEffect(r1);
            SetBase(asc, health, 100f);

            GameplayEffectAsset limitedReset = MakePeriodicEffect(GameplayEffectType.Infinite, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 10f));
            SetPrivateField(limitedReset, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(limitedReset, "_stackLimitCount", 1);
            ActiveGameplayEffectHandle l1 = asc.ApplyGameplayEffectToSelf(limitedReset);
            AdvanceTime(container, 0.5f);
            asc.ApplyGameplayEffectToSelf(limitedReset);
            bool reExecuted = Approx(asc.GetAttributeBaseValue(health), 120f) && asc.GetCurrentStackCount(l1) == 1;
            AdvanceTime(container, 0.6f);
            check("SP-4 상한 1에서 다시 걸려도(거부 없음) 주기 리셋·적용 시 실행(Base 120, 스택 1), 원래 1초 실행 없음", reExecuted && Approx(asc.GetAttributeBaseValue(health), 120f));
            asc.RemoveActiveGameplayEffect(l1);
            SetBase(asc, health, 100f);

            UnityEngine.Object.DestroyImmediate(neverReset);
            UnityEngine.Object.DestroyImmediate(resetNoExec);
            UnityEngine.Object.DestroyImmediate(limitedReset);
        }

        // ── TM. Tick 도중 콜백이 같은 ASC의 활성 GE 목록을 바꿀 때 ──
        // 먼저 건 GE의 주기 실행 콜백에서 목록을 바꾸고, 나중에 건 GE가 같은 Tick에 처리되는지 본다. 처리 순서를 고정하려고 케이스마다 새 ASC를 쓴다.
        private static void RunTickModificationChecks(Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            var created = new List<UnityEngine.Object>();

            AbilitySystemComponent MakeAsc()
            {
                GameObject go = new GameObject("GameplayEffectComponentSelfCheck_TickTemp");
                created.Add(go);
                AbilitySystemComponent asc = go.AddComponent<AbilitySystemComponent>();
                EnsureInitialized(asc);
                AddCharacterSet(asc, 100f);
                return asc;
            }

            GameplayEffectAsset MakePeriodic(float magnitude)
            {
                GameplayEffectAsset ge = MakePeriodicEffect(GameplayEffectType.Infinite, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, magnitude));
                SetPrivateField(ge, "_executePeriodicEffectOnApplication", false);
                created.Add(ge);
                return ge;
            }

            GameplayEffectAsset MakeTimed(float duration)
            {
                GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Duration, Array.Empty<GameplayEffectComponent>());
                SetPrivateField(ge, "_durationMagnitude", MakeScalableMagnitude(duration));
                created.Add(ge);
                return ge;
            }

            string TryAdvance(AbilitySystemComponent asc, float seconds)
            {
                try
                {
                    AdvanceTime(GetContainer(asc), seconds);
                    return "없음";
                }
                catch (Exception e)
                {
                    return e.GetType().Name;
                }
            }

            try
            {
                GameplayEffectAsset first = MakePeriodic(10f);
                GameplayEffectAsset second = MakePeriodic(1f);
                GameplayEffectAsset added = MakeTimed(100f);

                AbilitySystemComponent addAsc = MakeAsc();
                addAsc.ApplyGameplayEffectToSelf(first);
                addAsc.ApplyGameplayEffectToSelf(second);
                addAsc.OnPeriodicGameplayEffectExecuteOnSelf += (_, spec, _) =>
                {
                    if (spec.Definition == first)
                    {
                        addAsc.ApplyGameplayEffectToSelf(added);
                    }
                };
                string addException = TryAdvance(addAsc, 1.1f);
                check($"TM-1 주기 실행 이벤트에서 GE를 걸면 → 예외 없이 걸리고 뒤 GE도 같은 Tick에 실행(Base 111) (관측 예외 {addException}, Base {addAsc.GetAttributeBaseValue(health)}, 걸린 GE {CountActive(addAsc, added)})", addException == "없음" && Approx(addAsc.GetAttributeBaseValue(health), 111f) && CountActive(addAsc, added) == 1);

                AbilitySystemComponent valueAsc = MakeAsc();
                valueAsc.ApplyGameplayEffectToSelf(first);
                valueAsc.ApplyGameplayEffectToSelf(second);
                GameplayAttributeValueChangeEvent healthChange = valueAsc.GetGameplayAttributeValueChangeDelegate(health);
                healthChange.OnValueChange += _ => valueAsc.ApplyGameplayEffectToSelf(added);
                string valueException = TryAdvance(valueAsc, 1.1f);
                check($"TM-2 값 변경 이벤트에서 GE를 걸면 → 예외 없이 실행마다 걸림(Base 111, 2개) (관측 예외 {valueException}, Base {valueAsc.GetAttributeBaseValue(health)}, 걸린 GE {CountActive(valueAsc, added)})", valueException == "없음" && Approx(valueAsc.GetAttributeBaseValue(health), 111f) && CountActive(valueAsc, added) == 2);

                AbilitySystemComponent removeAsc = MakeAsc();
                removeAsc.ApplyGameplayEffectToSelf(first);
                ActiveGameplayEffectHandle removeTarget = removeAsc.ApplyGameplayEffectToSelf(second);
                removeAsc.ApplyGameplayEffectToSelf(second);
                removeAsc.OnPeriodicGameplayEffectExecuteOnSelf += (_, spec, _) =>
                {
                    if (spec.Definition == first)
                    {
                        removeAsc.RemoveActiveGameplayEffect(removeTarget);
                    }
                };
                string removeException = TryAdvance(removeAsc, 1.1f);
                check($"TM-3 아직 처리 안 한 GE를 지우면 → 예외 없이 그 GE는 실행하지 않고 그 뒤 GE는 실행(Base 111) (관측 예외 {removeException}, Base {removeAsc.GetAttributeBaseValue(health)}, 남은 GE {CountActive(removeAsc, second)})", removeException == "없음" && Approx(removeAsc.GetAttributeBaseValue(health), 111f) && CountActive(removeAsc, second) == 1);

                AbilitySystemComponent selfAsc = MakeAsc();
                selfAsc.ApplyGameplayEffectToSelf(first);
                selfAsc.ApplyGameplayEffectToSelf(second);
                selfAsc.OnPeriodicGameplayEffectExecuteOnSelf += (_, spec, handle) =>
                {
                    if (spec.Definition == first)
                    {
                        selfAsc.RemoveActiveGameplayEffect(handle);
                    }
                };
                string selfException = TryAdvance(selfAsc, 3.1f);
                check($"TM-4 주기가 3번 밀린 GE가 첫 실행에서 자기를 지우면 → 한 번만 실행하고 뒤 GE는 3번 실행(Base 113) (관측 예외 {selfException}, Base {selfAsc.GetAttributeBaseValue(health)}, 남은 GE {CountActive(selfAsc, first)})", selfException == "없음" && Approx(selfAsc.GetAttributeBaseValue(health), 113f) && CountActive(selfAsc, first) == 0);

                AbilitySystemComponent chainAsc = MakeAsc();
                chainAsc.ApplyGameplayEffectToSelf(first);
                bool secondApplied = false;
                chainAsc.OnPeriodicGameplayEffectExecuteOnSelf += (_, spec, _) =>
                {
                    if (spec.Definition == first && !secondApplied)
                    {
                        secondApplied = true;
                        chainAsc.ApplyGameplayEffectToSelf(second);
                    }
                };
                string chainException = TryAdvance(chainAsc, 1.1f);
                float chainBase = chainAsc.GetAttributeBaseValue(health);
                string chainNextException = TryAdvance(chainAsc, 1.05f);
                check($"TM-5 Tick 도중 걸린 주기 GE → 걸린 Tick엔 실행하지 않고(Base 110) 한 주기 뒤 실행(Base 121) (관측 예외 {chainException}·{chainNextException}, Base {chainBase} → {chainAsc.GetAttributeBaseValue(health)})", chainException == "없음" && chainNextException == "없음" && Approx(chainBase, 110f) && Approx(chainAsc.GetAttributeBaseValue(health), 121f));

                GameplayEffectAsset expiring = MakeTimed(1f);
                AbilitySystemComponent expireAsc = MakeAsc();
                expireAsc.ApplyGameplayEffectToSelf(first);
                expireAsc.ApplyGameplayEffectToSelf(expiring);
                expireAsc.OnPeriodicGameplayEffectExecuteOnSelf += (_, _, _) => expireAsc.ApplyGameplayEffectToSelf(added);
                string expireException = TryAdvance(expireAsc, 1.1f);
                check($"TM-6 GE를 거는 콜백과 만료가 같은 Tick → 만료된 GE는 제거되고 걸린 GE는 남음 (관측 예외 {expireException}, 만료 GE {CountActive(expireAsc, expiring)}, 걸린 GE {CountActive(expireAsc, added)})", expireException == "없음" && CountActive(expireAsc, expiring) == 0 && CountActive(expireAsc, added) == 1);

                // 같은 Tick에 만료된 둘 중 앞의 것이 지워질 때 뒤의 것을 다시 건다
                AbilitySystemComponent MakeReapplyAsc(GameplayEffectAsset reapplied, int stacks, out ActiveGameplayEffectHandle handle)
                {
                    AbilitySystemComponent asc = MakeAsc();
                    asc.ApplyGameplayEffectToSelf(expiring);
                    handle = asc.ApplyGameplayEffectToSelf(reapplied);
                    for (int i = 1; i < stacks; i++)
                    {
                        asc.ApplyGameplayEffectToSelf(reapplied);
                    }

                    asc.OnAnyGameplayEffectRemoved += removed =>
                    {
                        if (removed.Spec.Definition == expiring)
                        {
                            asc.ApplyGameplayEffectToSelf(reapplied);
                        }
                    };
                    return asc;
                }

                GameplayEffectAsset MakeStackingTimed(GameplayEffectStackingDurationPolicy durationPolicy, GameplayEffectStackingExpirationPolicy expirationPolicy)
                {
                    GameplayEffectAsset ge = MakeTimed(1f);
                    SetPrivateField(ge, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
                    SetPrivateField(ge, "_stackLimitCount", 3);
                    SetPrivateField(ge, "_stackDurationRefreshPolicy", durationPolicy);
                    SetPrivateField(ge, "_stackExpirationPolicy", expirationPolicy);
                    return ge;
                }

                GameplayEffectAsset refreshed = MakeStackingTimed(GameplayEffectStackingDurationPolicy.RefreshOnSuccessfulApplication, GameplayEffectStackingExpirationPolicy.ClearEntireStack);
                AbilitySystemComponent refreshAsc = MakeReapplyAsc(refreshed, 1, out ActiveGameplayEffectHandle refreshHandle);
                string refreshException = TryAdvance(refreshAsc, 1.1f);
                bool keptAfterRefresh = refreshAsc.GetActiveGameplayEffect(refreshHandle) != null;
                TryAdvance(refreshAsc, 0.9f);
                bool keptBeforeNewEnd = refreshAsc.GetActiveGameplayEffect(refreshHandle) != null;
                TryAdvance(refreshAsc, 0.2f);
                bool keptAfterNewEnd = refreshAsc.GetActiveGameplayEffect(refreshHandle) != null;
                check($"TM-7 같은 Tick의 앞 만료 콜백이 지속 시간을 갱신한 GE → 남아 있다가 갱신된 시각(2.1초)에 만료 (관측 예외 {refreshException}, 1.1초 {keptAfterRefresh}, 2.0초 {keptBeforeNewEnd}, 2.2초 {keptAfterNewEnd})", refreshException == "없음" && keptAfterRefresh && keptBeforeNewEnd && !keptAfterNewEnd);

                GameplayEffectAsset neverRefreshed = MakeStackingTimed(GameplayEffectStackingDurationPolicy.NeverRefresh, GameplayEffectStackingExpirationPolicy.ClearEntireStack);
                AbilitySystemComponent neverAsc = MakeReapplyAsc(neverRefreshed, 1, out ActiveGameplayEffectHandle neverHandle);
                string neverException = TryAdvance(neverAsc, 1.1f);
                check($"TM-8 NeverRefresh라 다시 걸어도 시간이 갱신되지 않은 GE → 그대로 만료 (관측 예외 {neverException}, 남은 GE {CountActive(neverAsc, neverRefreshed)})", neverException == "없음" && neverAsc.GetActiveGameplayEffect(neverHandle) == null && CountActive(neverAsc, neverRefreshed) == 0);

                GameplayEffectAsset singleStack = MakeStackingTimed(GameplayEffectStackingDurationPolicy.RefreshOnSuccessfulApplication, GameplayEffectStackingExpirationPolicy.RemoveSingleStackAndRefreshDuration);
                AbilitySystemComponent singleAsc = MakeReapplyAsc(singleStack, 2, out ActiveGameplayEffectHandle singleHandle);
                string singleException = TryAdvance(singleAsc, 1.1f);
                check($"TM-9 스택 하나씩 만료되는 GE(스택 2)를 갱신하며 다시 걸면 → 스택을 빼지 않고 3 (관측 예외 {singleException}, 스택 {singleAsc.GetCurrentStackCount(singleHandle)})", singleException == "없음" && singleAsc.GetCurrentStackCount(singleHandle) == 3);
            }
            finally
            {
                foreach (UnityEngine.Object target in created)
                {
                    UnityEngine.Object.DestroyImmediate(target);
                }
            }
        }

        // ── SF. 만료와 주기 실행이 같은 시각에 겹칠 때(UE CheckForFinalPeriodicExec — GameplayEffect.cpp:5405-5456) ──
        // 지속 3초·주기 1초·적용 시 실행 끔·스택마다 +10이라 3초에 만료와 세 번째 주기 실행이 겹친다.
        private static void RunFinalPeriodicExecutionChecks(AbilitySystemComponent asc, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            var created = new List<GameplayEffectAsset>();

            GameplayEffectAsset MakeTimedPeriodic(GameplayEffectStackingExpirationPolicy expirationPolicy)
            {
                GameplayEffectAsset ge = MakePeriodicEffect(GameplayEffectType.Duration, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 10f));
                SetPrivateField(ge, "_durationMagnitude", MakeScalableMagnitude(3f));
                SetPrivateField(ge, "_executePeriodicEffectOnApplication", false);
                SetPrivateField(ge, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
                SetPrivateField(ge, "_stackExpirationPolicy", expirationPolicy);
                created.Add(ge);
                return ge;
            }

            ActiveGameplayEffectHandle ApplyStacks(GameplayEffectAsset ge, int stacks)
            {
                SetBase(asc, health, 100f);
                ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge);
                for (int i = 1; i < stacks; i++)
                {
                    asc.ApplyGameplayEffectToSelf(ge);
                }

                return handle;
            }

            try
            {
                ActiveGameplayEffectHandle clear = ApplyStacks(MakeTimedPeriodic(GameplayEffectStackingExpirationPolicy.ClearEntireStack), 2);
                AdvanceTime(container, 2.5f);
                bool clearBefore = Approx(asc.GetAttributeBaseValue(health), 140f);
                AdvanceTime(container, 0.51f);
                check($"SF-1 ClearEntireStack 스택 2: 만료 시각에 겹친 주기를 마지막으로 실행하고 제거(UE :5414·:5436) — 2.5초 Base 140, 3.01초 Base 160·GE 없음 (관측 {asc.GetAttributeBaseValue(health)})", clearBefore && Approx(asc.GetAttributeBaseValue(health), 160f) && asc.GetActiveGameplayEffect(clear) == null);

                ActiveGameplayEffectHandle singleOne = ApplyStacks(MakeTimedPeriodic(GameplayEffectStackingExpirationPolicy.RemoveSingleStackAndRefreshDuration), 1);
                AdvanceTime(container, 3.01f);
                check($"SF-2 RemoveSingle 스택 1: 마지막 스택이면 마지막 주기 실행 후 제거(UE :5419 스택 1일 때만) — Base 130·GE 없음 (관측 {asc.GetAttributeBaseValue(health)})", Approx(asc.GetAttributeBaseValue(health), 130f) && asc.GetActiveGameplayEffect(singleOne) == null);

                ActiveGameplayEffectHandle singleTwo = ApplyStacks(MakeTimedPeriodic(GameplayEffectStackingExpirationPolicy.RemoveSingleStackAndRefreshDuration), 2);
                AdvanceTime(container, 3.01f);
                float singleTwoBase = asc.GetAttributeBaseValue(health);
                bool singleTwoKept = asc.GetActiveGameplayEffect(singleTwo) != null && asc.GetCurrentStackCount(singleTwo) == 1;
                AdvanceTime(container, 1f);
                // 3초 실행이 스택 빼기 전(×2, Base 160)인지 뒤(×1, Base 150)인지는 UE에서 두 타이머 순서가 정해지지 않아 관측만 남긴다.
                Debug.Log($"[GEComponent 관측] SF-3 RemoveSingle 스택 2의 3초 실행: Base {singleTwoBase} (160 = 스택 빼기 전 ×2, 150 = 뺀 뒤 ×1)");
                check($"SF-3 RemoveSingle 스택 2: 스택 1로 남고 주기 시계는 그대로 — 4.01초에 스택 1로 실행(+10) (관측 3.01초 {singleTwoBase} → 4.01초 {asc.GetAttributeBaseValue(health)})", singleTwoKept && Approx(asc.GetAttributeBaseValue(health), singleTwoBase + 10f));
                asc.RemoveActiveGameplayEffect(singleTwo);

                ActiveGameplayEffectHandle refresh = ApplyStacks(MakeTimedPeriodic(GameplayEffectStackingExpirationPolicy.RefreshDuration), 2);
                AdvanceTime(container, 3.01f);
                check($"SF-4 RefreshDuration 스택 2: 지우지 않으니 3초 주기는 평소대로 ×2 실행, 스택 2로 남음 — Base 160 (관측 {asc.GetAttributeBaseValue(health)})", Approx(asc.GetAttributeBaseValue(health), 160f) && asc.GetActiveGameplayEffect(refresh) != null && asc.GetCurrentStackCount(refresh) == 2);
                asc.RemoveActiveGameplayEffect(refresh);

                ActiveGameplayEffectHandle inhibited = ApplyStacks(MakeTimedPeriodic(GameplayEffectStackingExpirationPolicy.ClearEntireStack), 1);
                AdvanceTime(container, 2.5f);
                asc.SetActiveGameplayEffectInhibit(inhibited, true);
                AdvanceTime(container, 0.51f);
                check($"SF-5 꺼진(inhibit) GE는 만료 시각에 겹친 주기를 실행하지 않고 제거(UE :5440 !bIsInhibited) — Base 120·GE 없음 (관측 {asc.GetAttributeBaseValue(health)})", Approx(asc.GetAttributeBaseValue(health), 120f) && asc.GetActiveGameplayEffect(inhibited) == null);

                ActiveGameplayEffectHandle exact = ApplyStacks(MakeTimedPeriodic(GameplayEffectStackingExpirationPolicy.ClearEntireStack), 1);
                AdvanceTime(container, 2.5f);
                ActiveGameplayEffect exactActive = asc.GetActiveGameplayEffect(exact);
                SetTime(container, exactActive.GetEndTime());
                check($"SF-6 시각이 만료 시각과 정확히 같으면 만료·마지막 주기 실행(UE :5407 IsNearlyZero) — Base 130·GE 없음 (관측 Base {asc.GetAttributeBaseValue(health)}, GE {(asc.GetActiveGameplayEffect(exact) != null ? "남음" : "없음")})", Approx(asc.GetAttributeBaseValue(health), 130f) && asc.GetActiveGameplayEffect(exact) == null);
                asc.RemoveActiveGameplayEffect(exact);

                ActiveGameplayEffectHandle lag = ApplyStacks(MakeTimedPeriodic(GameplayEffectStackingExpirationPolicy.ClearEntireStack), 1);
                AdvanceTime(container, 2.5f);
                AdvanceTime(container, 2f);
                // 한 프레임에 만료(3초)와 주기 두 번(3·4초)을 넘김 — UE는 주기 타이머가 먼저 돌면 밀린 2번 실행(TimerManager.cpp:1235, Base 140), 만료가 먼저면 마지막 1번(Base 130). 순서가 정해지지 않아 관측만 남긴다.
                Debug.Log($"[GEComponent 관측] SF-7 한 프레임에 만료와 주기 2번을 넘김(2.5 → 4.5초): Base {asc.GetAttributeBaseValue(health)} (140 = 만료 뒤 4초 주기까지 실행, 130 = 3초까지만)");
                check("SF-7 한 프레임에 만료를 넘겨도 GE는 제거", asc.GetActiveGameplayEffect(lag) == null);
            }
            finally
            {
                foreach (GameplayEffectAsset ge in created)
                {
                    UnityEngine.Object.DestroyImmediate(ge);
                }

                SetBase(asc, health, 100f);
            }
        }

        // ── O 추가. 상한·Deny·Clear 조합, overflow 중 재진입 ──
        private static void RunStackOverflowEdgeChecks(AbilitySystemComponent asc, GameplayTag grantedTag, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            var created = new List<GameplayEffectAsset>();

            GameplayEffectAsset burst = MakeGameplayEffect(GameplayEffectType.Instant, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 5f));
            created.Add(burst);

            GameplayEffectAsset MakeOverflowEffect(int stackLimit, bool withBurst, bool deny, bool clear)
            {
                GameplayEffectAsset ge = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                SetPrivateField(ge, "_stackLimitCount", stackLimit);
                SetPrivateField(ge, "_overflowEffects", withBurst ? new List<GameplayEffectAsset> { burst } : new List<GameplayEffectAsset>());
                SetPrivateField(ge, "_denyOverflowApplication", deny);
                SetPrivateField(ge, "_clearStackOnOverflow", clear);
                created.Add(ge);
                return ge;
            }

            ActiveGameplayEffect FindActive(GameplayEffectAsset definition)
            {
                foreach (ActiveGameplayEffect active in asc.GetActiveGameplayEffects())
                {
                    if (active.Spec.Definition == definition)
                    {
                        return active;
                    }
                }

                return null;
            }

            void Reset(ActiveGameplayEffectHandle handle)
            {
                asc.RemoveActiveGameplayEffect(handle);
                SetBase(asc, health, 100f);
            }

            SetBase(asc, health, 100f);

            GameplayEffectAsset denyClearUnlimited = MakeOverflowEffect(0, true, true, true);
            GameplayEffectAsset denyClearTwo = MakeOverflowEffect(2, true, true, true);
            ActiveGameplayEffectHandle dc0 = asc.ApplyGameplayEffectToSelf(denyClearUnlimited);
            ActiveGameplayEffectHandle dc2 = asc.ApplyGameplayEffectToSelf(denyClearTwo);
            check("O-5b Deny + Clear는 상한 0·2에서도 처음부터 거부 — 둘 다 Invalid, 활성 0, OverflowEffects만 두 번(Base 110, 태그 0)", !dc0.IsValid && !dc2.IsValid && CountActive(asc, denyClearUnlimited) == 0 && CountActive(asc, denyClearTwo) == 0 && IsBaseAndCurrent(asc, health, 110f) && asc.GetTagCount(grantedTag) == 0);
            SetBase(asc, health, 100f);

            GameplayEffectAsset denyUnlimited = MakeOverflowEffect(0, false, true, false);
            asc.ApplyGameplayEffectToSelf(denyUnlimited);
            ActiveGameplayEffectHandle again = asc.ApplyGameplayEffectToSelf(denyUnlimited);
            ActiveGameplayEffect leftover = FindActive(denyUnlimited);
            check("O-6c 상한 0 + Deny로 꺼진 채 남은 GE에 다시 걸면 거기 합쳐짐 — 유효 핸들, 스택 2, 계속 꺼짐(Current 100, 태그 0)", again.IsValid && leftover != null && leftover.Handle.Equals(again) && leftover.Spec.StackCount == 2 && leftover.IsInhibited && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0 && CountActive(asc, denyUnlimited) == 1);
            if (leftover != null)
            {
                asc.RemoveActiveGameplayEffect(leftover.Handle);
            }

            GameplayEffectAsset denyTwo = MakeOverflowEffect(2, true, true, false);
            ActiveGameplayEffectHandle t1 = asc.ApplyGameplayEffectToSelf(denyTwo);
            AdvanceTime(container, 1f);
            GameplayEffectSpec tripleSpec = asc.MakeOutgoingSpec(denyTwo, default, 1f);
            tripleSpec.SetStackCount(3);
            ActiveGameplayEffectHandle t2 = asc.ApplyGameplayEffectSpecToSelf(tripleSpec);
            ActiveGameplayEffect filled = asc.GetActiveGameplayEffect(t1);
            bool refreshedToLimit = filled != null && Approx(filled.GetTimeRemaining(container.GetWorldTime()), 4f);
            check("O-8 상한 2 + Deny, 스택 1에 스택 3짜리: 상한 전이라 거부 대신 상한까지 채움(UE bRefreshToLimit) — 같은 핸들, 스택 2, 시간 갱신, OverflowEffects 실행(Base 110, Current 130)", t1.Equals(t2) && asc.GetCurrentStackCount(t1) == 2 && refreshedToLimit && Approx(asc.GetAttributeBaseValue(health), 110f) && Approx(asc.GetAttributeCurrentValue(health), 130f));
            AdvanceTime(container, 1f);
            ActiveGameplayEffectHandle t3 = asc.ApplyGameplayEffectToSelf(denyTwo);
            bool notRefreshedAtLimit = filled != null && Approx(filled.GetTimeRemaining(container.GetWorldTime()), 3f);
            check("O-9 이어서 상한(스택 2)에서 다시 걸면 거부 — Invalid, 스택 2, 시간 갱신 없음(남은 3초), OverflowEffects 실행(Base 115)", !t3.IsValid && asc.GetCurrentStackCount(t1) == 2 && notRefreshedAtLimit && Approx(asc.GetAttributeBaseValue(health), 115f));
            Reset(t1);

            GameplayEffectAsset denyThree = MakeOverflowEffect(3, true, true, false);
            ActiveGameplayEffectHandle h1 = asc.ApplyGameplayEffectToSelf(denyThree);
            ActiveGameplayEffectHandle h2 = asc.ApplyGameplayEffectToSelf(denyThree);
            check("O-10 상한 3 + Deny, 넘치지 않는 적용은 그대로 합침 — 스택 2, OverflowEffects는 처음 한 번뿐(Base 105, Current 125)", h1.Equals(h2) && asc.GetCurrentStackCount(h1) == 2 && Approx(asc.GetAttributeBaseValue(health), 105f) && Approx(asc.GetAttributeCurrentValue(health), 125f));
            Reset(h1);

            GameplayEffectAsset selfPurged = MakeOverflowEffect(1, false, false, false);
            var purgeSelf = new RemoveOtherGameplayEffectComponent();
            SetPrivateField(purgeSelf, "_removeGameplayEffectQueries", new List<GameplayEffectQuery> { new GameplayEffectQuery { EffectDefinition = selfPurged } });
            GameplayEffectAsset purge = MakeGameplayEffect(GameplayEffectType.Instant, new GameplayEffectComponent[] { purgeSelf }, MakeModifier(health, 0f));
            purge.OnGameplayEffectChanged();
            created.Add(purge);
            SetPrivateField(selfPurged, "_overflowEffects", new List<GameplayEffectAsset> { purge });
            int appliedNotifications = 0;
            Action<AbilitySystemComponent, GameplayEffectSpec, ActiveGameplayEffectHandle> countApplied = (source, spec, handle) => appliedNotifications++;
            asc.OnGameplayEffectAppliedToSelf += countApplied;
            int errorLogs = 0;
            Application.LogCallback countErrors = (message, stackTrace, type) =>
            {
                if (type == LogType.Error || type == LogType.Exception)
                {
                    errorLogs++;
                }
            };
            Application.logMessageReceived += countErrors;
            ActiveGameplayEffectHandle p1 = asc.ApplyGameplayEffectToSelf(selfPurged);
            Application.logMessageReceived -= countErrors;
            asc.OnGameplayEffectAppliedToSelf -= countApplied;
            check("O-11a 처음 적용 때 OverflowEffects가 그 GE를 지우면 Invalid — 에러 로그 0, 지워진 GE의 적용 알림 없음(Purge 것 1번만), 활성 0, Current 100, 태그 0 (D39, UE와 다름)", !p1.IsValid && errorLogs == 0 && appliedNotifications == 1 && CountActive(asc, selfPurged) == 0 && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0);
            ActiveGameplayEffect orphan = FindActive(selfPurged);
            if (orphan != null)
            {
                asc.RemoveActiveGameplayEffect(orphan.Handle);
            }

            SetBase(asc, health, 100f);

            GameplayEffectAsset purgedAtLimit = MakeOverflowEffect(1, false, false, false);
            var purgeAtLimit = new RemoveOtherGameplayEffectComponent();
            SetPrivateField(purgeAtLimit, "_removeGameplayEffectQueries", new List<GameplayEffectQuery> { new GameplayEffectQuery { EffectDefinition = purgedAtLimit } });
            GameplayEffectAsset purgeLater = MakeGameplayEffect(GameplayEffectType.Instant, new GameplayEffectComponent[] { purgeAtLimit }, MakeModifier(health, 0f));
            purgeLater.OnGameplayEffectChanged();
            created.Add(purgeLater);
            ActiveGameplayEffectHandle q1 = asc.ApplyGameplayEffectToSelf(purgedAtLimit);
            SetPrivateField(purgedAtLimit, "_overflowEffects", new List<GameplayEffectAsset> { purgeLater });
            ActiveGameplayEffectHandle q2 = asc.ApplyGameplayEffectToSelf(purgedAtLimit);
            check("O-11b 상한에서 OverflowEffects가 합칠 GE를 지우면 Invalid — 예외 없이, 활성 0, Current 100, 태그 0", q1.IsValid && !q2.IsValid && CountActive(asc, purgedAtLimit) == 0 && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0);
            SetBase(asc, health, 100f);

            RunOverflowRemovalNotificationChecks(asc, grantedTag, health, created, check);

            GameplayEffectAsset limited = MakeOverflowEffect(1, false, false, false);
            ActiveGameplayEffectHandle e1 = asc.ApplyGameplayEffectToSelf(limited);
            var stackEvents = new List<(int New, int Old)>();
            ActiveGameplayEffectEvents limitedEvents = asc.GetActiveEffectEventSet(e1);
            limitedEvents.OnStackChanged += (handle, newCount, oldCount) => stackEvents.Add((newCount, oldCount));
            int newOrRemovedEvents = 0;
            int anyChangeEvents = 0;
            OnGameplayEffectTagCountChanged onNewOrRemoved = (tag, count) => newOrRemovedEvents++;
            OnGameplayEffectTagCountChanged onAnyChange = (tag, count) => anyChangeEvents++;
            asc.RegisterGameplayTagEvent(grantedTag, onNewOrRemoved, GameplayTagEventType.NewOrRemoved);
            asc.RegisterGameplayTagEvent(grantedTag, onAnyChange, GameplayTagEventType.AnyCountChange);
            asc.ApplyGameplayEffectToSelf(limited);
            asc.UnregisterGameplayTagEvent(onNewOrRemoved, grantedTag, GameplayTagEventType.NewOrRemoved);
            asc.UnregisterGameplayTagEvent(onAnyChange, grantedTag, GameplayTagEventType.AnyCountChange);
            check("O-12 상한 1에서 다시 걸려도 OnStackChanged(1, 1) 한 번·개수 변화 이벤트 한 번, 생김·없어짐 0 (UE OnStackCountChange는 수가 같아도 알림)", stackEvents.Count == 1 && stackEvents[0] == (1, 1) && anyChangeEvents == 1 && newOrRemovedEvents == 0);
            Reset(e1);

            GameplayEffectAsset withNull = MakeOverflowEffect(1, false, false, false);
            SetPrivateField(withNull, "_overflowEffects", new List<GameplayEffectAsset> { null, burst });
            ActiveGameplayEffectHandle w1 = asc.ApplyGameplayEffectToSelf(withNull);
            asc.ApplyGameplayEffectToSelf(withNull);
            check("O-13 OverflowEffects의 빈 칸(null)은 건너뛰고 나머지만 실행 — 처음·상한 두 번(Base 110), 스택 1", Approx(asc.GetAttributeBaseValue(health), 110f) && asc.GetCurrentStackCount(w1) == 1);
            Reset(w1);

            foreach (GameplayEffectAsset ge in created)
            {
                UnityEngine.Object.DestroyImmediate(ge);
            }
        }

        // ── X 추가. 만료 × 스택 수·주기·큰 시간 점프 ──
        private static void RunStackExpirationEdgeChecks(AbilitySystemComponent asc, GameplayTag grantedTag, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            SetBase(asc, health, 100f);

            GameplayEffectAsset single = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(single, "_stackExpirationPolicy", GameplayEffectStackingExpirationPolicy.RemoveSingleStackAndRefreshDuration);
            ActiveGameplayEffectHandle s1 = asc.ApplyGameplayEffectToSelf(single);
            asc.ApplyGameplayEffectToSelf(single);
            asc.ApplyGameplayEffectToSelf(single);
            ActiveGameplayEffectEvents eventSet = asc.GetActiveEffectEventSet(s1);
            var stackEvents = new List<(int New, int Old)>();
            int removedEvents = 0;
            eventSet.OnStackChanged += (handle, newCount, oldCount) => stackEvents.Add((newCount, oldCount));
            eventSet.OnEffectRemoved += removed => removedEvents++;
            AdvanceTime(container, 4.1f);
            bool firstExpiry = asc.GetCurrentStackCount(s1) == 2 && Approx(asc.GetAttributeCurrentValue(health), 120f);
            AdvanceTime(container, 4.1f);
            bool secondExpiry = asc.GetCurrentStackCount(s1) == 1 && Approx(asc.GetAttributeCurrentValue(health), 110f);
            AdvanceTime(container, 4.1f);
            bool lastExpiry = asc.GetActiveGameplayEffect(s1) == null && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0;
            check("X-9 RemoveSingleStack 스택 3: 만료마다 하나씩(OnStackChanged (2,3)·(1,2)), 마지막엔 OnStackChanged 없이 제거 알림 1번", firstExpiry && secondExpiry && lastExpiry && stackEvents.Count == 2 && stackEvents[0] == (2, 3) && stackEvents[1] == (1, 2) && removedEvents == 1);

            GameplayEffectAsset periodic = MakePeriodicEffect(GameplayEffectType.Duration, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 10f));
            SetPrivateField(periodic, "_durationMagnitude", MakeScalableMagnitude(4.5f));
            SetPrivateField(periodic, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(periodic, "_stackExpirationPolicy", GameplayEffectStackingExpirationPolicy.RemoveSingleStackAndRefreshDuration);
            SetPrivateField(periodic, "_stackPeriodResetPolicy", GameplayEffectStackingPeriodPolicy.NeverReset);
            SetPrivateField(periodic, "_executePeriodicEffectOnApplication", false);
            ActiveGameplayEffectHandle p1 = asc.ApplyGameplayEffectToSelf(periodic);
            asc.ApplyGameplayEffectToSelf(periodic);
            AdvanceTime(container, 4.6f);
            ActiveGameplayEffect afterExpiry = asc.GetActiveGameplayEffect(p1);
            bool restarted = afterExpiry != null && Approx(afterExpiry.GetTimeRemaining(container.GetWorldTime()), 4.5f);
            check("X-10 RemoveSingleStack + 주기: 4.5초 만료 전 주기 4번은 스택 2로(Base 180), 만료로 스택 1·남은 시간 4.5", Approx(asc.GetAttributeBaseValue(health), 180f) && asc.GetCurrentStackCount(p1) == 1 && restarted);
            AdvanceTime(container, 0.5f);
            check("X-11 만료가 주기 시계를 건드리지 않아 5초 실행이 그대로 스택 1로(Base 190)", Approx(asc.GetAttributeBaseValue(health), 190f));
            asc.RemoveActiveGameplayEffect(p1);
            SetBase(asc, health, 100f);

            ActiveGameplayEffectHandle j1 = asc.ApplyGameplayEffectToSelf(single);
            asc.ApplyGameplayEffectToSelf(single);
            asc.ApplyGameplayEffectToSelf(single);
            AdvanceTime(container, 8.5f);
            ActiveGameplayEffect jumped = asc.GetActiveGameplayEffect(j1);
            bool restartedFromNow = jumped != null && Approx(jumped.GetTimeRemaining(container.GetWorldTime()), 4f);
            check("X-12 한 Tick에 만료 두 번분(8.5초)이 지나도 스택 하나만 빼고 지금부터 다시 4초(UE 타이머도 한 번 불리고 지금 시각으로 다시 시작) — 스택 2", asc.GetCurrentStackCount(j1) == 2 && restartedFromNow);
            asc.RemoveActiveGameplayEffect(j1);

            UnityEngine.Object.DestroyImmediate(single);
            UnityEngine.Object.DestroyImmediate(periodic);
        }

        // ── DU. 지속 시간 magnitude — 만들 때(Source 캡처 뒤)·적용 때(Target 캡처 뒤) 계산, 잠금 (UE 5.8 GameplayEffect.cpp:1791·1852·1866·1928·4429) ──
        private static void RunDurationMagnitudeChecks(AbilitySystemComponent asc, GameplayTag grantedTag, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            SetBase(asc, health, 100f);
            GameplayTag durationTag = OtherTag.GetTag();

            GameplayEffectAsset scalable = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.None);
            GameplayEffectSpec scalableSpec = asc.MakeOutgoingSpec(scalable);
            ActiveGameplayEffectHandle d1 = asc.ApplyGameplayEffectSpecToSelf(scalableSpec);
            check("DU-1 ScalableFloat 4초: 만들 때 Spec 지속 시간 4, 걸린 GE도 4", Approx(scalableSpec.Duration, 4f) && Approx(asc.GetActiveGameplayEffect(d1).GetDuration(), 4f));
            asc.RemoveActiveGameplayEffect(d1);

            GameplayEffectAsset byCaller = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.None);
            SetPrivateField(byCaller, "_durationMagnitude", MakeSetByCallerMagnitude(durationTag));
            int errorLogs = 0;
            Application.LogCallback countErrors = (message, stackTrace, type) =>
            {
                if (type == LogType.Error)
                {
                    errorLogs++;
                }
            };
            Application.logMessageReceived += countErrors;
            ActiveGameplayEffectHandle d3;
            try
            {
                GameplayEffectSpec callerSpec = asc.MakeOutgoingSpec(byCaller);
                float durationBeforeSet = callerSpec.Duration;
                callerSpec.SetSetByCallerMagnitude(durationTag, 3f);
                ActiveGameplayEffectHandle d2 = asc.ApplyGameplayEffectSpecToSelf(callerSpec);
                check($"DU-2 SetByCaller: 만든 뒤 값을 넣어도 적용 때 다시 계산해 3초 (만들 때 {durationBeforeSet:0.##} — 값이 없어 1)", Approx(durationBeforeSet, 1f) && Approx(asc.GetActiveGameplayEffect(d2).GetDuration(), 3f));
                asc.RemoveActiveGameplayEffect(d2);

                d3 = asc.ApplyGameplayEffectToSelf(byCaller);
            }
            finally
            {
                Application.logMessageReceived -= countErrors;
            }

            check($"DU-3 SetByCaller 값을 안 넣으면 에러 없이 1초(UE 기본값) (관측 에러 {errorLogs})", Approx(asc.GetActiveGameplayEffect(d3).GetDuration(), 1f) && errorLogs == 0);
            asc.RemoveActiveGameplayEffect(d3);

            GameplayEffectAsset byTarget = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.None);
            SetPrivateField(byTarget, "_durationMagnitude", MakeAttributeBasedMagnitude(new GameplayEffectAttributeCaptureDefinition(health, AttributeCaptureSource.Target, false), 0.04f));
            GameplayEffectSpec targetSpec = asc.MakeOutgoingSpec(byTarget);
            ActiveGameplayEffectHandle d4 = asc.ApplyGameplayEffectSpecToSelf(targetSpec);
            check($"DU-4 AttributeBased(Target Health 100 × 0.04): 만들 때는 대상이 없어 계산 못 함(0), 적용 때 4초 (만들 때 {targetSpec.Duration:0.##})", Approx(targetSpec.Duration, 0f) && Approx(asc.GetActiveGameplayEffect(d4).GetDuration(), 4f));
            asc.RemoveActiveGameplayEffect(d4);

            GameplayEffectAsset bySource = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.None);
            SetPrivateField(bySource, "_durationMagnitude", MakeAttributeBasedMagnitude(new GameplayEffectAttributeCaptureDefinition(health, AttributeCaptureSource.Source, true), 0.03f));
            GameplayEffectSpec sourceSpec = asc.MakeOutgoingSpec(bySource, asc.MakeEffectContext());
            SetBase(asc, health, 50f);
            ActiveGameplayEffectHandle d5 = asc.ApplyGameplayEffectSpecToSelf(sourceSpec);
            check($"DU-5 AttributeBased(Source Health 스냅샷 100 × 0.03): 만들 때 3초, 그 뒤 Health가 50이 돼도 3초 (만들 때 {sourceSpec.Duration:0.##})", Approx(sourceSpec.Duration, 3f) && Approx(asc.GetActiveGameplayEffect(d5).GetDuration(), 3f));
            asc.RemoveActiveGameplayEffect(d5);
            SetBase(asc, health, 100f);

            GameplayEffectSpec unlockedSpec = asc.MakeOutgoingSpec(scalable);
            unlockedSpec.SetDuration(2f, false);
            ActiveGameplayEffectHandle d6 = asc.ApplyGameplayEffectSpecToSelf(unlockedSpec);
            check("DU-6 잠그지 않고 2초로 바꾸면 적용 때 정의로 다시 계산해 4초(UE와 같음)", Approx(asc.GetActiveGameplayEffect(d6).GetDuration(), 4f));
            asc.RemoveActiveGameplayEffect(d6);

            GameplayEffectSpec lockedSpec = asc.MakeOutgoingSpec(scalable);
            lockedSpec.SetDuration(2f, true);
            lockedSpec.SetDuration(9f, false);
            ActiveGameplayEffectHandle d7 = asc.ApplyGameplayEffectSpecToSelf(lockedSpec);
            check("DU-7 잠그면 뒤 SetDuration·적용 때 재계산 모두 무시 — 2초", Approx(lockedSpec.Duration, 2f) && Approx(asc.GetActiveGameplayEffect(d7).GetDuration(), 2f));
            asc.RemoveActiveGameplayEffect(d7);

            GameplayEffectAsset extend = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(extend, "_stackDurationRefreshPolicy", GameplayEffectStackingDurationPolicy.ExtendDuration);
            ActiveGameplayEffectHandle d8 = asc.ApplyGameplayEffectToSelf(extend);
            AdvanceTime(container, 1f);
            asc.ApplyGameplayEffectToSelf(extend);
            asc.SetActiveGameplayEffectLevel(d8, 2f);
            check("DU-8 걸린 GE의 레벨을 바꿔도 지속 시간을 다시 계산하지 않는다 — 늘어난 7초 그대로(UE도 만료 타이머는 그대로)", Approx(asc.GetActiveGameplayEffect(d8).GetTimeRemaining(container.GetWorldTime()), 7f));
            asc.RemoveActiveGameplayEffect(d8);

            UnityEngine.Object.DestroyImmediate(scalable);
            UnityEngine.Object.DestroyImmediate(byCaller);
            UnityEngine.Object.DestroyImmediate(byTarget);
            UnityEngine.Object.DestroyImmediate(bySource);
            UnityEngine.Object.DestroyImmediate(extend);
            SetBase(asc, health, 100f);
        }

        // ── ED. 스택 지속 시간 연장(ExtendDuration)·최대 지속 시간 (UE 5.8 GameplayEffect.cpp:4271·4301·4446·4468) ──
        private static void RunStackDurationExtendChecks(AbilitySystemComponent asc, GameplayTag grantedTag, Action<string, bool> check)
        {
            ActiveGameplayEffectsContainer container = GetContainer(asc);
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            SetBase(asc, health, 100f);

            // 4초 GE를 걸고 1초 뒤(남은 3초) 다시 건다 → 합친 뒤 남은 시간, 그 시간이 다 지나 만료된 뒤의 결과
            var durationPolicies = new[]
            {
                (Policy: GameplayEffectStackingDurationPolicy.RefreshOnSuccessfulApplication, Remaining: 4f, Restart: 4f),
                (Policy: GameplayEffectStackingDurationPolicy.NeverRefresh, Remaining: 3f, Restart: 4f),
                (Policy: GameplayEffectStackingDurationPolicy.ExtendDuration, Remaining: 7f, Restart: 7f),
            };
            var expirationPolicies = (GameplayEffectStackingExpirationPolicy[])Enum.GetValues(typeof(GameplayEffectStackingExpirationPolicy));
            int number = 1;
            foreach ((GameplayEffectStackingDurationPolicy durationPolicy, float expectedRemaining, float expectedRestart) in durationPolicies)
            {
                foreach (GameplayEffectStackingExpirationPolicy expirationPolicy in expirationPolicies)
                {
                    GameplayEffectAsset ge = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                    SetPrivateField(ge, "_stackDurationRefreshPolicy", durationPolicy);
                    SetPrivateField(ge, "_stackExpirationPolicy", expirationPolicy);
                    ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge);
                    AdvanceTime(container, 1f);
                    asc.ApplyGameplayEffectToSelf(ge);
                    float remaining = asc.GetActiveGameplayEffect(handle).GetTimeRemaining(container.GetWorldTime());
                    AdvanceTime(container, remaining + 0.1f);
                    ActiveGameplayEffect afterExpiry = asc.GetActiveGameplayEffect(handle);

                    bool expiredAsPolicy;
                    string expectation;
                    if (expirationPolicy == GameplayEffectStackingExpirationPolicy.ClearEntireStack)
                    {
                        expiredAsPolicy = afterExpiry == null;
                        expectation = "제거";
                    }
                    else
                    {
                        int expectedStack = expirationPolicy == GameplayEffectStackingExpirationPolicy.RemoveSingleStackAndRefreshDuration ? 1 : 2;
                        expiredAsPolicy = afterExpiry != null && afterExpiry.Spec.StackCount == expectedStack && Approx(afterExpiry.GetTimeRemaining(container.GetWorldTime()), expectedRestart);
                        expectation = $"스택 {expectedStack}·지속 시간 {expectedRestart}초로 다시 시작";
                    }

                    check($"ED-{number} {durationPolicy} × {expirationPolicy}: 1초 뒤 다시 걸면 남은 {expectedRemaining}초, 만료되면 {expectation} (관측 {remaining:0.##})", Approx(remaining, expectedRemaining) && expiredAsPolicy);
                    number++;

                    if (afterExpiry != null)
                    {
                        asc.RemoveActiveGameplayEffect(handle);
                    }

                    UnityEngine.Object.DestroyImmediate(ge);
                }
            }

            GameplayEffectAsset extend = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(extend, "_stackDurationRefreshPolicy", GameplayEffectStackingDurationPolicy.ExtendDuration);
            ActiveGameplayEffectHandle e1 = asc.ApplyGameplayEffectToSelf(extend);
            AdvanceTime(container, 1f);
            asc.ApplyGameplayEffectToSelf(extend);
            AdvanceTime(container, 2f);
            asc.ApplyGameplayEffectToSelf(extend);
            ActiveGameplayEffect thrice = asc.GetActiveGameplayEffect(e1);
            check("ED-10 세 번 걸면 매번 남은 시간에 더한다 — 3+4=7, 2초 뒤 5+4=9, 스택 3", Approx(thrice.GetTimeRemaining(container.GetWorldTime()), 9f) && Approx(thrice.GetDuration(), 9f) && thrice.Spec.StackCount == 3);
            asc.RemoveActiveGameplayEffect(e1);

            ActiveGameplayEffectHandle s1 = asc.ApplyGameplayEffectToSelf(extend);
            AdvanceTime(container, 1f);
            var shortSpec = new GameplayEffectSpec(extend, new GameplayEffectContextHandle(new GameplayEffectContext()));
            shortSpec.SetDuration(2f, true);
            asc.ApplyGameplayEffectSpecToSelf(shortSpec);
            check("ED-11 더하는 지속 시간은 새 적용 Spec의 값 — 잠근 Spec 2초 + 남은 3초 = 5초(잠가도 늘어난 값으로 만료), 호출측 Spec은 2초 그대로", Approx(asc.GetActiveGameplayEffect(s1).GetTimeRemaining(container.GetWorldTime()), 5f) && Approx(shortSpec.Duration, 2f));
            asc.RemoveActiveGameplayEffect(s1);

            SetPrivateField(extend, "_maxDurationMagnitude", MakeScalableMagnitude(6f));
            ActiveGameplayEffectHandle m1 = asc.ApplyGameplayEffectToSelf(extend);
            AdvanceTime(container, 1f);
            asc.ApplyGameplayEffectToSelf(extend);
            check("ED-12 최대 지속 시간 6초: 늘어난 7초를 6초로 자른다", Approx(asc.GetActiveGameplayEffect(m1).GetTimeRemaining(container.GetWorldTime()), 6f));
            asc.RemoveActiveGameplayEffect(m1);

            GameplayEffectAsset capped = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.None);
            SetPrivateField(capped, "_maxDurationMagnitude", MakeScalableMagnitude(2.5f));
            ActiveGameplayEffectHandle c1 = asc.ApplyGameplayEffectToSelf(capped);
            bool cappedOnApply = Approx(asc.GetActiveGameplayEffect(c1).GetDuration(), 2.5f);
            AdvanceTime(container, 2.6f);
            check("ED-13 최대 지속 시간은 처음 걸 때도 자른다(UE는 합치지 않는 적용도 같은 계산) — 4초 → 2.5초, 2.6초 뒤 제거", cappedOnApply && asc.GetActiveGameplayEffect(c1) == null && asc.GetTagCount(grantedTag) == 0);

            GameplayEffectAsset atLimit = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(atLimit, "_stackDurationRefreshPolicy", GameplayEffectStackingDurationPolicy.ExtendDuration);
            SetPrivateField(atLimit, "_stackLimitCount", 1);
            ActiveGameplayEffectHandle l1 = asc.ApplyGameplayEffectToSelf(atLimit);
            AdvanceTime(container, 1f);
            ActiveGameplayEffectHandle l2 = asc.ApplyGameplayEffectToSelf(atLimit);
            check("ED-14 상한 1·거부 없음: 상한에서 다시 걸어도 적용은 이어져 늘어난다(7초), 스택 1", l1.Equals(l2) && Approx(asc.GetActiveGameplayEffect(l1).GetTimeRemaining(container.GetWorldTime()), 7f) && asc.GetCurrentStackCount(l1) == 1);
            asc.RemoveActiveGameplayEffect(l1);

            SetPrivateField(atLimit, "_denyOverflowApplication", true);
            ActiveGameplayEffectHandle d1 = asc.ApplyGameplayEffectToSelf(atLimit);
            AdvanceTime(container, 1f);
            ActiveGameplayEffectHandle d2 = asc.ApplyGameplayEffectToSelf(atLimit);
            check("ED-15 상한 1·거부: 다시 건 적용은 Invalid, 남은 시간 3초 그대로", !d2.IsValid && Approx(asc.GetActiveGameplayEffect(d1).GetTimeRemaining(container.GetWorldTime()), 3f));
            asc.RemoveActiveGameplayEffect(d1);

            GameplayEffectAsset infinite = MakePersistentEffect(GameplayEffectType.Infinite, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 10f));
            SetPrivateField(infinite, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(infinite, "_stackDurationRefreshPolicy", GameplayEffectStackingDurationPolicy.ExtendDuration);
            SetPrivateField(infinite, "_maxDurationMagnitude", MakeScalableMagnitude(1f));
            ActiveGameplayEffectHandle i1 = asc.ApplyGameplayEffectToSelf(infinite);
            AdvanceTime(container, 1f);
            asc.ApplyGameplayEffectToSelf(infinite);
            AdvanceTime(container, 5f);
            ActiveGameplayEffect stillInfinite = asc.GetActiveGameplayEffect(i1);
            check("ED-16 Infinite: ExtendDuration·최대 지속 시간이 있어도 끝나는 시간 없음, 스택 2", stillInfinite != null && stillInfinite.GetDuration() == GameplayEffectConstants.InfiniteDuration && stillInfinite.Spec.StackCount == 2);
            asc.RemoveActiveGameplayEffect(i1);

            GameplayEffectAsset neverCapped = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(neverCapped, "_stackDurationRefreshPolicy", GameplayEffectStackingDurationPolicy.NeverRefresh);
            SetPrivateField(neverCapped, "_maxDurationMagnitude", MakeScalableMagnitude(3.5f));
            ActiveGameplayEffectHandle n1 = asc.ApplyGameplayEffectToSelf(neverCapped);
            AdvanceTime(container, 1f);
            asc.ApplyGameplayEffectToSelf(neverCapped);
            check("ED-17 NeverRefresh + 최대 3.5초: 시작 시각은 그대로, 새 Spec 지속 시간도 3.5초로 잘려 남은 2.5초", Approx(asc.GetActiveGameplayEffect(n1).GetTimeRemaining(container.GetWorldTime()), 2.5f));
            asc.RemoveActiveGameplayEffect(n1);

            // 최대 지속 시간 magnitude — 새 적용 Spec의 SetByCaller 값, SetByCaller 없음, Target 캡처(UE 5.8 GameplayEffect.cpp:1797·1866·4453)
            GameplayTag maxDurationTag = OtherTag.GetTag();
            GameplayEffectAsset byCaller = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(byCaller, "_stackDurationRefreshPolicy", GameplayEffectStackingDurationPolicy.ExtendDuration);
            SetPrivateField(byCaller, "_maxDurationMagnitude", MakeSetByCallerMagnitude(maxDurationTag));
            var firstSpec = new GameplayEffectSpec(byCaller, new GameplayEffectContextHandle(new GameplayEffectContext()));
            firstSpec.SetSetByCallerMagnitude(maxDurationTag, 10f);
            ActiveGameplayEffectHandle b1 = asc.ApplyGameplayEffectSpecToSelf(firstSpec);
            AdvanceTime(container, 1f);
            var secondSpec = new GameplayEffectSpec(byCaller, new GameplayEffectContextHandle(new GameplayEffectContext()));
            secondSpec.SetSetByCallerMagnitude(maxDurationTag, 5f);
            asc.ApplyGameplayEffectSpecToSelf(secondSpec);
            check("ED-18 최대 지속 시간 SetByCaller: 처음 10초로 건 뒤 5초로 다시 걸면 새 적용 값이 이긴다 — 늘어난 7초를 5초로", Approx(asc.GetActiveGameplayEffect(b1).GetTimeRemaining(container.GetWorldTime()), 5f));
            asc.RemoveActiveGameplayEffect(b1);

            int errorLogs = 0;
            Application.LogCallback countErrors = (message, stackTrace, type) =>
            {
                if (type == LogType.Error)
                {
                    errorLogs++;
                }
            };
            Application.logMessageReceived += countErrors;
            ActiveGameplayEffectHandle u1;
            try
            {
                u1 = asc.ApplyGameplayEffectToSelf(byCaller);
            }
            finally
            {
                Application.logMessageReceived -= countErrors;
            }

            check($"ED-19 최대 지속 시간 SetByCaller 값을 안 넣으면 에러 없이 1초(UE 기본값) — 4초 → 1초 (관측 에러 {errorLogs})", Approx(asc.GetActiveGameplayEffect(u1).GetDuration(), 1f) && errorLogs == 0);
            asc.RemoveActiveGameplayEffect(u1);

            SetBase(asc, health, 100f);
            GameplayEffectAsset byHealth = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.None);
            SetPrivateField(byHealth, "_durationMagnitude", MakeScalableMagnitude(10f));
            SetPrivateField(byHealth, "_maxDurationMagnitude", MakeAttributeBasedMagnitude(new GameplayEffectAttributeCaptureDefinition(health, AttributeCaptureSource.Target, false), 0.05f));
            ActiveGameplayEffectHandle h1 = asc.ApplyGameplayEffectToSelf(byHealth);
            check("ED-20 최대 지속 시간 AttributeBased(Target Health 100 × 0.05): 적용 때 대상을 캡처해 10초 → 5초", Approx(asc.GetActiveGameplayEffect(h1).GetDuration(), 5f));
            asc.RemoveActiveGameplayEffect(h1);

            UnityEngine.Object.DestroyImmediate(extend);
            UnityEngine.Object.DestroyImmediate(capped);
            UnityEngine.Object.DestroyImmediate(atLimit);
            UnityEngine.Object.DestroyImmediate(infinite);
            UnityEngine.Object.DestroyImmediate(neverCapped);
            UnityEngine.Object.DestroyImmediate(byCaller);
            UnityEngine.Object.DestroyImmediate(byHealth);
            SetBase(asc, health, 100f);
        }

        // ── K 추가. 스택 빼기 경계·여러 GE 질의·aggregator 연산·재진입 ──
        private static void RunStackCountEdgeChecks(AbilitySystemComponent asc, GameplayTag grantedTag, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            SetBase(asc, health, 100f);
            GameObject otherGo = new GameObject("GameplayEffectComponentSelfCheck_OtherSource3");
            var created = new List<GameplayEffectAsset>();
            try
            {
                AbilitySystemComponent other = otherGo.AddComponent<AbilitySystemComponent>();
                EnsureInitialized(other);
                AddCharacterSet(other, 100f);

                GameplayEffectAsset stacking = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                created.Add(stacking);

                ActiveGameplayEffectHandle z1 = asc.ApplyGameplayEffectToSelf(stacking);
                asc.ApplyGameplayEffectToSelf(stacking);
                bool removedZero = asc.RemoveActiveGameplayEffect(z1, 0);
                check("K-10 스택 2에서 0개 빼기는 통째 제거(UE: StacksToRemove > 0일 때만 스택만 뺌) — true, Current 100, 태그 0", removedZero && asc.GetActiveGameplayEffect(z1) == null && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0);

                ActiveGameplayEffectHandle a1 = asc.ApplyGameplayEffectToSelf(stacking);
                asc.ApplyGameplayEffectToSelf(stacking);
                asc.ApplyGameplayEffectToSelf(stacking);
                ActiveGameplayEffectEvents eventSet = asc.GetActiveEffectEventSet(a1);
                int stackEvents = 0;
                int removedEvents = 0;
                eventSet.OnStackChanged += (handle, newCount, oldCount) => stackEvents++;
                eventSet.OnEffectRemoved += removed => removedEvents++;
                bool removedAll = asc.RemoveActiveGameplayEffect(a1, 3);
                check("K-11 스택 3에서 정확히 3개 빼기는 제거 — OnStackChanged 없음, 제거 알림 1번, Current 100", removedAll && asc.GetActiveGameplayEffect(a1) == null && stackEvents == 0 && removedEvents == 1 && Approx(asc.GetAttributeCurrentValue(health), 100f));
                check("K-12 이미 지운 핸들·Invalid 핸들 제거는 false", !asc.RemoveActiveGameplayEffect(a1) && !asc.RemoveActiveGameplayEffect(ActiveGameplayEffectHandle.Invalid, 1));

                GameplayEffectAsset bySource = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateBySource);
                created.Add(bySource);
                var query = new GameplayEffectQuery { EffectDefinition = bySource };
                ActiveGameplayEffectHandle mine = asc.ApplyGameplayEffectToSelf(bySource);
                asc.ApplyGameplayEffectToSelf(bySource);
                ActiveGameplayEffectHandle theirs = other.ApplyGameplayEffectToTarget(bySource, asc);
                int summed = asc.GetAggregatedStackCount(query);
                int touched = asc.RemoveActiveEffects(query, 1);
                check("K-13 BySource 두 GE(스택 2·1): 합 3 → 질의로 하나씩 빼면 두 GE 모두 건드림(반환 2) — 스택 1·제거, 합 1, Current 110", summed == 3 && touched == 2 && asc.GetCurrentStackCount(mine) == 1 && asc.GetActiveGameplayEffect(theirs) == null && asc.GetAggregatedStackCount(query) == 1 && Approx(asc.GetAttributeCurrentValue(health), 110f));
                asc.RemoveActiveGameplayEffect(mine);

                GameplayEffectAsset multiply = MakePersistentEffect(GameplayEffectType.Duration, Array.Empty<GameplayEffectComponent>(), WithOperation(MakeModifier(health, 1.5f), GameplayModifierOperation.MultiplyAdditive));
                SetPrivateField(multiply, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
                created.Add(multiply);
                ActiveGameplayEffectHandle m1 = asc.ApplyGameplayEffectToSelf(multiply);
                asc.ApplyGameplayEffectToSelf(multiply);
                check("K-15 MultiplyAdditive 1.5를 두 번 쌓으면 1 + 0.5×2 = 2배 — Current 200", asc.GetCurrentStackCount(m1) == 2 && Approx(asc.GetAttributeCurrentValue(health), 200f));
                asc.RemoveActiveGameplayEffect(m1);

                GameplayEffectSpec zeroSpec = asc.MakeOutgoingSpec(stacking, default, 1f);
                zeroSpec.SetStackCount(0);
                ActiveGameplayEffectHandle zero = asc.ApplyGameplayEffectSpecToSelf(zeroSpec);
                bool zeroCreated = zero.IsValid && asc.GetCurrentStackCount(zero) == 0 && Approx(asc.GetAttributeCurrentValue(health), 100f);
                asc.ApplyGameplayEffectToSelf(stacking);
                check("K-16 스택 0 Spec으로 새로 걸면 스택 0·효과 0(UE SetStackCount 제한 없음), 이어서 보통 적용이면 스택 1·Current 110", zeroCreated && asc.GetCurrentStackCount(zero) == 1 && Approx(asc.GetAttributeCurrentValue(health), 110f));
                asc.RemoveActiveGameplayEffect(zero);

                ActiveGameplayEffectHandle re1 = asc.ApplyGameplayEffectToSelf(stacking);
                ActiveGameplayEffectEvents reentrantEvents = asc.GetActiveEffectEventSet(re1);
                reentrantEvents.OnStackChanged += (handle, newCount, oldCount) => asc.RemoveActiveGameplayEffect(handle);
                asc.ApplyGameplayEffectToSelf(stacking);
                check("K-17 OnStackChanged 안에서 그 GE를 지워도 예외 없음 — 제거, Current 100, 태그 0", asc.GetActiveGameplayEffect(re1) == null && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(otherGo);
                foreach (GameplayEffectAsset ge in created)
                {
                    UnityEngine.Object.DestroyImmediate(ge);
                }

                SetBase(asc, health, 100f);
            }
        }

        // ── KF. 스택 수 반영 끄기(_factorInStackCount) — UE GetModifierMagnitude(GameplayEffect.cpp:2025) ──
        private static void RunFactorInStackCountChecks(AbilitySystemComponent asc, GameplayTag grantedTag, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            SetBase(asc, health, 100f);
            var created = new List<GameplayEffectAsset>();
            try
            {
                GameplayEffectAsset fresh = ScriptableObject.CreateInstance<GameplayEffectAsset>();
                created.Add(fresh);
                check("KF-8 새로 만든 GE는 스택 수 반영 켬(UE 기본 true)", fresh.FactorInStackCount);

                GameplayEffectAsset single = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                SetPrivateField(single, "_factorInStackCount", false);
                created.Add(single);
                var query = new GameplayEffectQuery { EffectDefinition = single };
                ActiveGameplayEffectHandle s1 = asc.ApplyGameplayEffectToSelf(single);
                asc.ApplyGameplayEffectToSelf(single);
                asc.ApplyGameplayEffectToSelf(single);
                check($"KF-1 끔 — 같은 GE 세 번 → 스택 3, Current 110(한 스택 값), 스택 합 3 (실제 {asc.GetAttributeCurrentValue(health)})", asc.GetCurrentStackCount(s1) == 3 && Approx(asc.GetAttributeCurrentValue(health), 110f) && asc.GetAggregatedStackCount(query) == 3);

                asc.RemoveActiveGameplayEffect(s1, 1);
                bool keptAfterOne = asc.GetCurrentStackCount(s1) == 2 && Approx(asc.GetAttributeCurrentValue(health), 110f);
                asc.RemoveActiveGameplayEffect(s1, 2);
                check("KF-2 끔 — 스택 하나 빼면 스택 2·Current 110 그대로, 끝까지 빼면 제거·Current 100·태그 0", keptAfterOne && asc.GetActiveGameplayEffect(s1) == null && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0);

                GameplayEffectSpec tripleSpec = asc.MakeOutgoingSpec(single, default, 1f);
                tripleSpec.SetStackCount(3);
                ActiveGameplayEffectHandle s2 = asc.ApplyGameplayEffectSpecToSelf(tripleSpec);
                check($"KF-3 끔 — 스택 수 3인 Spec으로 새로 걸면 스택 3, Current 110 (실제 {asc.GetAttributeCurrentValue(health)})", asc.GetCurrentStackCount(s2) == 3 && Approx(asc.GetAttributeCurrentValue(health), 110f));
                asc.RemoveActiveGameplayEffect(s2);

                GameplayEffectAsset instant = MakeGameplayEffect(GameplayEffectType.Instant, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 5f));
                SetPrivateField(instant, "_factorInStackCount", false);
                created.Add(instant);
                GameplayEffectSpec instantSpec = asc.MakeOutgoingSpec(instant, default, 1f);
                instantSpec.SetStackCount(3);
                asc.ApplyGameplayEffectSpecToSelf(instantSpec);
                check($"KF-4 끔 — Instant를 스택 수 3인 Spec으로 실행해도 한 번 값(+5, Base 105) (실제 {asc.GetAttributeBaseValue(health)})", Approx(asc.GetAttributeBaseValue(health), 105f));
                SetBase(asc, health, 100f);

                ActiveGameplayEffectsContainer container = GetContainer(asc);
                GameplayEffectAsset periodic = MakePeriodicEffect(GameplayEffectType.Duration, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 5f));
                SetPrivateField(periodic, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
                created.Add(periodic);
                float onBase = ApplyPeriodicWithThreeStacks(asc, container, periodic, health, out float onAfterTick);
                SetPrivateField(periodic, "_factorInStackCount", false);
                float offBase = ApplyPeriodicWithThreeStacks(asc, container, periodic, health, out float offAfterTick);
                check($"KF-5 주기 +5·스택 3 — 켬은 적용 시 115·1.1초 뒤 130, 끔은 105·110 (실제 켬 {onBase}·{onAfterTick}, 끔 {offBase}·{offAfterTick})", Approx(onBase, 115f) && Approx(onAfterTick, 130f) && Approx(offBase, 105f) && Approx(offAfterTick, 110f));

                GameplayEffectAsset multiply = MakePersistentEffect(GameplayEffectType.Duration, Array.Empty<GameplayEffectComponent>(), WithOperation(MakeModifier(health, 1.5f), GameplayModifierOperation.MultiplyAdditive));
                SetPrivateField(multiply, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
                SetPrivateField(multiply, "_factorInStackCount", false);
                created.Add(multiply);
                ActiveGameplayEffectHandle m1 = asc.ApplyGameplayEffectToSelf(multiply);
                asc.ApplyGameplayEffectToSelf(multiply);
                check($"KF-6 끔 — MultiplyAdditive 1.5를 두 번 쌓아도 1.5배 — 스택 2, Current 150 (실제 {asc.GetAttributeCurrentValue(health)})", asc.GetCurrentStackCount(m1) == 2 && Approx(asc.GetAttributeCurrentValue(health), 150f));
                asc.RemoveActiveGameplayEffect(m1);

                GameplayEffectAsset factored = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
                created.Add(factored);
                ActiveGameplayEffectHandle off = asc.ApplyGameplayEffectToSelf(single);
                asc.ApplyGameplayEffectToSelf(single);
                ActiveGameplayEffectHandle on = asc.ApplyGameplayEffectToSelf(factored);
                asc.ApplyGameplayEffectToSelf(factored);
                check($"KF-7 끔 GE(+10, 스택 2)와 켬 GE(+10, 스택 2)를 같은 어트리뷰트에 — 정의마다 따로, Current 130 (실제 {asc.GetAttributeCurrentValue(health)})", asc.GetCurrentStackCount(off) == 2 && asc.GetCurrentStackCount(on) == 2 && Approx(asc.GetAttributeCurrentValue(health), 130f));
                asc.RemoveActiveGameplayEffect(off);
                asc.RemoveActiveGameplayEffect(on);
            }
            finally
            {
                var leftovers = new List<ActiveGameplayEffectHandle>();
                foreach (ActiveGameplayEffect active in asc.GetActiveGameplayEffects())
                {
                    if (created.Contains(active.Spec.Definition))
                    {
                        leftovers.Add(active.Handle);
                    }
                }

                foreach (ActiveGameplayEffectHandle handle in leftovers)
                {
                    asc.RemoveActiveGameplayEffect(handle);
                }

                foreach (GameplayEffectAsset ge in created)
                {
                    UnityEngine.Object.DestroyImmediate(ge);
                }

                SetBase(asc, health, 100f);
            }
        }

        // 스택 수 3인 Spec으로 주기 GE를 걸고(적용 시 실행) 1.1초 흘린다 — 적용 직후 Base를 돌려주고, 끝나면 GE를 지우고 Base 100으로
        private static float ApplyPeriodicWithThreeStacks(AbilitySystemComponent asc, ActiveGameplayEffectsContainer container, GameplayEffectAsset periodic, GameplayAttributeHandle health, out float baseAfterTick)
        {
            SetBase(asc, health, 100f);
            GameplayEffectSpec spec = asc.MakeOutgoingSpec(periodic, default, 1f);
            spec.SetStackCount(3);
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectSpecToSelf(spec);
            float baseOnApply = asc.GetAttributeBaseValue(health);
            AdvanceTime(container, 1.1f);
            baseAfterTick = asc.GetAttributeBaseValue(health);
            asc.RemoveActiveGameplayEffect(handle);
            SetBase(asc, health, 100f);
            return baseOnApply;
        }

        // ── SN. 꺼진(inhibit) GE × 스택 ──
        // D39 경계·부수 효과 — 적용 중 OverflowEffects가 GE를 지울 때 알림·에러·태그 구독이 남지 않는지, 다른 GE를 지울 땐 그대로인지
        private static void RunOverflowRemovalNotificationChecks(AbilitySystemComponent asc, GameplayTag grantedTag, GameplayAttributeHandle health, List<GameplayEffectAsset> created, Action<string, bool> check)
        {
            int appliedNotifications = 0;
            Action<AbilitySystemComponent, GameplayEffectSpec, ActiveGameplayEffectHandle> countApplied = (source, spec, handle) => appliedNotifications++;
            int errorLogs = 0;
            Application.LogCallback countErrors = (message, stackTrace, type) =>
            {
                if (type == LogType.Error || type == LogType.Exception)
                {
                    errorLogs++;
                }
            };

            GameplayEffectAsset bystander = MakePersistentEffect(GameplayEffectType.Infinite, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 7f));
            bystander.OnGameplayEffectChanged();
            created.Add(bystander);
            var removeBystander = new RemoveOtherGameplayEffectComponent();
            SetPrivateField(removeBystander, "_removeGameplayEffectQueries", new List<GameplayEffectQuery> { new GameplayEffectQuery { EffectDefinition = bystander } });
            GameplayEffectAsset purgeBystander = MakeGameplayEffect(GameplayEffectType.Instant, new GameplayEffectComponent[] { removeBystander }, MakeModifier(health, 0f));
            purgeBystander.OnGameplayEffectChanged();
            created.Add(purgeBystander);
            GameplayEffectAsset removesOther = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(removesOther, "_stackLimitCount", 1);
            SetPrivateField(removesOther, "_overflowEffects", new List<GameplayEffectAsset> { purgeBystander });
            created.Add(removesOther);

            asc.ApplyGameplayEffectToSelf(bystander);
            asc.OnGameplayEffectAppliedToSelf += countApplied;
            Application.logMessageReceived += countErrors;
            ActiveGameplayEffectHandle survivor = asc.ApplyGameplayEffectToSelf(removesOther);
            Application.logMessageReceived -= countErrors;
            asc.OnGameplayEffectAppliedToSelf -= countApplied;
            check($"O-11c 처음 적용 때 OverflowEffects가 다른 GE만 지우면 그대로 — 유효 핸들, 활성 1, 효과 켜짐(태그 1, Current 110), 지운 GE 0, 적용 알림 2(Purge·자신), 에러 0 (관측 알림 {appliedNotifications}, 에러 {errorLogs})", survivor.IsValid && CountActive(asc, removesOther) == 1 && asc.GetTagCount(grantedTag) == 1 && Approx(asc.GetAttributeCurrentValue(health), 110f) && CountActive(asc, bystander) == 0 && appliedNotifications == 2 && errorLogs == 0);
            asc.RemoveActiveGameplayEffect(survivor);
            SetBase(asc, health, 100f);

            GameplayEffectAsset guardedSelfPurge = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(guardedSelfPurge, "_stackLimitCount", 1);
            var requirements = new TargetTagRequirementsGameplayEffectComponent();
            requirements.OngoingTagRequirements.RequireTags.AddTag(grantedTag);
            var components = (List<GameplayEffectComponent>)typeof(GameplayEffectAsset).GetField("_gameplayEffectComponents", NonPublicInstance).GetValue(guardedSelfPurge);
            components.Add(requirements);
            var purgeGuarded = new RemoveOtherGameplayEffectComponent();
            SetPrivateField(purgeGuarded, "_removeGameplayEffectQueries", new List<GameplayEffectQuery> { new GameplayEffectQuery { EffectDefinition = guardedSelfPurge } });
            GameplayEffectAsset purgeGuardedEffect = MakeGameplayEffect(GameplayEffectType.Instant, new GameplayEffectComponent[] { purgeGuarded }, MakeModifier(health, 0f));
            purgeGuardedEffect.OnGameplayEffectChanged();
            created.Add(purgeGuardedEffect);
            guardedSelfPurge.OnGameplayEffectChanged();
            created.Add(guardedSelfPurge);

            // 관측 장치 확인: overflow 없이 정상으로 걸면 구독이 하나 늘고, 지우면 돌아온다
            int listenersBefore = CountTagListeners(asc, grantedTag);
            ActiveGameplayEffectHandle calibration = asc.ApplyGameplayEffectToSelf(guardedSelfPurge);
            int listenersWhileActive = CountTagListeners(asc, grantedTag);
            asc.RemoveActiveGameplayEffect(calibration);
            bool counterWorks = listenersWhileActive == listenersBefore + 1 && CountTagListeners(asc, grantedTag) == listenersBefore;
            SetPrivateField(guardedSelfPurge, "_overflowEffects", new List<GameplayEffectAsset> { purgeGuardedEffect });
            errorLogs = 0;
            Application.logMessageReceived += countErrors;
            ActiveGameplayEffectHandle guardedHandle = asc.ApplyGameplayEffectToSelf(guardedSelfPurge);
            Application.logMessageReceived -= countErrors;
            int listenersAfter = CountTagListeners(asc, grantedTag);
            check($"O-11d Ongoing 태그 조건이 있는 GE를 처음 적용 때 OverflowEffects가 지우면 — Invalid, 에러 0, 태그 구독이 남지 않음 (전제: 구독 계수기 동작 {counterWorks}, 관측 구독 {listenersBefore}→{listenersAfter}, 에러 {errorLogs})", counterWorks && !guardedHandle.IsValid && errorLogs == 0 && listenersAfter == listenersBefore && CountActive(asc, guardedSelfPurge) == 0);
            SetBase(asc, health, 100f);

            GameplayEffectAsset mergePurged = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            SetPrivateField(mergePurged, "_stackLimitCount", 1);
            created.Add(mergePurged);
            var purgeMerge = new RemoveOtherGameplayEffectComponent();
            SetPrivateField(purgeMerge, "_removeGameplayEffectQueries", new List<GameplayEffectQuery> { new GameplayEffectQuery { EffectDefinition = mergePurged } });
            GameplayEffectAsset purgeMergeEffect = MakeGameplayEffect(GameplayEffectType.Instant, new GameplayEffectComponent[] { purgeMerge }, MakeModifier(health, 0f));
            purgeMergeEffect.OnGameplayEffectChanged();
            created.Add(purgeMergeEffect);
            ActiveGameplayEffectHandle mergeFirst = asc.ApplyGameplayEffectToSelf(mergePurged);
            SetPrivateField(mergePurged, "_overflowEffects", new List<GameplayEffectAsset> { purgeMergeEffect });
            appliedNotifications = 0;
            errorLogs = 0;
            asc.OnGameplayEffectAppliedToSelf += countApplied;
            Application.logMessageReceived += countErrors;
            ActiveGameplayEffectHandle mergeSecond = asc.ApplyGameplayEffectToSelf(mergePurged);
            Application.logMessageReceived -= countErrors;
            asc.OnGameplayEffectAppliedToSelf -= countApplied;
            check($"O-11e 합칠 때 OverflowEffects가 그 GE를 지우면 — Invalid, 지워진 GE의 적용 알림 없음(Purge 것 1번만), 에러 0 (관측 알림 {appliedNotifications}, 에러 {errorLogs})", mergeFirst.IsValid && !mergeSecond.IsValid && appliedNotifications == 1 && errorLogs == 0 && CountActive(asc, mergePurged) == 0);
            SetBase(asc, health, 100f);
        }

        // ASC 태그 이벤트 맵에서 그 태그의 NewOrRemoved 구독 수 — GE Component가 건 구독이 풀렸는지 본다
        private static int CountTagListeners(AbilitySystemComponent asc, GameplayTag tag)
        {
            object tagContainer = typeof(AbilitySystemComponent).GetField("_gameplayTagCountContainer", NonPublicInstance).GetValue(asc);
            var eventMap = (System.Collections.IDictionary)tagContainer.GetType().GetField("_gameplayTagEventMap", NonPublicInstance).GetValue(tagContainer);
            if (!eventMap.Contains(tag))
            {
                return 0;
            }

            object info = eventMap[tag];
            var callback = (Delegate)info.GetType().GetField("OnNewOrRemove").GetValue(info);
            return callback == null ? 0 : callback.GetInvocationList().Length;
        }

        private static void RunStackInhibitChecks(AbilitySystemComponent asc, GameplayTag grantedTag, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            SetBase(asc, health, 100f);

            GameplayEffectAsset stacking = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateByTarget);
            var query = new GameplayEffectQuery { EffectDefinition = stacking };
            ActiveGameplayEffectHandle h1 = asc.ApplyGameplayEffectToSelf(stacking);
            asc.ApplyGameplayEffectToSelf(stacking);
            asc.SetActiveGameplayEffectInhibit(h1, true);
            ActiveGameplayEffectHandle h2 = asc.ApplyGameplayEffectToSelf(stacking);
            check("SN-1 꺼진 스택 2 GE에 다시 걸면 거기 합쳐 스택 3 — 꺼진 채 효과 없음(Current 100, 태그 0), 켜진 GE 스택 합 0", h1.Equals(h2) && asc.GetCurrentStackCount(h1) == 3 && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0 && asc.GetAggregatedStackCount(query) == 0);
            asc.RemoveActiveGameplayEffect(h1, 1);
            check("SN-2 꺼진 채 스택 하나 빼면 스택 2, 효과 여전히 없음(Current 100)", asc.GetCurrentStackCount(h1) == 2 && Approx(asc.GetAttributeCurrentValue(health), 100f));
            asc.SetActiveGameplayEffectInhibit(h1, false);
            check("SN-3 다시 켜면 지금 스택 수로 효과 — Current 120, 태그 1, 스택 합 2", Approx(asc.GetAttributeCurrentValue(health), 120f) && asc.GetTagCount(grantedTag) == 1 && asc.GetAggregatedStackCount(query) == 2);
            asc.RemoveActiveGameplayEffect(h1);
            check("SN-4 제거하면 모두 거둠 — Current 100, 태그 0", Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetTagCount(grantedTag) == 0);

            UnityEngine.Object.DestroyImmediate(stacking);
        }

        // ── RS. RemoveActiveGameplayEffectBySourceEffect — GE 에셋·시전자로 골라 지우거나 스택 빼기 ──
        private static void RunRemoveBySourceEffectChecks(AbilitySystemComponent asc, GameplayTag grantedTag, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            SetBase(asc, health, 100f);
            GameObject otherGo = new GameObject("GameplayEffectComponentSelfCheck_RemoveBySourceOther");
            GameObject destroyedGo = new GameObject("GameplayEffectComponentSelfCheck_RemoveBySourceDestroyed");
            GameObject destroyedOtherGo = new GameObject("GameplayEffectComponentSelfCheck_RemoveBySourceDestroyedOther");
            var created = new List<UnityEngine.Object>();
            try
            {
                AbilitySystemComponent other = otherGo.AddComponent<AbilitySystemComponent>();
                EnsureInitialized(other);
                AddCharacterSet(other, 100f);

                GameplayEffectAsset x = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateBySource);
                GameplayEffectAsset y = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.AggregateBySource);
                GameplayEffectAsset xClone = UnityEngine.Object.Instantiate(x);
                GameplayEffectAsset xNone = MakeStackingEffect(grantedTag, health, GameplayEffectStackingType.None);
                GameplayEffectAsset[] definitions = { x, y, xClone, xNone };
                created.AddRange(definitions);

                void ClearAll()
                {
                    foreach (GameplayEffectAsset definition in definitions)
                    {
                        asc.RemoveActiveEffects(new GameplayEffectQuery { EffectDefinition = definition });
                    }
                }

                // X를 asc 자신 1스택 + other 2스택 — AggregateBySource라 시전자별로 따로 쌓인다
                (ActiveGameplayEffectHandle Self, ActiveGameplayEffectHandle Other) ApplySelfOneOtherTwo()
                {
                    ActiveGameplayEffectHandle self = asc.ApplyGameplayEffectToSelf(x);
                    other.ApplyGameplayEffectToTarget(x, asc);
                    ActiveGameplayEffectHandle fromOther = other.ApplyGameplayEffectToTarget(x, asc);
                    return (self, fromOther);
                }

                (ActiveGameplayEffectHandle s1, ActiveGameplayEffectHandle o1) = ApplySelfOneOtherTwo();
                ActiveGameplayEffectHandle y1 = asc.ApplyGameplayEffectToSelf(y);
                bool rs1Ready = !s1.Equals(o1) && asc.GetCurrentStackCount(s1) == 1 && asc.GetCurrentStackCount(o1) == 2 && Approx(asc.GetAttributeCurrentValue(health), 140f) && asc.GetTagCount(grantedTag) == 3;
                asc.RemoveActiveGameplayEffectBySourceEffect(x, null, -1);
                check($"RS-1 (X, 시전자 null, -1) → X 둘 다 제거, Y 남음 — Health 110, 태그 1 (준비 성립 {rs1Ready})", rs1Ready && CountActive(asc, x) == 0 && asc.GetActiveGameplayEffect(y1) != null && Approx(asc.GetAttributeCurrentValue(health), 110f) && asc.GetTagCount(grantedTag) == 1);
                ClearAll();

                (ActiveGameplayEffectHandle s2, ActiveGameplayEffectHandle o2) = ApplySelfOneOtherTwo();
                asc.RemoveActiveGameplayEffectBySourceEffect(x, other, -1);
                check("RS-2 (X, other, -1) → other 것만 제거, 자신 것 스택 1 남음 — Health 110", asc.GetActiveGameplayEffect(o2) == null && asc.GetCurrentStackCount(s2) == 1 && Approx(asc.GetAttributeCurrentValue(health), 110f));
                ClearAll();

                (ActiveGameplayEffectHandle s3, ActiveGameplayEffectHandle o3) = ApplySelfOneOtherTwo();
                var stackEvents = new List<(int New, int Old)>();
                ActiveGameplayEffectEvents otherEvents = asc.GetActiveEffectEventSet(o3);
                otherEvents.OnStackChanged += (handle, newCount, oldCount) => stackEvents.Add((newCount, oldCount));
                asc.RemoveActiveGameplayEffectBySourceEffect(x, other, 1);
                check($"RS-3 (X, other, 1) → other 것 2→1, 자신 것 1 그대로 — Health 120, OnStackChanged(1, 2) 한 번 (이벤트 {stackEvents.Count}회)", asc.GetCurrentStackCount(o3) == 1 && asc.GetCurrentStackCount(s3) == 1 && Approx(asc.GetAttributeCurrentValue(health), 120f) && stackEvents.Count == 1 && stackEvents[0] == (1, 2));
                ClearAll();

                (ActiveGameplayEffectHandle s4, ActiveGameplayEffectHandle o4) = ApplySelfOneOtherTwo();
                asc.RemoveActiveGameplayEffectBySourceEffect(x, null, 1);
                check("RS-4 (X, 시전자 null, 1) → 자신 것(1) 제거, other 것 2→1 — 활성 1개, Health 110", asc.GetActiveGameplayEffect(s4) == null && asc.GetCurrentStackCount(o4) == 1 && CountActive(asc, x) == 1 && Approx(asc.GetAttributeCurrentValue(health), 110f));
                ClearAll();

                foreach ((string Id, int Stacks) boundary in new[] { ("RS-5a", 0), ("RS-5b", 2), ("RS-5c", 3) })
                {
                    other.ApplyGameplayEffectToTarget(x, asc);
                    ActiveGameplayEffectHandle o5 = other.ApplyGameplayEffectToTarget(x, asc);
                    bool ready = asc.GetCurrentStackCount(o5) == 2;
                    asc.RemoveActiveGameplayEffectBySourceEffect(x, other, boundary.Stacks);
                    check($"{boundary.Id} (X, other, {boundary.Stacks}) → 스택 2에서 통째 제거, Health 100 (준비 성립 {ready})", ready && asc.GetActiveGameplayEffect(o5) == null && Approx(asc.GetAttributeCurrentValue(health), 100f));
                    ClearAll();
                }

                ActiveGameplayEffectHandle x6 = asc.ApplyGameplayEffectToSelf(x);
                ActiveGameplayEffectHandle clone6 = asc.ApplyGameplayEffectToSelf(xClone);
                bool rs6Ready = asc.GetActiveGameplayEffect(x6) != null && asc.GetActiveGameplayEffect(clone6) != null;
                asc.RemoveActiveGameplayEffectBySourceEffect(x, null, -1);
                check($"RS-6 X와 X 복제본을 걸고 (X, null, -1) → X만 제거, 복제본 남음 (준비 성립 {rs6Ready})", rs6Ready && asc.GetActiveGameplayEffect(x6) == null && asc.GetActiveGameplayEffect(clone6) != null);
                ClearAll();

                ActiveGameplayEffectHandle n1 = asc.ApplyGameplayEffectToSelf(xNone);
                ActiveGameplayEffectHandle n2 = asc.ApplyGameplayEffectToSelf(xNone);
                bool rs7Ready = !n1.Equals(n2) && CountActive(asc, xNone) == 2;
                asc.RemoveActiveGameplayEffectBySourceEffect(xNone, asc, -1);
                check($"RS-7 스택 None 활성 2개, (X', 자신, -1) → 둘 다 제거 (준비 성립 {rs7Ready})", rs7Ready && CountActive(asc, xNone) == 0);
                ClearAll();

                ActiveGameplayEffectHandle o8 = other.ApplyGameplayEffectToTarget(x, asc);
                asc.SetActiveGameplayEffectInhibit(o8, true);
                ActiveGameplayEffect inhibited = asc.GetActiveGameplayEffect(o8);
                bool rs8Ready = inhibited != null && inhibited.IsInhibited;
                asc.RemoveActiveGameplayEffectBySourceEffect(x, other, -1);
                check($"RS-8 꺼진 GE도 (X, other, -1)로 제거 (준비 성립 {rs8Ready})", rs8Ready && asc.GetActiveGameplayEffect(o8) == null);
                ClearAll();

                var noInstigatorSpec = new GameplayEffectSpec(x, new GameplayEffectContextHandle(new GameplayEffectContext()));
                ActiveGameplayEffectHandle c9 = asc.ApplyGameplayEffectSpecToSelf(noInstigatorSpec);
                ActiveGameplayEffect noInstigator = asc.GetActiveGameplayEffect(c9);
                GameplayEffectSpec noInstigatorActiveSpec = noInstigator?.Spec;
                bool rs9Ready = noInstigatorActiveSpec != null && noInstigatorActiveSpec.Context.GetInstigator() == null;
                asc.RemoveActiveGameplayEffectBySourceEffect(x, asc, -1);
                bool keptWithInstigator = asc.GetActiveGameplayEffect(c9) != null;
                asc.RemoveActiveGameplayEffectBySourceEffect(x, null, -1);
                check($"RS-9 시전자 없는 컨텍스트로 건 GE — 시전자 지정이면 남고({keptWithInstigator}), null이면 제거 (준비 성립 {rs9Ready})", rs9Ready && keptWithInstigator && asc.GetActiveGameplayEffect(c9) == null);
                ClearAll();

                ActiveGameplayEffectHandle x10 = asc.ApplyGameplayEffectToSelf(x);
                int logCount = 0;
                Application.LogCallback countLogs = (message, stackTrace, type) => logCount++;
                Application.logMessageReceived += countLogs;
                Exception thrown = null;
                bool probeObserved;
                try
                {
                    Debug.Log("[GEComponent RS-10 probe] 로그 관측 장치 확인");
                    probeObserved = logCount == 1;
                    logCount = 0;
                    asc.RemoveActiveGameplayEffectBySourceEffect(null, null, -1);
                }
                catch (Exception e)
                {
                    thrown = e;
                    probeObserved = false;
                }
                finally
                {
                    Application.logMessageReceived -= countLogs;
                }

                string thrownName = thrown != null ? thrown.GetType().Name : "없음";
                check($"RS-10 (null, null, -1) → 아무것도 안 지움, 예외·로그 없음 (관측 장치 성립 {probeObserved}, 로그 {logCount}, 예외 {thrownName})", probeObserved && thrown == null && logCount == 0 && asc.GetActiveGameplayEffect(x10) != null);
                ClearAll();

                // 파괴된 시전자 둘(A·B)·살아 있는 other·자신·시전자 없는 컨텍스트가 각각 X를 건다 — AggregateBySource라 따로 쌓인다
                AbilitySystemComponent destroyed = destroyedGo.AddComponent<AbilitySystemComponent>();
                EnsureInitialized(destroyed);
                AddCharacterSet(destroyed, 100f);
                AbilitySystemComponent destroyedOther = destroyedOtherGo.AddComponent<AbilitySystemComponent>();
                EnsureInitialized(destroyedOther);
                AddCharacterSet(destroyedOther, 100f);
                ActiveGameplayEffectHandle d11 = destroyed.ApplyGameplayEffectToTarget(x, asc);
                ActiveGameplayEffectHandle b11 = destroyedOther.ApplyGameplayEffectToTarget(x, asc);
                ActiveGameplayEffectHandle o11 = other.ApplyGameplayEffectToTarget(x, asc);
                ActiveGameplayEffectHandle s11 = asc.ApplyGameplayEffectToSelf(x);
                var noInstigatorSpec11 = new GameplayEffectSpec(x, new GameplayEffectContextHandle(new GameplayEffectContext()));
                ActiveGameplayEffectHandle n11 = asc.ApplyGameplayEffectSpecToSelf(noInstigatorSpec11);
                UnityEngine.Object.DestroyImmediate(destroyedGo);
                UnityEngine.Object.DestroyImmediate(destroyedOtherGo);
                bool rs11Ready = destroyed == null && destroyedOther == null && CountActive(asc, x) == 5;
                asc.RemoveActiveGameplayEffectBySourceEffect(x, destroyed, -1);
                bool onlyDestroyedRemoved = asc.GetActiveGameplayEffect(d11) == null
                    && asc.GetActiveGameplayEffect(b11) != null
                    && asc.GetActiveGameplayEffect(o11) != null
                    && asc.GetActiveGameplayEffect(s11) != null
                    && asc.GetActiveGameplayEffect(n11) != null;
                check($"RS-11 (X, 파괴된 A, -1) → A가 건 것만 제거 — 파괴된 B·other·자신·시전자 없는 것은 남음 (준비 성립 {rs11Ready}, 남은 X {CountActive(asc, x)})", rs11Ready && onlyDestroyedRemoved);
                ClearAll();
            }
            finally
            {
                foreach (UnityEngine.Object obj in created)
                {
                    UnityEngine.Object.DestroyImmediate(obj);
                }

                UnityEngine.Object.DestroyImmediate(otherGo);
                if (destroyedGo != null)
                {
                    UnityEngine.Object.DestroyImmediate(destroyedGo);
                }

                if (destroyedOtherGo != null)
                {
                    UnityEngine.Object.DestroyImmediate(destroyedOtherGo);
                }

                SetBase(asc, health, 100f);
            }
        }

        // 4초짜리 Duration GE — modifier(health +10)와 부여 태그 하나
        private static GameplayEffectAsset MakeStackingEffect(GameplayTag grantedTag, GameplayAttributeHandle health, GameplayEffectStackingType stackingType)
        {
            GameplayEffectAsset ge = MakePersistentEffect(GameplayEffectType.Duration, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 10f));
            GrantTag(ge, grantedTag);
            SetPrivateField(ge, "_durationMagnitude", MakeScalableMagnitude(4f));
            SetPrivateField(ge, "_stackingType", stackingType);
            return ge;
        }

        private static int CountActive(AbilitySystemComponent asc, GameplayEffectAsset definition)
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

        private readonly struct AssetTestTags
        {
            public readonly GameplayTag Parent;
            public readonly GameplayTag Child;
            public readonly GameplayTag Other;

            public AssetTestTags(GameplayTag parent, GameplayTag child, GameplayTag other)
            {
                Parent = parent;
                Child = child;
                Other = other;
            }

            public bool IsValid()
            {
                return Parent.IsValid() && Child.IsValid() && Other.IsValid();
            }
        }

        // ── E. Asset Tags: 상속 태그 계산 ──
        private static void RunInheritedTagContainerChecks(AssetTestTags tags, Action<string, bool> check)
        {
            InheritedTagContainer noParent = new InheritedTagContainer();
            noParent.Added.AddTag(tags.Child);
            noParent.Added.AddTag(tags.Other);
            noParent.UpdateInheritedTagProperties(null);
            check("E-1 부모 없음: Combined = Added(Asset.Child, Other)", IsExactly(noParent.CombinedTags, tags.Child, tags.Other));

            InheritedTagContainer parent = new InheritedTagContainer();
            parent.AddTag(tags.Child);
            parent.AddTag(tags.Other);

            InheritedTagContainer removeByParent = new InheritedTagContainer();
            removeByParent.Removed.AddTag(tags.Parent);
            removeByParent.UpdateInheritedTagProperties(parent);
            check("E-2 부모 {Asset.Child, Other}, Removed {Asset}: 부모 태그는 계층으로 빠진다 → {Other}", IsExactly(removeByParent.CombinedTags, tags.Other));

            InheritedTagContainer removeBlocksExactAdd = new InheritedTagContainer();
            removeBlocksExactAdd.Removed.AddTag(tags.Parent);
            removeBlocksExactAdd.Added.AddTag(tags.Parent);
            removeBlocksExactAdd.Added.AddTag(tags.Child);
            removeBlocksExactAdd.UpdateInheritedTagProperties(parent);
            check("E-3 같은 부모, Removed {Asset}, Added {Asset, Asset.Child}: Removed와 정확히 같은 Added만 막힌다 → {Other, Asset.Child}", IsExactly(removeBlocksExactAdd.CombinedTags, tags.Other, tags.Child));

            InheritedTagContainer addRemove = new InheritedTagContainer();
            addRemove.RemoveTag(tags.Other);
            addRemove.AddTag(tags.Other);
            check("E-4 AddTag·RemoveTag: 같은 태그를 빼다가 더하면 Removed에서 지워지고 Added·Combined에 들어간다", addRemove.Added.HasTagExact(tags.Other) && !addRemove.Removed.HasTagExact(tags.Other) && addRemove.CombinedTags.HasTagExact(tags.Other));

            InheritedTagContainer mods = new InheritedTagContainer();
            mods.Added.AddTag(tags.Parent);
            mods.Removed.AddTag(tags.Parent);
            mods.Removed.AddTag(tags.Other);
            mods.UpdateInheritedTagProperties(null);
            GameplayTagContainer target = new GameplayTagContainer();
            target.AddTag(tags.Child);
            target.AddTag(tags.Other);
            mods.ApplyTo(target);
            check("E-5 ApplyTo(기존 {Asset.Child, Other}), Added {Asset}, Removed {Asset, Other}: Other는 빠지고 Removed와 같은 Added는 안 들어간다 → {Asset.Child}", IsExactly(target, tags.Child));

            InheritedTagContainer fast = new InheritedTagContainer();
            fast.AddTag(tags.Other);
            GameplayTagContainer empty = new GameplayTagContainer();
            fast.ApplyTo(empty);
            check("E-6 ApplyTo(빈 컨테이너): Combined를 그대로 쓴다 → {Other}", IsExactly(empty, tags.Other));
        }

        // ── E. Asset Tags: GE 캐시·Spec·판정 경로 ──
        private static void RunAssetTagsChecks(AbilitySystemComponent asc, AssetTestTags tags, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;

            AssetTagsGameplayEffectComponent assetTagsComponent = MakeAssetTagsComponent(tags.Child, tags.Other);
            GameplayEffectAsset ge = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { assetTagsComponent }, MakeModifier(health, 50f));
            ge.OnGameplayEffectChanged();

            check("E-7 OnGameplayEffectChanged: Component의 GetOwner()가 그 GE", ReferenceEquals(assetTagsComponent.GetOwner(), ge));
            check("E-8 GE GetAssetTags = Component 설정 {Asset.Child, Other}", IsExactly(ge.GetAssetTags(), tags.Child, tags.Other));

            ge.OnGameplayEffectChanged();
            check("E-9 OnGameplayEffectChanged 두 번: 캐시를 비우고 다시 모아 중복 없음", IsExactly(ge.GetAssetTags(), tags.Child, tags.Other));

            GameplayEffectSpec spec = asc.MakeOutgoingSpec(ge);
            TagContainerAggregator capturedSourceTags = spec.CapturedSourceTags;
            GameplayTagContainer specTags = capturedSourceTags.GetSpecTags();
            GameplayTagContainer actorTags = capturedSourceTags.GetActorTags();
            IReadOnlyGameplayTagContainer aggregatedTags = capturedSourceTags.GetAggregatedTags();
            check("E-10 Spec 생성: Asset Tags가 Source의 Spec 태그·합친 태그에 들어가고 액터 태그엔 없다", specTags.HasTagExact(tags.Other) && specTags.HasTagExact(tags.Child) && aggregatedTags.HasTagExact(tags.Other) && !actorTags.HasTagExact(tags.Other));

            GameplayTagContainer allAssetTags = new GameplayTagContainer();
            spec.GetAllAssetTags(allAssetTags);
            check("E-11 Spec.GetAllAssetTags = {Asset.Child, Other}", IsExactly(allAssetTags, tags.Child, tags.Other));

            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectSpecToSelf(spec);
            check("E-12 Asset Tags는 대상에게 부여되지 않는다(적용 중 소유 태그 0)", handle.IsValid && asc.GetTagCount(tags.Other) == 0 && asc.GetTagCount(tags.Child) == 0);
            asc.RemoveActiveGameplayEffect(handle);

            // Instant modifier 조건은 액터 태그만 본다 — GE 자신의 Asset Tag로는 Source Require를 못 맞춘다
            AssetTagsGameplayEffectComponent instantAssetTags = MakeAssetTagsComponent(tags.Other);
            GameplayEffectAsset instant = MakeGameplayEffect(GameplayEffectType.Instant, new GameplayEffectComponent[] { instantAssetTags }, MakeModifier(health, 30f, MakeRequire(tags.Other)));
            instant.OnGameplayEffectChanged();
            asc.ApplyGameplayEffectToSelf(instant);
            check("E-13 Instant Source Require Other + GE Asset Tag Other: 액터 태그로만 판정해 건너뛴다(Base 100)", IsBaseAndCurrent(asc, health, 100f));

            // 캡처 평가는 캡처하는 GE의 합친 태그로 판정한다 — Asset Tag가 버프 조건을 맞춘다
            GameplayEffectAsset healthBuff = MakePersistentEffect(GameplayEffectType.Infinite, Array.Empty<GameplayEffectComponent>(), MakeModifier(health, 50f, MakeRequire(tags.Other)));
            ActiveGameplayEffectHandle buffHandle = asc.ApplyGameplayEffectToSelf(healthBuff);

            GameplayEffectAttributeCaptureDefinition captureHealth = new GameplayEffectAttributeCaptureDefinition(health, AttributeCaptureSource.Target, false);
            GameplayEffectAsset speedPlain = MakePersistentEffect(GameplayEffectType.Infinite, Array.Empty<GameplayEffectComponent>(), MakeAttributeBasedModifier(speed, captureHealth, 1f));
            ActiveGameplayEffectHandle plainHandle = asc.ApplyGameplayEffectToSelf(speedPlain);
            float speedWithoutAssetTag = asc.GetAttributeCurrentValue(speed);
            asc.RemoveActiveGameplayEffect(plainHandle);

            AssetTagsGameplayEffectComponent speedAssetTags = MakeAssetTagsComponent(tags.Other);
            GameplayEffectAsset speedTagged = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { speedAssetTags }, MakeAttributeBasedModifier(speed, captureHealth, 1f));
            speedTagged.OnGameplayEffectChanged();
            ActiveGameplayEffectHandle taggedHandle = asc.ApplyGameplayEffectToSelf(speedTagged);
            float speedWithAssetTag = asc.GetAttributeCurrentValue(speed);
            asc.RemoveActiveGameplayEffect(taggedHandle);

            asc.RemoveActiveGameplayEffect(buffHandle);
            check("E-14 캡처 평가(Speed += Health, 버프 Source Require Other): Asset Tag 없음 100, Speed GE에 Asset Tag Other 150", Approx(speedWithoutAssetTag, 100f) && Approx(speedWithAssetTag, 150f));
            check("E-15 정리: Health 100, Speed 0", IsBaseAndCurrent(asc, health, 100f) && Approx(asc.GetAttributeCurrentValue(speed), 0f));

            UnityEngine.Object.DestroyImmediate(ge);
            UnityEngine.Object.DestroyImmediate(instant);
            UnityEngine.Object.DestroyImmediate(healthBuff);
            UnityEngine.Object.DestroyImmediate(speedPlain);
            UnityEngine.Object.DestroyImmediate(speedTagged);
        }

        // ── F. Granted Tags(Target Tags Component) ──
        private static void RunGrantedTagsChecks(AbilitySystemComponent asc, AssetTestTags tags, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;

            TargetTagsGameplayEffectComponent grantOther = MakeTargetTagsComponent(tags.Other);
            GameplayEffectAsset first = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { grantOther }, MakeModifier(health, 0f));
            first.OnGameplayEffectChanged();
            check("F-1 OnGameplayEffectChanged: GetOwner()가 그 GE, GetGrantedTags = {Other}", ReferenceEquals(grantOther.GetOwner(), first) && IsExactly(first.GetGrantedTags(), tags.Other));

            first.OnGameplayEffectChanged();
            check("F-2 OnGameplayEffectChanged 두 번: 중복 없음", IsExactly(first.GetGrantedTags(), tags.Other));

            GameplayEffectSpec spec = asc.MakeOutgoingSpec(first);
            GameplayTagContainer allGranted = new GameplayTagContainer();
            spec.GetAllGrantedTags(allGranted);
            check("F-3 Spec.GetAllGrantedTags = {Other}", IsExactly(allGranted, tags.Other));

            ActiveGameplayEffectHandle firstHandle = asc.ApplyGameplayEffectSpecToSelf(spec);
            check("F-4 Infinite 적용: 대상 소유 태그 Other 1개", asc.GetTagCount(tags.Other) == 1 && asc.HasMatchingGameplayTag(tags.Other));

            // 같은 태그를 주는 두 번째 GE — 개수가 쌓이고, 하나만 제거해도 남는다
            GameplayEffectAsset second = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { MakeTargetTagsComponent(tags.Other) }, MakeModifier(health, 0f));
            second.OnGameplayEffectChanged();
            ActiveGameplayEffectHandle secondHandle = asc.ApplyGameplayEffectToSelf(second);
            int countBoth = asc.GetTagCount(tags.Other);
            asc.RemoveActiveGameplayEffect(firstHandle);
            int countAfterOne = asc.GetTagCount(tags.Other);
            asc.RemoveActiveGameplayEffect(secondHandle);
            check($"F-5 같은 태그를 두 GE가 부여: 2 → 하나 제거 1 → 둘 다 제거 0 (실제 {countBoth} → {countAfterOne} → {asc.GetTagCount(tags.Other)})", countBoth == 2 && countAfterOne == 1 && asc.GetTagCount(tags.Other) == 0);

            GameplayEffectAsset childGrant = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { MakeTargetTagsComponent(tags.Child) }, MakeModifier(health, 0f));
            childGrant.OnGameplayEffectChanged();
            ActiveGameplayEffectHandle childHandle = asc.ApplyGameplayEffectToSelf(childGrant);
            bool parentMatches = asc.HasMatchingGameplayTag(tags.Parent);
            asc.RemoveActiveGameplayEffect(childHandle);
            check("F-6 Asset.Child 부여 → 부모 Asset으로도 매칭, 제거 후 없음", parentMatches && !asc.HasMatchingGameplayTag(tags.Parent));

            GameplayEffectAsset instant = MakeGameplayEffect(GameplayEffectType.Instant, new GameplayEffectComponent[] { MakeTargetTagsComponent(tags.Other) }, MakeModifier(health, 0f));
            instant.OnGameplayEffectChanged();
            asc.ApplyGameplayEffectToSelf(instant);
            check("F-7 Instant는 활성 목록에 남지 않아 태그를 주지 않는다", asc.GetTagCount(tags.Other) == 0);

            GameplayEffectAsset periodic = MakePeriodicEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { MakeTargetTagsComponent(tags.Other) }, MakeModifier(health, 0f));
            periodic.OnGameplayEffectChanged();
            ActiveGameplayEffectHandle periodicHandle = asc.ApplyGameplayEffectToSelf(periodic);
            int periodicCount = asc.GetTagCount(tags.Other);
            asc.RemoveActiveGameplayEffect(periodicHandle);
            check("F-8 주기 GE도 활성인 동안 부여(1) → 제거 0", periodicCount == 1 && asc.GetTagCount(tags.Other) == 0);

            List<string> log = new List<string>();
            RecordingComponent off = new RecordingComponent("F", log) { ShouldBeActive = false };
            GameplayEffectAsset inhibited = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { off, MakeTargetTagsComponent(tags.Other) }, MakeModifier(health, 0f));
            inhibited.OnGameplayEffectChanged();
            ActiveGameplayEffectHandle inhibitedHandle = asc.ApplyGameplayEffectToSelf(inhibited);
            int whileOff = asc.GetTagCount(tags.Other);
            asc.SetActiveGameplayEffectInhibit(inhibitedHandle, false);
            int whileOn = asc.GetTagCount(tags.Other);
            asc.RemoveActiveGameplayEffect(inhibitedHandle);
            check($"F-9 꺼진 채 시작한 GE: 꺼진 동안 0 → 켜면 1 → 제거 0 (실제 {whileOff} → {whileOn} → {asc.GetTagCount(tags.Other)})", whileOff == 0 && whileOn == 1 && asc.GetTagCount(tags.Other) == 0);

            UnityEngine.Object.DestroyImmediate(first);
            UnityEngine.Object.DestroyImmediate(second);
            UnityEngine.Object.DestroyImmediate(childGrant);
            UnityEngine.Object.DestroyImmediate(instant);
            UnityEngine.Object.DestroyImmediate(periodic);
            UnityEngine.Object.DestroyImmediate(inhibited);
        }

        // ── G. Target Tag Requirements ──
        private static void RunTargetTagRequirementsChecks(AbilitySystemComponent asc, AssetTestTags tags, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            var created = new List<GameplayEffectAsset>();

            GameplayEffectAsset MakeRequirementsEffect(GameplayEffectType type, Action<TargetTagRequirementsGameplayEffectComponent> configure, params GameplayEffectComponent[] extra)
            {
                var requirements = new TargetTagRequirementsGameplayEffectComponent();
                configure(requirements);
                var components = new List<GameplayEffectComponent> { requirements };
                components.AddRange(extra);
                GameplayEffectAsset ge = type == GameplayEffectType.Instant
                    ? MakeGameplayEffect(type, components.ToArray(), MakeModifier(health, 30f))
                    : MakePersistentEffect(type, components.ToArray(), MakeModifier(health, 50f));
                ge.OnGameplayEffectChanged();
                created.Add(ge);
                return ge;
            }

            // Application: 적용 순간에만
            GameplayEffectAsset needOther = MakeRequirementsEffect(GameplayEffectType.Instant, c => c.ApplicationTagRequirements.RequireTags.AddTag(tags.Other));
            asc.ApplyGameplayEffectToSelf(needOther);
            bool blockedWithoutTag = IsBaseAndCurrent(asc, health, 100f);
            asc.AddLooseGameplayTag(tags.Other);
            asc.ApplyGameplayEffectToSelf(needOther);
            bool appliedWithTag = IsBaseAndCurrent(asc, health, 130f);
            asc.RemoveLooseGameplayTag(tags.Other);
            SetBase(asc, health, 100f);
            check("G-1 Application Require Other: 태그 없으면 적용 안 됨(100), 있으면 적용(130)", blockedWithoutTag && appliedWithTag);

            GameplayEffectAsset ignoreOther = MakeRequirementsEffect(GameplayEffectType.Infinite, c => c.ApplicationTagRequirements.IgnoreTags.AddTag(tags.Other));
            asc.AddLooseGameplayTag(tags.Other);
            ActiveGameplayEffectHandle ignoredHandle = asc.ApplyGameplayEffectToSelf(ignoreOther);
            asc.RemoveLooseGameplayTag(tags.Other);
            check("G-2 Application Ignore Other: 태그가 있으면 Infinite도 적용 안 됨(Invalid 핸들)", !ignoredHandle.IsValid && Approx(asc.GetAttributeCurrentValue(health), 100f));

            GameplayEffectAsset removalOther = MakeRequirementsEffect(GameplayEffectType.Infinite, c => c.RemovalTagRequirements.RequireTags.AddTag(tags.Other));
            asc.AddLooseGameplayTag(tags.Other);
            ActiveGameplayEffectHandle removalBlocked = asc.ApplyGameplayEffectToSelf(removalOther);
            asc.RemoveLooseGameplayTag(tags.Other);
            check("G-3 Removal 조건을 이미 맞추면 적용도 막힌다", !removalBlocked.IsValid);

            // Ongoing: 적용된 뒤 태그에 따라 켜고 끄기
            GameplayEffectAsset ongoingOther = MakeRequirementsEffect(GameplayEffectType.Infinite, c => c.OngoingTagRequirements.RequireTags.AddTag(tags.Other));
            ActiveGameplayEffectHandle ongoingHandle = asc.ApplyGameplayEffectToSelf(ongoingOther);
            ActiveGameplayEffect ongoingActive = asc.GetActiveGameplayEffect(ongoingHandle);
            bool startsOff = ongoingHandle.IsValid && ongoingActive != null && ongoingActive.IsInhibited && Approx(asc.GetAttributeCurrentValue(health), 100f);
            asc.AddLooseGameplayTag(tags.Other);
            bool turnsOn = !ongoingActive.IsInhibited && Approx(asc.GetAttributeCurrentValue(health), 150f);
            asc.RemoveLooseGameplayTag(tags.Other);
            bool turnsOff = ongoingActive.IsInhibited && Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetActiveGameplayEffect(ongoingHandle) != null;
            check($"G-4 Ongoing Require Other: 태그 없이 적용 → 꺼진 채(100) / 태그 생김 → 켜짐(150) / 태그 없어짐 → 꺼짐(100), 제거되진 않음 ({startsOff}/{turnsOn}/{turnsOff})", startsOff && turnsOn && turnsOff);

            asc.RemoveActiveGameplayEffect(ongoingHandle);
            asc.AddLooseGameplayTag(tags.Other);
            bool noStaleCallback = Approx(asc.GetAttributeCurrentValue(health), 100f) && asc.GetActiveGameplayEffect(ongoingHandle) == null;
            asc.RemoveLooseGameplayTag(tags.Other);
            check("G-5 GE 제거 뒤 구독이 풀려 태그가 바뀌어도 아무 일 없음(예외·효과 없음)", noStaleCallback);

            // Removal: 적용 중 조건을 맞추면 제거
            GameplayEffectAsset removedByChild = MakeRequirementsEffect(GameplayEffectType.Infinite, c => c.RemovalTagRequirements.RequireTags.AddTag(tags.Child));
            ActiveGameplayEffectHandle removedHandle = asc.ApplyGameplayEffectToSelf(removedByChild);
            bool activeBefore = asc.GetActiveGameplayEffect(removedHandle) != null && Approx(asc.GetAttributeCurrentValue(health), 150f);
            asc.AddLooseGameplayTag(tags.Child);
            bool removedAfter = asc.GetActiveGameplayEffect(removedHandle) == null && Approx(asc.GetAttributeCurrentValue(health), 100f);
            asc.RemoveLooseGameplayTag(tags.Child);
            check("G-6 Removal Require Asset.Child: 적용 중(150) → 태그 생김 → 제거(100)", activeBefore && removedAfter);

            // 다른 GE의 Granted Tags로 켜고 끄기(태그 연동 전체 흐름)
            GameplayEffectAsset needsGranted = MakeRequirementsEffect(GameplayEffectType.Infinite, c => c.OngoingTagRequirements.RequireTags.AddTag(tags.Other));
            GameplayEffectAsset grantsOther = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { MakeTargetTagsComponent(tags.Other) }, MakeModifier(health, 0f));
            grantsOther.OnGameplayEffectChanged();
            created.Add(grantsOther);
            ActiveGameplayEffectHandle dependentHandle = asc.ApplyGameplayEffectToSelf(needsGranted);
            ActiveGameplayEffectHandle grantHandle = asc.ApplyGameplayEffectToSelf(grantsOther);
            bool onWithGrant = Approx(asc.GetAttributeCurrentValue(health), 150f);
            asc.RemoveActiveGameplayEffect(grantHandle);
            bool offWithoutGrant = Approx(asc.GetAttributeCurrentValue(health), 100f);
            asc.RemoveActiveGameplayEffect(dependentHandle);
            check("G-7 다른 GE의 Granted Tag로 Ongoing 충족: 부여 GE 적용 → 켜짐(150), 부여 GE 제거 → 꺼짐(100)", onWithGrant && offWithoutGrant);

            // 질의(TagQuery)에 나오는 태그도 구독한다
            GameplayEffectAsset queryOngoing = MakeRequirementsEffect(GameplayEffectType.Infinite, c => SetPrivateField(c.OngoingTagRequirements, "_tagQuery", GameplayTagQuery.MakeQueryMatchAnyTags(new GameplayTagContainer(tags.Other))));
            ActiveGameplayEffectHandle queryHandle = asc.ApplyGameplayEffectToSelf(queryOngoing);
            bool queryOff = Approx(asc.GetAttributeCurrentValue(health), 100f);
            asc.AddLooseGameplayTag(tags.Other);
            bool queryOn = Approx(asc.GetAttributeCurrentValue(health), 150f);
            asc.RemoveLooseGameplayTag(tags.Other);
            asc.RemoveActiveGameplayEffect(queryHandle);
            check("G-8 Ongoing TagQuery(Other 중 하나): 꺼진 채(100) → 태그 생김 → 켜짐(150)", queryOff && queryOn);

            check("G-9 정리: Health 100, Other·Asset.Child 태그 0", IsBaseAndCurrent(asc, health, 100f) && asc.GetTagCount(tags.Other) == 0 && asc.GetTagCount(tags.Child) == 0);

            foreach (GameplayEffectAsset ge in created)
            {
                UnityEngine.Object.DestroyImmediate(ge);
            }
        }

        // ── H. GameplayEffectQuery·ASC 질의 API ──
        private static void RunEffectQueryChecks(AbilitySystemComponent asc, AssetTestTags tags, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            var child = new GameplayTagContainer(tags.Child);
            var parent = new GameplayTagContainer(tags.Parent);
            var other = new GameplayTagContainer(tags.Other);

            check("H-1 빈 질의는 IsEmpty, 태그 질의는 아니다", new GameplayEffectQuery().IsEmpty() && !GameplayEffectQuery.MakeQueryMatchAnyEffectTags(child).IsEmpty());

            // A: Asset Tag Child, Health +10 / B: Granted Tag Other, Health +20 / C: Duration 100초, Speed +5
            GameplayEffectAsset geA = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { MakeAssetTagsComponent(tags.Child) }, MakeModifier(health, 10f));
            GameplayEffectAsset geB = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { MakeTargetTagsComponent(tags.Other) }, MakeModifier(health, 20f));
            GameplayEffectAsset geC = MakePersistentEffect(GameplayEffectType.Duration, Array.Empty<GameplayEffectComponent>(), MakeModifier(speed, 5f));
            geA.OnGameplayEffectChanged();
            geB.OnGameplayEffectChanged();
            geC.OnGameplayEffectChanged();

            ActiveGameplayEffectHandle handleA = asc.ApplyGameplayEffectToSelf(geA);
            ActiveGameplayEffectHandle handleB = asc.ApplyGameplayEffectToSelf(geB);
            ActiveGameplayEffectHandle handleC = asc.ApplyGameplayEffectToSelf(geC);

            check("H-2 MatchAnyEffectTags{Child} = A", IsHandles(asc.GetActiveEffects(GameplayEffectQuery.MakeQueryMatchAnyEffectTags(child)), handleA));
            check("H-3 MatchAnyEffectTags{Asset(부모)} = A(자식 태그를 가진 GE도 맞는다)", IsHandles(asc.GetActiveEffects(GameplayEffectQuery.MakeQueryMatchAnyEffectTags(parent)), handleA));
            check("H-4 Effect 태그는 Granted를 안 본다: MatchAnyEffectTags{Other} = 없음", IsHandles(asc.GetActiveEffects(GameplayEffectQuery.MakeQueryMatchAnyEffectTags(other))));
            check("H-5 Owning 태그는 Asset+Granted: {Other} = B, {Child} = A", IsHandles(asc.GetActiveEffects(GameplayEffectQuery.MakeQueryMatchAnyOwningTags(other)), handleB) && IsHandles(asc.GetActiveEffects(GameplayEffectQuery.MakeQueryMatchAnyOwningTags(child)), handleA));
            check("H-6 MatchNoEffectTags{Child} = B, C", IsHandles(asc.GetActiveEffects(GameplayEffectQuery.MakeQueryMatchNoEffectTags(child)), handleB, handleC));
            check("H-7 GetActiveEffectsWithAllTags{Child} = A", IsHandles(asc.GetActiveEffectsWithAllTags(child), handleA));
            check("H-8 Asset Tags는 시전자 Spec 태그로도 들어가 MatchAnySourceSpecTags{Child} = A", IsHandles(asc.GetActiveEffects(GameplayEffectQuery.MakeQueryMatchAnySourceSpecTags(child)), handleA));
            check("H-9 ModifyingAttribute Speed = C", IsHandles(asc.GetActiveEffects(new GameplayEffectQuery { ModifyingAttribute = new GameplayAttribute(speed) }), handleC));
            check("H-10 EffectDefinition B = B", IsHandles(asc.GetActiveEffects(new GameplayEffectQuery { EffectDefinition = geB }), handleB));

            var ignoreQuery = new GameplayEffectQuery { EffectDefinition = geB };
            ignoreQuery.IgnoreHandles.Add(handleB);
            check("H-11 IgnoreHandles에 든 핸들은 다른 조건을 맞춰도 빠진다", IsHandles(asc.GetActiveEffects(ignoreQuery)));

            var customQuery = new GameplayEffectQuery { CustomMatchDelegate = effect => effect.Handle.Equals(handleC) };
            check("H-12 CustomMatchDelegate만 채운 질의: 비어 있지 않고 C만 고른다", !customQuery.IsEmpty() && IsHandles(asc.GetActiveEffects(customQuery), handleC));

            GameplayEffectQuery ownsOther = GameplayEffectQuery.MakeQueryMatchAnyOwningTags(other);
            bool countBefore = asc.GetAggregatedStackCount(ownsOther) == 1;
            asc.SetActiveGameplayEffectInhibit(handleB, true);
            bool countInhibited = asc.GetAggregatedStackCount(ownsOther) == 0 && IsHandles(asc.GetActiveEffects(new GameplayEffectQuery { EffectDefinition = geB }), handleB);
            asc.SetActiveGameplayEffectInhibit(handleB, false);
            check("H-13 GetAggregatedStackCount: 켜진 GE만 센다(B 1 → 끄면 0, 조회엔 남음)", countBefore && countInhibited);

            var queryA = new GameplayEffectQuery { EffectDefinition = geA };
            var queryC = new GameplayEffectQuery { EffectDefinition = geC };
            List<float> durationsC = asc.GetActiveEffectsDuration(queryC);
            List<float> remainingC = asc.GetActiveEffectsTimeRemaining(queryC);
            List<float> durationsA = asc.GetActiveEffectsDuration(queryA);
            List<float> remainingA = asc.GetActiveEffectsTimeRemaining(queryA);
            check("H-14 지속시간·남은 시간: C = 100·100, 끝 없는 A = -1·-1", durationsC.Count == 1 && Approx(durationsC[0], 100f) && remainingC.Count == 1 && Approx(remainingC[0], 100f) && durationsA.Count == 1 && Approx(durationsA[0], GameplayEffectConstants.InfiniteDuration) && remainingA.Count == 1 && Approx(remainingA[0], GameplayEffectConstants.InfiniteDuration));

            bool foundC = asc.GetActiveEffectsEndTimeAndDuration(queryC, out double endTimeC, out float durationC);
            var queryAOrC = new GameplayEffectQuery { CustomMatchDelegate = effect => effect.Handle.Equals(handleA) || effect.Handle.Equals(handleC) };
            bool foundAOrC = asc.GetActiveEffectsEndTimeAndDuration(queryAOrC, out double endTimeAOrC, out float durationAOrC);
            bool foundNone = asc.GetActiveEffectsEndTimeAndDuration(GameplayEffectQuery.MakeQueryMatchAnyEffectTags(other), out _, out _);
            check("H-15 끝나는 시각: C = 지금+100, 끝 없는 A가 섞이면 -1, 맞는 GE가 없으면 false", foundC && Approx(endTimeC, GetContainer(asc).GetWorldTime() + 100f) && Approx(durationC, 100f) && foundAOrC && Approx(endTimeAOrC, GameplayEffectConstants.InfiniteDuration) && Approx(durationAOrC, GameplayEffectConstants.InfiniteDuration) && !foundNone);

            asc.SetActiveGameplayEffectLevelUsingQuery(queryA, 3f);
            ActiveGameplayEffect activeA = asc.GetActiveGameplayEffect(handleA);
            ActiveGameplayEffect activeB = asc.GetActiveGameplayEffect(handleB);
            check("H-16 SetActiveGameplayEffectLevelUsingQuery: A만 레벨 3, Health 130 그대로(고정 magnitude)", Approx(activeA.Spec.Level, 3f) && Approx(activeB.Spec.Level, 1f) && Approx(asc.GetAttributeCurrentValue(health), 130f));

            int removedA = asc.RemoveActiveEffectsWithTags(child);
            check("H-17 RemoveActiveEffectsWithTags{Child}: 1개, A 제거, Health 120", removedA == 1 && asc.GetActiveGameplayEffect(handleA) == null && Approx(asc.GetAttributeCurrentValue(health), 120f));

            int removedNone = asc.RemoveActiveEffectsWithTags(child);
            check("H-18 맞는 GE가 없으면 0", removedNone == 0);

            int removedB = asc.RemoveActiveEffectsWithGrantedTags(other);
            check("H-19 RemoveActiveEffectsWithGrantedTags{Other}: 1개, B 제거, Other 태그 0, Health 100", removedB == 1 && asc.GetActiveGameplayEffect(handleB) == null && asc.GetTagCount(tags.Other) == 0 && Approx(asc.GetAttributeCurrentValue(health), 100f));

            int removedC = asc.RemoveActiveEffects(queryC);
            check("H-20 RemoveActiveEffects(정의 C): 1개, Speed 0", removedC == 1 && asc.GetActiveGameplayEffect(handleC) == null && Approx(asc.GetAttributeCurrentValue(speed), 0f));

            // 제거가 태그 변화로 다른 GE 제거를 부르는 경우: X가 주는 Other가 사라지면 Y가 Removal 조건(Other 없음)을 맞춰 스스로 빠진다
            GameplayEffectAsset geX = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { MakeAssetTagsComponent(tags.Child), MakeTargetTagsComponent(tags.Other) }, MakeModifier(health, 10f));
            var removalRequirements = new TargetTagRequirementsGameplayEffectComponent();
            GameplayTagContainer removalIgnoreTags = removalRequirements.RemovalTagRequirements.IgnoreTags;
            removalIgnoreTags.AddTag(tags.Other);
            GameplayEffectAsset geY = MakePersistentEffect(GameplayEffectType.Infinite, new GameplayEffectComponent[] { MakeAssetTagsComponent(tags.Child), removalRequirements }, MakeModifier(health, 20f));
            geX.OnGameplayEffectChanged();
            geY.OnGameplayEffectChanged();
            ActiveGameplayEffectHandle handleX = asc.ApplyGameplayEffectToSelf(geX);
            ActiveGameplayEffectHandle handleY = asc.ApplyGameplayEffectToSelf(geY);
            bool bothApplied = handleX.IsValid && handleY.IsValid && Approx(asc.GetAttributeCurrentValue(health), 130f);
            int removedXY = asc.RemoveActiveEffectsWithTags(child);
            check("H-21 연쇄 제거 중에도 예외 없이 둘 다 빠지고 Health 100", bothApplied && removedXY >= 1 && asc.GetActiveGameplayEffect(handleX) == null && asc.GetActiveGameplayEffect(handleY) == null && Approx(asc.GetAttributeCurrentValue(health), 100f));

            UnityEngine.Object.DestroyImmediate(geA);
            UnityEngine.Object.DestroyImmediate(geB);
            UnityEngine.Object.DestroyImmediate(geC);
            UnityEngine.Object.DestroyImmediate(geX);
            UnityEngine.Object.DestroyImmediate(geY);
        }

        // ── I. Remove Other Component ──
        private static void RunRemoveOtherChecks(AbilitySystemComponent asc, AssetTestTags tags, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            var child = new GameplayTagContainer(tags.Child);
            var created = new List<GameplayEffectAsset>();

            GameplayEffectAsset MakeEffect(GameplayEffectType type, float magnitude, params GameplayEffectComponent[] components)
            {
                GameplayEffectAsset ge = type == GameplayEffectType.Instant ? MakeGameplayEffect(type, components, MakeModifier(health, magnitude)) : MakePersistentEffect(type, components, MakeModifier(health, magnitude));
                ge.OnGameplayEffectChanged();
                created.Add(ge);
                return ge;
            }

            RemoveOtherGameplayEffectComponent MakeRemoveOther(params GameplayEffectQuery[] queries)
            {
                var component = new RemoveOtherGameplayEffectComponent();
                SetPrivateField(component, "_removeGameplayEffectQueries", new List<GameplayEffectQuery>(queries));
                return component;
            }

            // 자기도 Child를 가진 정화 GE — 자기를 지우면 안 된다
            GameplayEffectAsset debuff = MakeEffect(GameplayEffectType.Infinite, 10f, MakeAssetTagsComponent(tags.Child));
            GameplayEffectQuery removeChild = GameplayEffectQuery.MakeQueryMatchAnyEffectTags(child);
            GameplayEffectAsset cleanse = MakeEffect(GameplayEffectType.Infinite, 1f, MakeAssetTagsComponent(tags.Child), MakeRemoveOther(removeChild));

            ActiveGameplayEffectHandle debuffHandle = asc.ApplyGameplayEffectToSelf(debuff);
            ActiveGameplayEffectHandle cleanseHandle = asc.ApplyGameplayEffectToSelf(cleanse);
            check("I-1 적용되면 질의에 맞는 다른 GE를 지우고 자기는 남는다(Health 101)", asc.GetActiveGameplayEffect(debuffHandle) == null && asc.GetActiveGameplayEffect(cleanseHandle) != null && Approx(asc.GetAttributeCurrentValue(health), 101f));
            check("I-2 에셋의 질의는 고치지 않는다(IgnoreHandles 비어 있음)", removeChild.IgnoreHandles.Count == 0);

            ActiveGameplayEffectHandle cleanseHandle2 = asc.ApplyGameplayEffectToSelf(cleanse);
            check("I-3 같은 GE가 다시 적용돼도 먼저 걸린 같은 GE는 지우지 않는다", asc.GetActiveGameplayEffect(cleanseHandle) != null && asc.GetActiveGameplayEffect(cleanseHandle2) != null);
            asc.RemoveActiveGameplayEffect(cleanseHandle);
            asc.RemoveActiveGameplayEffect(cleanseHandle2);

            // UE는 둘째 질의부터 자기 제외가 빠진다 — 우리는 모든 질의에 건다
            GameplayEffectAsset cleanseTwoQueries = MakeEffect(GameplayEffectType.Infinite, 1f, MakeAssetTagsComponent(tags.Child), MakeRemoveOther(GameplayEffectQuery.MakeQueryMatchAnyEffectTags(child), GameplayEffectQuery.MakeQueryMatchAnyEffectTags(child)));
            debuffHandle = asc.ApplyGameplayEffectToSelf(debuff);
            ActiveGameplayEffectHandle twoQueriesHandle = asc.ApplyGameplayEffectToSelf(cleanseTwoQueries);
            check("I-4 질의가 둘이어도 자기는 남고 대상은 지운다", asc.GetActiveGameplayEffect(twoQueriesHandle) != null && asc.GetActiveGameplayEffect(debuffHandle) == null);
            asc.RemoveActiveGameplayEffect(twoQueriesHandle);

            GameplayEffectAsset emptyQuery = MakeEffect(GameplayEffectType.Infinite, 1f, MakeRemoveOther(new GameplayEffectQuery()));
            debuffHandle = asc.ApplyGameplayEffectToSelf(debuff);
            ActiveGameplayEffectHandle emptyHandle = asc.ApplyGameplayEffectToSelf(emptyQuery);
            check("I-5 빈 질의는 건너뛴다(아무것도 지우지 않음)", asc.GetActiveGameplayEffect(debuffHandle) != null && asc.GetActiveGameplayEffect(emptyHandle) != null);
            asc.RemoveActiveGameplayEffect(emptyHandle);

            GameplayEffectAsset instantCleanse = MakeEffect(GameplayEffectType.Instant, 5f, MakeRemoveOther(GameplayEffectQuery.MakeQueryMatchAnyEffectTags(child)));
            asc.ApplyGameplayEffectToSelf(instantCleanse);
            check("I-6 Instant GE도 적용되면 지운다(Debuff 제거, Base 105)", asc.GetActiveGameplayEffect(debuffHandle) == null && IsBaseAndCurrent(asc, health, 105f));

            SetBase(asc, health, 100f);
            check("I-7 정리: Health 100, 활성 GE 0", IsBaseAndCurrent(asc, health, 100f) && GetContainer(asc).ActiveGameplayEffects.Count == 0);

            foreach (GameplayEffectAsset ge in created)
            {
                UnityEngine.Object.DestroyImmediate(ge);
            }
        }

        // ── 헬퍼 ──

        // 핸들 목록이 정확히 이것들인지(순서 무관)
        private static bool IsHandles(List<ActiveGameplayEffectHandle> actual, params ActiveGameplayEffectHandle[] expected)
        {
            if (actual.Count != expected.Length)
            {
                return false;
            }

            foreach (ActiveGameplayEffectHandle handle in expected)
            {
                if (!actual.Contains(handle))
                {
                    return false;
                }
            }

            return true;
        }

        private static TargetTagsGameplayEffectComponent MakeTargetTagsComponent(params GameplayTag[] tags)
        {
            TargetTagsGameplayEffectComponent component = new TargetTagsGameplayEffectComponent();
            InheritedTagContainer grantedTags = component.GetConfiguredTargetTagChanges();
            foreach (GameplayTag tag in tags)
            {
                grantedTags.AddTag(tag);
            }

            return component;
        }

        private static AssetTagsGameplayEffectComponent MakeAssetTagsComponent(params GameplayTag[] tags)
        {
            AssetTagsGameplayEffectComponent component = new AssetTagsGameplayEffectComponent();
            InheritedTagContainer assetTags = component.GetConfiguredAssetTagChanges();
            foreach (GameplayTag tag in tags)
            {
                assetTags.AddTag(tag);
            }

            return component;
        }

        private static GameplayTagRequirements MakeRequire(GameplayTag tag)
        {
            GameplayTagRequirements requirements = new GameplayTagRequirements();
            GameplayTagContainer requireTags = requirements.RequireTags;
            requireTags.AddTag(tag);
            return requirements;
        }

        // 명시 태그가 정확히 이것들뿐인지(부모 태그는 세지 않는다)
        private static bool IsExactly(GameplayTagContainer container, params GameplayTag[] expected)
        {
            if (container.Num() != expected.Length)
            {
                return false;
            }

            foreach (GameplayTag tag in expected)
            {
                if (!container.HasTagExact(tag))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsLog(List<string> log, params string[] expected)
        {
            if (log.Count != expected.Length)
            {
                return false;
            }

            for (int i = 0; i < expected.Length; i++)
            {
                if (log[i] != expected[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static bool AllSame(List<ActiveGameplayEffectsContainer> containers, ActiveGameplayEffectsContainer expected)
        {
            foreach (ActiveGameplayEffectsContainer container in containers)
            {
                if (!ReferenceEquals(container, expected))
                {
                    return false;
                }
            }

            return containers.Count > 0;
        }

        private static bool IsCurrentAndTag(AbilitySystemComponent asc, GameplayAttributeHandle handle, float expectedCurrent, GameplayTag tag, int expectedTagCount)
        {
            return Approx(asc.GetAttributeCurrentValue(handle), expectedCurrent) && asc.GetTagCount(tag) == expectedTagCount;
        }

        private static bool IsBaseAndCurrent(AbilitySystemComponent asc, GameplayAttributeHandle handle, float expected)
        {
            return Approx(asc.GetAttributeBaseValue(handle), expected) && Approx(asc.GetAttributeCurrentValue(handle), expected);
        }

        private static bool Approx(float a, float b)
        {
            return Mathf.Abs(a - b) < Eps;
        }

        private static bool Approx(double a, double b)
        {
            return Math.Abs(a - b) < Eps;
        }

        // Granted Tags Component가 아직 없어 그 Component가 채울 GE 캐시에 직접 넣는다. 캐시는 OnGameplayEffectChanged에서 다시 만들어지므로 그 뒤에 부르면 사라진다
        private static void GrantTag(GameplayEffectAsset ge, GameplayTag tag)
        {
            GameplayTagContainer grantedTags = ge.GetGrantedTags();
            grantedTags.AddTag(tag);
        }

        private static GameplayEffectAsset MakeGameplayEffect(GameplayEffectType type, GameplayEffectComponent[] components, params GameplayModifier[] modifiers)
        {
            GameplayEffectAsset ge = ScriptableObject.CreateInstance<GameplayEffectAsset>();
            SetPrivateField(ge, "_type", type);
            SetPrivateField(ge, "_modifiers", new List<GameplayModifier>(modifiers));
            SetPrivateField(ge, "_gameplayEffectComponents", new List<GameplayEffectComponent>(components));
            return ge;
        }

        // Duration은 시간이 남아 있어야 Tick 중에 만료되지 않는다
        private static GameplayEffectAsset MakePersistentEffect(GameplayEffectType type, GameplayEffectComponent[] components, GameplayModifier modifier)
        {
            GameplayEffectAsset ge = MakeGameplayEffect(type, components, modifier);
            SetPrivateField(ge, "_durationMagnitude", MakeScalableMagnitude(100f));
            return ge;
        }

        private static GameplayEffectAsset MakePeriodicEffect(GameplayEffectType type, GameplayEffectComponent[] components, GameplayModifier modifier)
        {
            GameplayEffectAsset ge = MakePersistentEffect(type, components, modifier);
            SetPrivateField(ge, "_period", new ScalableFloat(1f));
            SetPrivateField(ge, "_executePeriodicEffectOnApplication", true);
            return ge;
        }

        private static GameplayModifier MakeModifier(GameplayAttributeHandle handle, float magnitude, GameplayTagRequirements sourceTags = null)
        {
            object boxed = default(GameplayModifier);
            SetPrivateField(boxed, "_attribute", new GameplayAttribute(handle));
            SetPrivateField(boxed, "_operation", GameplayModifierOperation.AddBase);
            SetPrivateField(boxed, "_modifierMagnitude", MakeScalableMagnitude(magnitude));
            if (sourceTags != null)
            {
                SetPrivateField(boxed, "_sourceTags", sourceTags);
            }

            return (GameplayModifier)boxed;
        }

        private static GameplayModifier MakeAttributeBasedModifier(GameplayAttributeHandle target, GameplayEffectAttributeCaptureDefinition captureDef, float coefficient)
        {
            object boxed = default(GameplayModifier);
            SetPrivateField(boxed, "_attribute", new GameplayAttribute(target));
            SetPrivateField(boxed, "_operation", GameplayModifierOperation.AddBase);
            SetPrivateField(boxed, "_modifierMagnitude", MakeAttributeBasedMagnitude(captureDef, coefficient));
            return (GameplayModifier)boxed;
        }

        private static GameplayModifier MakeSetByCallerModifier(GameplayAttributeHandle handle, GameplayTag dataTag)
        {
            object boxed = default(GameplayModifier);
            SetPrivateField(boxed, "_attribute", new GameplayAttribute(handle));
            SetPrivateField(boxed, "_operation", GameplayModifierOperation.AddBase);
            SetPrivateField(boxed, "_modifierMagnitude", MakeSetByCallerMagnitude(dataTag));
            return (GameplayModifier)boxed;
        }

        private static GameplayEffectModifierMagnitude MakeScalableMagnitude(float value)
        {
            object magnitudeBoxed = default(GameplayEffectModifierMagnitude);
            SetPrivateField(magnitudeBoxed, "_magnitudeCalculationType", MagnitudeCalculationType.ScalableFloat);
            SetPrivateField(magnitudeBoxed, "_scalableFloatMagnitude", new ScalableFloat(value));
            return (GameplayEffectModifierMagnitude)magnitudeBoxed;
        }

        // 캡처값(CurrentValue) × coefficient
        private static GameplayEffectModifierMagnitude MakeAttributeBasedMagnitude(GameplayEffectAttributeCaptureDefinition captureDef, float coefficient)
        {
            AttributeBasedFloat attributeBased = new AttributeBasedFloat();
            SetPrivateField(attributeBased, "_backingAttribute", captureDef);
            SetPrivateField(attributeBased, "_captureValueType", AttributeCaptureValueType.CurrentValue);
            SetPrivateField(attributeBased, "_coefficient", new ScalableFloat(coefficient));

            object magnitudeBoxed = default(GameplayEffectModifierMagnitude);
            SetPrivateField(magnitudeBoxed, "_magnitudeCalculationType", MagnitudeCalculationType.AttributeBased);
            SetPrivateField(magnitudeBoxed, "_attributeBasedMagnitude", attributeBased);
            return (GameplayEffectModifierMagnitude)magnitudeBoxed;
        }

        private static GameplayEffectModifierMagnitude MakeSetByCallerMagnitude(GameplayTag dataTag)
        {
            object setByCallerBoxed = default(SetByCallerFloat);
            SetPrivateField(setByCallerBoxed, "_dataTag", dataTag);

            object magnitudeBoxed = default(GameplayEffectModifierMagnitude);
            SetPrivateField(magnitudeBoxed, "_magnitudeCalculationType", MagnitudeCalculationType.SetByCaller);
            SetPrivateField(magnitudeBoxed, "_setByCallerMagnitude", (SetByCallerFloat)setByCallerBoxed);
            return (GameplayEffectModifierMagnitude)magnitudeBoxed;
        }

        private static GameplayModifier WithOperation(GameplayModifier modifier, GameplayModifierOperation operation)
        {
            object boxed = modifier;
            SetPrivateField(boxed, "_operation", operation);
            return (GameplayModifier)boxed;
        }

        private static void AddCharacterSet(AbilitySystemComponent asc, float health)
        {
            CharacterAttributeSet attributeSet = asc.AddSet<CharacterAttributeSet>();
            attributeSet.Health = new AttributeData(health, health);
        }

        private static void SetBase(AbilitySystemComponent asc, GameplayAttributeHandle handle, float value)
        {
            asc.SetAttributeBaseValue(handle, value);
        }

        private static ActiveGameplayEffectsContainer GetContainer(AbilitySystemComponent asc)
        {
            FieldInfo containerField = typeof(AbilitySystemComponent).GetField("_activeGameplayEffectsContainer", NonPublicInstance);
            return (ActiveGameplayEffectsContainer)containerField.GetValue(asc);
        }

        // 에디터에선 Time.time이 흐르지 않아, 컨테이너 시계를 지금 시각 + seconds로 바꿔 끼우고 Tick한다.
        // 주기 실행·만료는 경계 시각을 넘어야 일어나므로(UE 타이머와 같음) 경계를 확인할 땐 경계보다 조금 더 옮긴다.
        private static void AdvanceTime(ActiveGameplayEffectsContainer container, float seconds)
        {
            double worldTime = container.GetWorldTime() + seconds;
            Func<double> worldTimeSource = () => worldTime;
            typeof(ActiveGameplayEffectsContainer).GetMethod("SetWorldTimeSource", NonPublicInstance).Invoke(container, new object[] { worldTimeSource });
            container.Tick();
        }

        // 시계를 정해진 시각으로 맞추고 Tick — 시각을 더해 가면 생기는 부동소수 오차 없이 경계 시각에 정확히 놓을 때 쓴다.
        private static void SetTime(ActiveGameplayEffectsContainer container, double worldTime)
        {
            Func<double> worldTimeSource = () => worldTime;
            typeof(ActiveGameplayEffectsContainer).GetMethod("SetWorldTimeSource", NonPublicInstance).Invoke(container, new object[] { worldTimeSource });
            container.Tick();
        }

        private static void SetPrivateField(object target, string name, object value)
        {
            FieldInfo field = target.GetType().GetField(name, NonPublicInstance);
            if (field == null)
            {
                throw new InvalidOperationException($"필드 '{name}'을 {target.GetType().Name}에서 찾지 못함.");
            }

            field.SetValue(target, value);
        }

        private static void EnsureInitialized(AbilitySystemComponent asc)
        {
            FieldInfo containerField = typeof(AbilitySystemComponent).GetField("_activeGameplayEffectsContainer", NonPublicInstance);
            if (containerField != null && containerField.GetValue(asc) == null)
            {
                typeof(AbilitySystemComponent).GetMethod("Awake", NonPublicInstance)?.Invoke(asc, null);
            }
        }
    }
}
