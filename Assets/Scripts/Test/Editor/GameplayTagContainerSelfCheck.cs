using System;
using System.Reflection;
using Core.AbilitySystem.Effect;
using Core.AbilitySystem.Tag;
using UnityEditor;
using UnityEngine;

namespace Test.Editor
{
    // 클릭 한 번으로 태그 컨테이너 매칭·필터와 읽기 전용 뷰(IReadOnlyGameplayTagContainer) 인자를 검증하는 에디터 전용 셀프체크(Play 모드 불필요).
    // T-1 매칭 결정 테이블 / T-2 자기 자신 / T-3 Filter / T-4 단일 태그 MatchesAny / T-5 질의 / T-6 요구 조건 / T-7 집계기 캐시
    // 케이스 표는 dev-docs/local/test/gameplay-effect/qa-2026-12-06-mmc-helper-readonly-tags.md.
    public static class GameplayTagContainerSelfCheck
    {
        [NativeTag] private static readonly NativeGameplayTag ParentTag = new("Test.TagContainer.Parent");
        [NativeTag] private static readonly NativeGameplayTag ChildTag = new("Test.TagContainer.Parent.Child");
        [NativeTag] private static readonly NativeGameplayTag OtherTag = new("Test.TagContainer.Other");

        [MenuItem("Tools/Ability System/Run Tag Container Self-Check")]
        public static void Run()
        {
            int passed = 0;
            int failed = 0;

            void Check(string label, bool condition)
            {
                if (condition)
                {
                    passed++;
                    Debug.Log($"[TagContainer PASS] {label}");
                }
                else
                {
                    failed++;
                    Debug.LogError($"[TagContainer FAIL] {label}");
                }
            }

            GameplayTag parent = ParentTag.GetTag();
            GameplayTag child = ChildTag.GetTag();
            GameplayTag other = OtherTag.GetTag();
            Check("0-1 테스트 태그 3개 유효", parent.IsValid() && child.IsValid() && other.IsValid());
            if (!parent.IsValid() || !child.IsValid() || !other.IsValid())
            {
                Debug.LogError($"[TagContainer Self-Check] 테스트 태그 준비 실패로 중단 — passed {passed} / failed {failed}");
                return;
            }

            try
            {
                RunMatchingChecks(parent, child, other, Check);
                RunSelfChecks(child, Check);
                RunFilterChecks(parent, child, other, Check);
                RunSingleTagChecks(parent, child, Check);
                RunQueryChecks(parent, child, other, Check);
                RunRequirementsChecks(parent, child, other, Check);
                RunAggregatorChecks(child, other, Check);
            }
            catch (Exception e)
            {
                Check($"검사 중 예외: {e.GetType().Name} — {e.Message}\n{e.StackTrace}", false);
            }

            Debug.Log($"[TagContainer Self-Check] passed {passed} / failed {failed}");
        }

        // ── T-1. 매칭 결정 테이블: 대상을 구체 타입과 읽기 전용 뷰로 각각 넘긴다 ──
        private static void RunMatchingChecks(GameplayTag parent, GameplayTag child, GameplayTag other, Action<string, bool> check)
        {
            GameplayTagContainer x = Make(child);

            CheckMatching("T-1a 대상 {P}(부모만)", x, Make(parent), true, false, true, false, check);
            CheckMatching("T-1b 대상 {C}(같은 태그)", x, Make(child), true, true, true, true, check);
            CheckMatching("T-1c 대상 {O}(무관)", x, Make(other), false, false, false, false, check);
            CheckMatching("T-1d 대상 {C,O}(일부만)", x, Make(child, other), true, true, false, false, check);
            CheckMatching("T-1e 대상 {}(빈 대상)", x, new GameplayTagContainer(), false, false, true, true, check);
        }

        private static void CheckMatching(string label, GameplayTagContainer x, GameplayTagContainer target, bool any, bool anyExact, bool all, bool allExact, Action<string, bool> check)
        {
            IReadOnlyGameplayTagContainer view = target;

            bool concrete = x.HasAny(target) == any && x.HasAnyExact(target) == anyExact && x.HasAll(target) == all && x.HasAllExact(target) == allExact;
            bool readOnly = x.HasAny(view) == any && x.HasAnyExact(view) == anyExact && x.HasAll(view) == all && x.HasAllExact(view) == allExact;

            IReadOnlyGameplayTagContainer xView = x;
            bool readOnlyReceiver = xView.HasAny(view) == any && xView.HasAnyExact(view) == anyExact && xView.HasAll(view) == all && xView.HasAllExact(view) == allExact;

            check($"{label} → HasAny {any}·HasAnyExact {anyExact}·HasAll {all}·HasAllExact {allExact} (구체 {concrete}, 뷰 인자 {readOnly}, 뷰 수신 {readOnlyReceiver})", concrete && readOnly && readOnlyReceiver);
        }

        // ── T-2. 자기 자신을 인자로 ──
        private static void RunSelfChecks(GameplayTag child, Action<string, bool> check)
        {
            GameplayTagContainer x = Make(child);
            IReadOnlyGameplayTagContainer xView = x;
            var copy = new GameplayTagContainer(x);

            check("T-2 X.HasAll(X)·HasAllExact(X)·HasAny(X) → true, 복사본과 Equals → true", x.HasAll(xView) && x.HasAllExact(xView) && x.HasAny(xView) && x.Equals(copy));
        }

        // ── T-3. Filter / FilterExact ──
        private static void RunFilterChecks(GameplayTag parent, GameplayTag child, GameplayTag other, Action<string, bool> check)
        {
            GameplayTagContainer y = Make(child, other);
            IReadOnlyGameplayTagContainer parentView = Make(parent);
            IReadOnlyGameplayTagContainer childView = Make(child);
            IReadOnlyGameplayTagContainer emptyView = new GameplayTagContainer();

            GameplayTagContainer filtered = y.Filter(parentView);
            check($"T-3a {{C,O}}.Filter({{P}}) → {{C}} (실제 {filtered})", IsExactly(filtered, child));

            GameplayTagContainer exactByParent = y.FilterExact(parentView);
            check($"T-3b {{C,O}}.FilterExact({{P}}) → {{}} (실제 {exactByParent})", exactByParent.IsEmpty());

            GameplayTagContainer exactByChild = y.FilterExact(childView);
            check($"T-3c {{C,O}}.FilterExact({{C}}) → {{C}} (실제 {exactByChild})", IsExactly(exactByChild, child));

            GameplayTagContainer byEmpty = y.Filter(emptyView);
            check($"T-3d {{C,O}}.Filter({{}}) → {{}} (실제 {byEmpty})", byEmpty.IsEmpty());
        }

        // ── T-4. 단일 태그 MatchesAny / MatchesAnyExact ──
        private static void RunSingleTagChecks(GameplayTag parent, GameplayTag child, Action<string, bool> check)
        {
            IReadOnlyGameplayTagContainer parentView = Make(parent);
            IReadOnlyGameplayTagContainer childView = Make(child);
            IReadOnlyGameplayTagContainer emptyView = new GameplayTagContainer();

            check("T-4a C.MatchesAny({P}) → true (자식은 부모와 매칭)", child.MatchesAny(parentView));
            check("T-4b P.MatchesAny({C}) → false (부모는 자식과 매칭 안 됨)", !parent.MatchesAny(childView));
            check("T-4c C.MatchesAnyExact({C}) → true", child.MatchesAnyExact(childView));
            check("T-4d C.MatchesAnyExact({}) → false", !child.MatchesAnyExact(emptyView));
        }

        // ── T-5. 질의 Matches에 읽기 전용 뷰 ──
        private static void RunQueryChecks(GameplayTag parent, GameplayTag child, GameplayTag other, Action<string, bool> check)
        {
            IReadOnlyGameplayTagContainer xView = Make(child);

            GameplayTagQuery matchAnyParent = GameplayTagQuery.MakeQueryMatchAnyTags(Make(parent));
            GameplayTagQuery matchAllChildOther = GameplayTagQuery.MakeQueryMatchAllTags(Make(child, other));
            GameplayTagQuery matchNoOther = GameplayTagQuery.MakeQueryMatchNoTags(Make(other));

            check("T-5a AnyTags{P}.Matches(view{C}) → true", matchAnyParent.Matches(xView));
            check("T-5b AllTags{C,O}.Matches(view{C}) → false", !matchAllChildOther.Matches(xView));
            check("T-5c NoTags{O}.Matches(view{C}) → true", matchNoOther.Matches(xView));
        }

        // ── T-6. 요구 조건 판정에 읽기 전용 뷰 ──
        private static void RunRequirementsChecks(GameplayTag parent, GameplayTag child, GameplayTag other, Action<string, bool> check)
        {
            var requirements = new GameplayTagRequirements();
            GameplayTagContainer requireTags = requirements.RequireTags;
            GameplayTagContainer ignoreTags = requirements.IgnoreTags;
            requireTags.AddTag(parent);
            ignoreTags.AddTag(other);

            IReadOnlyGameplayTagContainer childOnly = Make(child);
            IReadOnlyGameplayTagContainer childAndOther = Make(child, other);
            IReadOnlyGameplayTagContainer empty = new GameplayTagContainer();

            check("T-6a Require{P}·Ignore{O}, view{C} → 충족", requirements.RequirementsMet(childOnly));
            check("T-6b Require{P}·Ignore{O}, view{C,O} → 불충족(금지 태그)", !requirements.RequirementsMet(childAndOther));
            check("T-6c Require{P}·Ignore{O}, view{} → 불충족(필수 태그 없음)", !requirements.RequirementsMet(empty));
        }

        // ── T-7. 집계기: 합친 태그 캐시와 읽기 전용 getter ──
        private static void RunAggregatorChecks(GameplayTag child, GameplayTag other, Action<string, bool> check)
        {
            var aggregator = new TagContainerAggregator();
            GameplayTagContainer actorTags = aggregator.GetActorTags();
            actorTags.AddTag(child);

            IReadOnlyGameplayTagContainer aggregated = aggregator.GetAggregatedTags();
            bool builtWithChild = aggregated.HasTagExact(child) && aggregated.Num() == 1;

            IReadOnlyGameplayTagContainer readOnlyActor = aggregator.GetReadOnlyActorTags();
            IReadOnlyGameplayTagContainer readOnlySpec = aggregator.GetReadOnlySpecTags();
            bool cacheKept = IsCacheValid(aggregator);
            check($"T-7a 합친 태그 {{C}} 생성 뒤 읽기 전용 getter → 캐시 유지 (생성 {builtWithChild}, 유지 {cacheKept})", builtWithChild && cacheKept);

            check("T-7b 읽기 전용 Actor 뷰는 수정 getter와 같은 원본", ReferenceEquals(readOnlyActor, actorTags) && readOnlySpec.IsEmpty());

            GameplayTagContainer specTags = aggregator.GetSpecTags();
            bool invalidated = !IsCacheValid(aggregator);
            specTags.AddTag(other);
            IReadOnlyGameplayTagContainer rebuilt = aggregator.GetAggregatedTags();
            check($"T-7c 수정 getter → 캐시 무효화, Spec 태그 {{O}} 추가가 합친 태그·읽기 전용 Spec 뷰에 보임 (무효화 {invalidated}, 합친 수 {rebuilt.Num()})", invalidated && rebuilt.HasTagExact(child) && rebuilt.HasTagExact(other) && rebuilt.Num() == 2 && readOnlySpec.HasTagExact(other));
        }

        private static bool IsCacheValid(TagContainerAggregator aggregator)
        {
            FieldInfo field = typeof(TagContainerAggregator).GetField("_cacheIsValid", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null)
            {
                throw new InvalidOperationException("TagContainerAggregator._cacheIsValid 필드를 찾지 못했다 — 검사 전제 불성립.");
            }

            return (bool)field.GetValue(aggregator);
        }

        private static GameplayTagContainer Make(params GameplayTag[] tags)
        {
            var container = new GameplayTagContainer();
            foreach (GameplayTag tag in tags)
            {
                container.AddTag(tag);
            }

            return container;
        }

        private static bool IsExactly(IReadOnlyGameplayTagContainer container, params GameplayTag[] tags)
        {
            if (container.Num() != tags.Length)
            {
                return false;
            }

            foreach (GameplayTag tag in tags)
            {
                if (!container.HasTagExact(tag))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
