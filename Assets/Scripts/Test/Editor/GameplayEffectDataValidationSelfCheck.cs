using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Core.AbilitySystem;
using Core.AbilitySystem.Attribute;
using Core.AbilitySystem.Effect;
using Core.AbilitySystem.GameplayEffectComponents;
using Core.AbilitySystem.Tag;
using Core.Common;
using Core.Common.Curve;
using Game.Character;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Test.Editor
{
    // GE 데이터 검증(IsDataValid)이 UE 규칙 ①~⑧과 프로젝트 고유 규칙 P1~P5를 맞게 판정하는지 보는 에디터 전용 셀프체크(Play 불필요).
    // 케이스 ID는 QA 보고서(dev-docs/local/test/gameplay-effect/qa-2026-12-22-ge-data-validation.md)의 DV-n과 같다.
    // GE는 CreateInstance + 리플렉션으로 채우고, 실제 에셋처럼 OnGameplayEffectChanged로 Component의 owner를 세운 뒤 검사한다.
    public static class GameplayEffectDataValidationSelfCheck
    {
        private const string GeName = "GE_DV";
        private const string DamageRow = "Damage";
        private const string UnregisteredTagName = "Test.GEDataValidation.Unregistered";

        private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        [NativeTag] private static readonly NativeGameplayTag RegisteredTag = new("Test.GEDataValidation.Registered");

        // 검사(IsDataValid)가 도는 동안 남은 Unity 로그 — 검사는 아무것도 로그하지 않아야 한다(DV-17)
        private static readonly List<string> LogsDuringValidation = new();
        private static readonly List<UnityEngine.Object> CreatedObjects = new();
        private static bool _isValidating;

        private static GameplayTag Registered => RegisteredTag;
        private static GameplayTag Unregistered => MakeRawTag(UnregisteredTagName);
        private static GameplayAttribute ValidAttribute => new(CharacterAttributeSet.HealthAttribute);
        private static string CharacterSetName => typeof(CharacterAttributeSet).AssemblyQualifiedName;

        [MenuItem("Tools/Ability System/Run GE Data Validation Self-Check")]
        public static void Run()
        {
            int passed = 0;
            int failed = 0;

            void Check(string label, bool condition)
            {
                if (condition)
                {
                    passed++;
                    Debug.Log($"[GEDataValidation PASS] {label}");
                }
                else
                {
                    failed++;
                    Debug.LogError($"[GEDataValidation FAIL] {label}");
                }
            }

            LogsDuringValidation.Clear();
            Application.logMessageReceived += OnLog;
            try
            {
                CurveTable table = MakeTable();
                RunCombineChecks(Check);
                RunContextChecks(Check);
                RunCurveRowChecks(table, Check);
                RunCurveLocationChecks(table, Check);
                RunNullComponentChecks(Check);
                RunDuplicateComponentChecks(Check);
                RunStackingPolicyChecks(Check);
                RunTargetTagsChecks(Check);
                RunTargetTagRequirementsChecks(Check);
                RunRemoveOtherChecks(Check);
                RunModifierAttributeChecks(Check);
                RunCalculationClassChecks(Check);
                RunCaptureAttributeChecks(Check);
                RunTagRegistrationChecks(Check);
                RunRemoveOtherQueryAttributeChecks(Check);
                RunResultAndSideEffectChecks(Check);
                RunCostMeasure(table);
            }
            catch (Exception e)
            {
                Exception inner = e is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : e;
                Check($"검사 중 예외: {inner.GetType().Name} — {inner.Message}", false);
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                _isValidating = false;
                foreach (UnityEngine.Object created in CreatedObjects)
                {
                    UnityEngine.Object.DestroyImmediate(created);
                }

                CreatedObjects.Clear();
            }

            Debug.Log($"[GEDataValidation Self-Check] passed {passed} / failed {failed}");
        }

        // ── DV-1 결과 합치기 ──
        private static void RunCombineChecks(Action<string, bool> check)
        {
            DataValidationResult[] values = { DataValidationResult.Invalid, DataValidationResult.Valid, DataValidationResult.NotValidated };
            var mismatches = new List<string>();
            foreach (DataValidationResult a in values)
            {
                foreach (DataValidationResult b in values)
                {
                    DataValidationResult expected = a == DataValidationResult.Invalid || b == DataValidationResult.Invalid ? DataValidationResult.Invalid
                        : a == DataValidationResult.Valid || b == DataValidationResult.Valid ? DataValidationResult.Valid
                        : DataValidationResult.NotValidated;
                    if (a.Combine(b) != expected)
                    {
                        mismatches.Add($"{a}+{b}={a.Combine(b)}");
                    }
                }
            }

            check($"DV-1 3×3 조합 → Invalid 우선, 다음 Valid, 둘 다 미검사면 NotValidated (불일치: {string.Join(", ", mismatches)})", mismatches.Count == 0);
        }

        // ── DV-2 문제 모음 ──
        private static void RunContextChecks(Action<string, bool> check)
        {
            var context = new DataValidationContext();
            context.AddWarning("w1");
            context.AddError("e1");
            context.AddWarning("w2");
            bool inOrder = context.Issues.Count == 3
                           && context.Issues[0].Severity == DataValidationSeverity.Warning && context.Issues[0].Message == "w1"
                           && context.Issues[1].Severity == DataValidationSeverity.Error && context.Issues[1].Message == "e1"
                           && context.Issues[2].Severity == DataValidationSeverity.Warning && context.Issues[2].Message == "w2";
            check("DV-2 경고·오류·경고를 넣으면 → 넣은 순서·등급·메시지 그대로", inOrder);
        }

        // ── DV-3 ① 커브 행 + P3 ──
        private static void RunCurveRowChecks(CurveTable table, Action<string, bool> check)
        {
            const string path = "SF";
            DataValidationContext context = ValidateValue(new ScalableFloat(1f, new CurveTableRowHandle(table, "")), path, out DataValidationResult result);
            check("DV-3a 테이블 + 빈 행 이름 → 오류 1, Invalid", Only(context, DataValidationSeverity.Error, path, "행 이름이 비었다") && result == DataValidationResult.Invalid);

            context = ValidateValue(new ScalableFloat(1f, new CurveTableRowHandle(table, "NoSuchRow")), path, out result);
            check("DV-3b 테이블 + 없는 행 → 오류 1(행 이름 포함), Invalid", Only(context, DataValidationSeverity.Error, path, "'NoSuchRow' 행이 없다") && result == DataValidationResult.Invalid);

            context = ValidateValue(new ScalableFloat(1f, new CurveTableRowHandle(table, DamageRow)), path, out result);
            check("DV-3c 테이블 + 있는 행 → 문제 없음, Valid", context.Issues.Count == 0 && result == DataValidationResult.Valid);

            context = ValidateValue(new ScalableFloat(1f, new CurveTableRowHandle(null, DamageRow)), path, out result);
            check("DV-3d (P3) 테이블 없이 행 이름만 → 경고 1, Valid", Only(context, DataValidationSeverity.Warning, path, "커브 테이블이 없다") && result == DataValidationResult.Valid);

            context = ValidateValue(new ScalableFloat(1f), path, out result);
            check("DV-3e 테이블·행 둘 다 없음 → 문제 없음", context.Issues.Count == 0 && result == DataValidationResult.Valid);
        }

        // ── DV-4 ① 위치 — 어느 필드의 커브인지 경로로 알린다 ──
        private static void RunCurveLocationChecks(CurveTable table, Action<string, bool> check)
        {
            var missingRow = new CurveTableRowHandle(table, "NoSuchRow");

            GameplayEffectAsset duration = MakeGe(GameplayEffectType.Duration);
            SetField(duration, "_durationMagnitude", Scalable(1f, missingRow));
            SetField(duration, "_maxDurationMagnitude", Scalable(1f, missingRow));
            DataValidationContext context = Validate(duration, out _);
            check("DV-4a Duration GE의 Duration·MaxDuration 커브 → 각 경로로 오류 2",
                context.Issues.Count == 2
                && Has(context, DataValidationSeverity.Error, $"{GeName}.DurationMagnitude.ScalableFloatMagnitude", "행이 없다")
                && Has(context, DataValidationSeverity.Error, $"{GeName}.MaxDurationMagnitude.ScalableFloatMagnitude", "행이 없다"));

            GameplayEffectAsset infinite = MakeGe(GameplayEffectType.Infinite);
            SetField(infinite, "_durationMagnitude", Scalable(1f, missingRow));
            check("DV-4b Infinite GE는 Duration 커브를 보지 않는다 → 문제 없음", Validate(infinite, out _).Issues.Count == 0);

            GameplayEffectAsset instant = MakeGe(GameplayEffectType.Instant);
            SetField(instant, "_period", new ScalableFloat(1f, missingRow));
            context = Validate(instant, out _);
            check("DV-4c Period 커브는 타입과 상관없이 본다(Instant) → .Period 오류 1", Only(context, DataValidationSeverity.Error, $"{GeName}.Period", "행이 없다"));

            GameplayEffectAsset modifier = MakeGe(GameplayEffectType.Instant, Modifier(ValidAttribute, Scalable(1f, missingRow)));
            context = Validate(modifier, out _);
            check("DV-4d Modifier ScalableFloat 커브 → .Modifiers[0] 경로 오류 1", Only(context, DataValidationSeverity.Error, $"{GeName}.Modifiers[0].ModifierMagnitude.ScalableFloatMagnitude", "행이 없다"));

            GameplayEffectAsset custom = MakeGe(GameplayEffectType.Instant, Modifier(ValidAttribute, Custom(typeof(AttackPerLevelCalculation).AssemblyQualifiedName, missingRow, new ScalableFloat(1f, missingRow))));
            context = Validate(custom, out _);
            check("DV-4e Custom의 Coefficient·FinalLookupCurve 커브 → 각 경로로 오류 2",
                context.Issues.Count == 2
                && Has(context, DataValidationSeverity.Error, $"{GeName}.Modifiers[0].ModifierMagnitude.CustomMagnitude.Coefficient", "행이 없다")
                && Has(context, DataValidationSeverity.Error, $"{GeName}.Modifiers[0].ModifierMagnitude.CustomMagnitude.FinalLookupCurve", "행이 없다"));

            GameplayEffectAsset attributeBased = MakeGe(GameplayEffectType.Instant, Modifier(ValidAttribute, AttributeBased(CaptureOf(ValidAttribute), new ScalableFloat(1f, missingRow))));
            context = Validate(attributeBased, out _);
            check("DV-4f AttributeBased의 Coefficient 커브 → 경로 오류 1", Only(context, DataValidationSeverity.Error, $"{GeName}.Modifiers[0].ModifierMagnitude.AttributeBasedMagnitude.Coefficient", "행이 없다"));
        }

        // ── DV-5 ② 빈 칸 ──
        private static void RunNullComponentChecks(Action<string, bool> check)
        {
            GameplayEffectAsset ge = MakeGe(GameplayEffectType.Duration);
            SetComponents(ge, new AssetTagsGameplayEffectComponent(), null);
            DataValidationContext context = Validate(ge, out DataValidationResult result);
            check("DV-5 Components[1]이 빈 칸 → 경고 1(경로 .Components[1]), 경고뿐이라 Valid",
                Only(context, DataValidationSeverity.Warning, $"{GeName}.Components[1]", "빈 칸") && result == DataValidationResult.Valid);
        }

        // ── DV-6 ③ 같은 타입 둘 이상 + owner ──
        private static void RunDuplicateComponentChecks(Action<string, bool> check)
        {
            GameplayEffectAsset ge = MakeGe(GameplayEffectType.Duration);
            SetComponents(ge, new AssetTagsGameplayEffectComponent(), new AssetTagsGameplayEffectComponent());
            DataValidationContext context = Validate(ge, out _);
            check("DV-6a 같은 타입 2개 → 두 번째(.Components[1])만 오류 1", Only(context, DataValidationSeverity.Error, $"{GeName}.Components[1]", "둘 이상"));

            GameplayEffectAsset different = MakeGe(GameplayEffectType.Duration);
            SetComponents(different, new AssetTagsGameplayEffectComponent(), new TargetTagsGameplayEffectComponent());
            check("DV-6b 다른 타입 2개 → 문제 없음", Validate(different, out _).Issues.Count == 0);

            var orphan = new AssetTagsGameplayEffectComponent();
            context = ValidateValue(orphan, "C", out _);
            check("DV-6c owner 없는 Component → 오류 1", Only(context, DataValidationSeverity.Error, "C", "담고 있는 GE가 없다"));

            // owner를 세운 뒤 목록에서 빠진 Component — 목록만 바꾸고 OnGameplayEffectChanged를 부르지 않는다
            var removed = new AssetTagsGameplayEffectComponent();
            GameplayEffectAsset owner = MakeGe(GameplayEffectType.Duration);
            SetComponents(owner, removed);
            owner.OnGameplayEffectChanged();
            SetField(owner, "_gameplayEffectComponents", new List<GameplayEffectComponent>());
            context = ValidateValue(removed, "C", out _);
            check("DV-6d owner 목록에 없는 Component → 오류 1", Only(context, DataValidationSeverity.Error, "C", "Component 목록에 없다"));
        }

        // ── DV-7 ④ / DV-8 ⑤ 스택 설정 조합 전수 ──
        private static void RunStackingPolicyChecks(Action<string, bool> check)
        {
            var extendMismatches = new List<string>();
            var instantMismatches = new List<string>();
            int combinations = 0;
            foreach (GameplayEffectType type in Enum.GetValues(typeof(GameplayEffectType)))
            {
                foreach (GameplayEffectStackingType stacking in Enum.GetValues(typeof(GameplayEffectStackingType)))
                {
                    foreach (GameplayEffectStackingDurationPolicy refresh in Enum.GetValues(typeof(GameplayEffectStackingDurationPolicy)))
                    {
                        foreach (GameplayEffectStackingExpirationPolicy expiration in Enum.GetValues(typeof(GameplayEffectStackingExpirationPolicy)))
                        {
                            combinations++;
                            GameplayEffectAsset ge = MakeGe(type);
                            SetField(ge, "_stackingType", stacking);
                            SetField(ge, "_stackDurationRefreshPolicy", refresh);
                            SetField(ge, "_stackExpirationPolicy", expiration);
                            DataValidationContext context = Validate(ge, out _);

                            bool expectExtend = type == GameplayEffectType.Duration && stacking != GameplayEffectStackingType.None
                                                && refresh == GameplayEffectStackingDurationPolicy.ExtendDuration && expiration != GameplayEffectStackingExpirationPolicy.ClearEntireStack;
                            bool expectInstant = type == GameplayEffectType.Instant && stacking != GameplayEffectStackingType.None;
                            string label = $"{type}/{stacking}/{refresh}/{expiration}";
                            if (Has(context, DataValidationSeverity.Warning, GeName, "ExtendDuration") != expectExtend)
                            {
                                extendMismatches.Add(label);
                            }

                            if (Has(context, DataValidationSeverity.Warning, GeName, "스택되지 않는다") != expectInstant)
                            {
                                instantMismatches.Add(label);
                            }

                            if (context.Issues.Count != (expectExtend ? 1 : 0) + (expectInstant ? 1 : 0))
                            {
                                extendMismatches.Add($"{label}(문제 수 {context.Issues.Count})");
                            }
                        }
                    }
                }
            }

            check($"DV-7 ④ {combinations}조합 — Duration∧스택∧ExtendDuration∧Expiration≠Clear일 때만 경고 (불일치: {string.Join(", ", extendMismatches)})", combinations == 81 && extendMismatches.Count == 0);
            check($"DV-8 ⑤ {combinations}조합 — Instant∧스택일 때만 경고 (불일치: {string.Join(", ", instantMismatches)})", combinations == 81 && instantMismatches.Count == 0);
        }

        // ── DV-9 ⑥ Instant + 부여 태그 ──
        private static void RunTargetTagsChecks(Action<string, bool> check)
        {
            var mismatches = new List<string>();
            foreach (GameplayEffectType type in Enum.GetValues(typeof(GameplayEffectType)))
            {
                foreach (bool hasTag in new[] { true, false })
                {
                    var component = new TargetTagsGameplayEffectComponent();
                    SetField(component, "_inheritableGrantedTagsContainer", hasTag ? Inherited(added: new[] { Registered }) : Inherited());
                    GameplayEffectAsset ge = MakeGe(type);
                    SetComponents(ge, component);
                    DataValidationContext context = Validate(ge, out _);

                    bool expectError = type == GameplayEffectType.Instant && hasTag;
                    bool ok = expectError ? Only(context, DataValidationSeverity.Error, $"{GeName}.Components[0]", "태그를 부여할 수 없다") : context.Issues.Count == 0;
                    if (!ok)
                    {
                        mismatches.Add($"{type}/태그 {hasTag}");
                    }
                }
            }

            check($"DV-9 ⑥ Type 3 × 부여 태그 유무 — Instant∧태그 있음만 오류 (불일치: {string.Join(", ", mismatches)})", mismatches.Count == 0);
        }

        // ── DV-10 ⑦ Instant + Ongoing 조건 ──
        private static void RunTargetTagRequirementsChecks(Action<string, bool> check)
        {
            var mismatches = new List<string>();
            foreach (GameplayEffectType type in Enum.GetValues(typeof(GameplayEffectType)))
            {
                foreach (string variant in new[] { "Ongoing", "ApplicationOnly", "None" })
                {
                    var component = new TargetTagRequirementsGameplayEffectComponent();
                    SetField(component, "_applicationTagRequirements", variant == "ApplicationOnly" ? Requirements(require: new[] { Registered }) : Requirements());
                    SetField(component, "_ongoingTagRequirements", variant == "Ongoing" ? Requirements(require: new[] { Registered }) : Requirements());
                    SetField(component, "_removalTagRequirements", Requirements());
                    GameplayEffectAsset ge = MakeGe(type);
                    SetComponents(ge, component);
                    DataValidationContext context = Validate(ge, out _);

                    bool expectError = type == GameplayEffectType.Instant && variant == "Ongoing";
                    bool ok = expectError ? Only(context, DataValidationSeverity.Error, $"{GeName}.Components[0]", "Ongoing 태그 조건이 있다") : context.Issues.Count == 0;
                    if (!ok)
                    {
                        mismatches.Add($"{type}/{variant}");
                    }
                }
            }

            check($"DV-10 ⑦ Type 3 × Ongoing·Application만·없음 — Instant∧Ongoing만 오류 (불일치: {string.Join(", ", mismatches)})", mismatches.Count == 0);
        }

        // ── DV-11 ⑧ 주기형 + RemoveOther ──
        private static void RunRemoveOtherChecks(Action<string, bool> check)
        {
            var mismatches = new List<string>();
            foreach (GameplayEffectType type in Enum.GetValues(typeof(GameplayEffectType)))
            {
                foreach (float period in new[] { -1f, 0f, 0.001f, 1f })
                {
                    GameplayEffectAsset ge = MakeGe(type);
                    SetField(ge, "_period", new ScalableFloat(period));
                    SetComponents(ge, RemoveOther());
                    DataValidationContext context = Validate(ge, out _);

                    bool expectError = type != GameplayEffectType.Instant && period > 0f;
                    bool ok = expectError ? Only(context, DataValidationSeverity.Error, $"{GeName}.Components[0]", "주기형 GE다") : context.Issues.Count == 0;
                    if (!ok)
                    {
                        mismatches.Add($"{type}/Period {period}");
                    }
                }
            }

            check($"DV-11 ⑧ Type 3 × Period(-1·0·0.001·1) — Instant 아님∧Period>0만 오류 (불일치: {string.Join(", ", mismatches)})", mismatches.Count == 0);
        }

        // ── DV-12 P1 Modifier 어트리뷰트 ──
        private static void RunModifierAttributeChecks(Action<string, bool> check)
        {
            string path = $"{GeName}.Modifiers[0].Attribute";
            check("DV-12a Attribute 빔 → 오류 1", Only(ValidateModifierAttribute(default), DataValidationSeverity.Error, path, "바꿀 어트리뷰트가 비었다"));
            check("DV-12b Set 타입만 있고 필드 빔 → 빈 것으로 오류 1", Only(ValidateModifierAttribute(new GameplayAttribute(CharacterSetName, "")), DataValidationSeverity.Error, path, "바꿀 어트리뷰트가 비었다"));
            check("DV-12c Set 타입을 못 찾음 → 오류 1", Only(ValidateModifierAttribute(new GameplayAttribute("No.Such.AttributeSet, Game", "Health")), DataValidationSeverity.Error, path, "AttributeSet 타입"));
            check("DV-12d 필드를 못 찾음 → 오류 1(필드 이름 포함)", Only(ValidateModifierAttribute(new GameplayAttribute(CharacterSetName, "NoSuchField")), DataValidationSeverity.Error, path, "'NoSuchField'"));
            check("DV-12e 정상 어트리뷰트 → 문제 없음", ValidateModifierAttribute(ValidAttribute).Issues.Count == 0);
        }

        // ── DV-13 P2 계산 클래스 ──
        private static void RunCalculationClassChecks(Action<string, bool> check)
        {
            string mmcPath = $"{GeName}.Modifiers[0].ModifierMagnitude.CustomMagnitude.CalculationClass";
            check("DV-13a MMC 클래스 빔 → 오류 1", Only(ValidateCustom(""), DataValidationSeverity.Error, mmcPath, "크기를 계산하지 못한다"));
            check("DV-13b MMC 클래스 이름을 못 찾음 → 오류 1", Only(ValidateCustom("No.Such.Calculation, Game"), DataValidationSeverity.Error, mmcPath, "찾지 못했다"));
            check("DV-13c MMC가 추상(베이스 자신) → 오류 1", Only(ValidateCustom(typeof(GameplayModMagnitudeCalculation).AssemblyQualifiedName), DataValidationSeverity.Error, mmcPath, "추상 클래스"));
            check("DV-13d MMC 구체 클래스 → 문제 없음", ValidateCustom(typeof(AttackPerLevelCalculation).AssemblyQualifiedName).Issues.Count == 0);

            string executionPath = $"{GeName}.Executions[0].CalculationClass";
            DataValidationContext context = ValidateExecution("", out DataValidationResult result);
            check("DV-13e Execution 클래스 빔 → 문제 없음, Invalid 아님", context.Issues.Count == 0 && result != DataValidationResult.Invalid);
            check("DV-13f Execution 클래스 이름을 못 찾음 → 오류 1", Only(ValidateExecution("No.Such.Execution, Game", out _), DataValidationSeverity.Error, executionPath, "찾지 못했다"));
            check("DV-13g Execution이 추상(베이스 자신) → 오류 1", Only(ValidateExecution(typeof(GameplayEffectExecution).AssemblyQualifiedName, out _), DataValidationSeverity.Error, executionPath, "추상 클래스"));
            check("DV-13h Execution 구체 클래스 → 문제 없음", ValidateExecution(typeof(DamageExecution).AssemblyQualifiedName, out _).Issues.Count == 0);
        }

        // ── DV-14 P4 캡처 어트리뷰트 ──
        private static void RunCaptureAttributeChecks(Action<string, bool> check)
        {
            string backingPath = $"{GeName}.Modifiers[0].ModifierMagnitude.AttributeBasedMagnitude.BackingAttribute.Attribute";
            DataValidationContext context = Validate(MakeGe(GameplayEffectType.Instant, Modifier(ValidAttribute, AttributeBased(CaptureOf(default)))), out _);
            check("DV-14a AttributeBased 캡처 어트리뷰트 빔 → 오류 1", Only(context, DataValidationSeverity.Error, backingPath, "캡처할 어트리뷰트가 비었다"));

            context = Validate(MakeGe(GameplayEffectType.Instant, Modifier(ValidAttribute, AttributeBased(CaptureOf(new GameplayAttribute(CharacterSetName, "NoSuchField"))))), out _);
            check("DV-14b AttributeBased 캡처 필드를 못 찾음 → 오류 1", Only(context, DataValidationSeverity.Error, backingPath, "'NoSuchField'"));

            context = Validate(MakeGe(GameplayEffectType.Instant, Modifier(ValidAttribute, AttributeBased(CaptureOf(ValidAttribute)))), out _);
            check("DV-14c AttributeBased 정상 캡처 → 문제 없음", context.Issues.Count == 0);

            GameplayEffectAsset ge = MakeGe(GameplayEffectType.Instant);
            SetExecutions(ge, Execution(typeof(DamageExecution).AssemblyQualifiedName, ScopedModifier(CaptureOf(default))));
            context = Validate(ge, out _);
            check("DV-14d Calculation Modifier 캡처 어트리뷰트 빔 → 오류 1", Only(context, DataValidationSeverity.Error, $"{GeName}.Executions[0].CalculationModifiers[0].CapturedAttribute.Attribute", "캡처할 어트리뷰트가 비었다"));
        }

        // ── DV-15 P5 미등록 태그 — 태그가 들어가는 자리마다 ──
        private static void RunTagRegistrationChecks(Action<string, bool> check)
        {
            check("DV-15 전제: 등록 태그는 등록돼 있고 미등록 태그는 없다",
                GameplayTagsManager.Get().FindTagNode(Registered) != null && GameplayTagsManager.Get().FindTagNode(Unregistered) == null && Unregistered.IsValid());

            var sites = new (string Label, string Path, Func<GameplayTag, GameplayEffectAsset> Make)[]
            {
                ("Modifier SourceTags.RequireTags", $"{GeName}.Modifiers[0].SourceTags.RequireTags",
                    tag => MakeGe(GameplayEffectType.Instant, Modifier(ValidAttribute, Scalable(1f, default), sourceTags: Requirements(require: new[] { tag })))),
                ("Modifier TargetTags.IgnoreTags", $"{GeName}.Modifiers[0].TargetTags.IgnoreTags",
                    tag => MakeGe(GameplayEffectType.Instant, Modifier(ValidAttribute, Scalable(1f, default), targetTags: Requirements(ignore: new[] { tag })))),
                ("Modifier TargetTags.TagQuery", $"{GeName}.Modifiers[0].TargetTags.TagQuery",
                    tag => MakeGe(GameplayEffectType.Instant, Modifier(ValidAttribute, Scalable(1f, default), targetTags: Requirements(query: new[] { tag })))),
                ("SetByCaller 키", $"{GeName}.Modifiers[0].ModifierMagnitude.SetByCallerMagnitude.DataTag",
                    tag => MakeGe(GameplayEffectType.Instant, Modifier(ValidAttribute, SetByCaller(tag)))),
                ("AssetTags Added", $"{GeName}.Components[0].InheritableAssetTags.Added",
                    tag => WithComponent(MakeGe(GameplayEffectType.Duration), AssetTags(Inherited(added: new[] { tag })))),
                ("TargetTags Removed", $"{GeName}.Components[0].InheritableGrantedTagsContainer.Removed",
                    tag => WithComponent(MakeGe(GameplayEffectType.Duration), TargetTags(Inherited(removed: new[] { tag })))),
                ("TagRequirements Removal", $"{GeName}.Components[0].RemovalTagRequirements.RequireTags",
                    tag => WithComponent(MakeGe(GameplayEffectType.Duration), TagRequirements(removal: Requirements(require: new[] { tag })))),
                ("RemoveOther 쿼리", $"{GeName}.Components[0].RemoveGameplayEffectQueries[0].EffectTagQuery",
                    tag => WithComponent(MakeGe(GameplayEffectType.Instant), RemoveOther(Query(effectTags: new[] { tag })))),
                ("Calculation Modifier SourceTags", $"{GeName}.Executions[0].CalculationModifiers[0].SourceTags.RequireTags",
                    tag => WithExecution(MakeGe(GameplayEffectType.Instant), Execution(typeof(DamageExecution).AssemblyQualifiedName, ScopedModifier(CaptureOf(ValidAttribute), Requirements(require: new[] { tag }))))),
            };

            foreach ((string label, string path, Func<GameplayTag, GameplayEffectAsset> make) in sites)
            {
                DataValidationContext unregistered = Validate(make(Unregistered), out _);
                check($"DV-15 {label}에 미등록 태그 → 오류 1(경로·태그 이름)", Only(unregistered, DataValidationSeverity.Error, path, UnregisteredTagName));
                check($"DV-15 {label}에 등록 태그 → 문제 없음", Validate(make(Registered), out _).Issues.Count == 0);
            }

            check("DV-15 빈 SetByCaller 키 → 검사하지 않음(문제 없음)", Validate(MakeGe(GameplayEffectType.Instant, Modifier(ValidAttribute, SetByCaller(GameplayTag.EmptyTag))), out _).Issues.Count == 0);
        }

        // ── DV-16 RemoveOther 쿼리 어트리뷰트(확장) ──
        private static void RunRemoveOtherQueryAttributeChecks(Action<string, bool> check)
        {
            string path = $"{GeName}.Components[0].RemoveGameplayEffectQueries[0].ModifyingAttribute";
            DataValidationContext context = Validate(WithComponent(MakeGe(GameplayEffectType.Instant), RemoveOther(Query(attribute: new GameplayAttribute(CharacterSetName, "NoSuchField")))), out _);
            check("DV-16a 쿼리 ModifyingAttribute 필드를 못 찾음 → 오류 1", Only(context, DataValidationSeverity.Error, path, "'NoSuchField'"));
            check("DV-16b 쿼리 ModifyingAttribute 빔 → 선택 필드라 문제 없음", Validate(WithComponent(MakeGe(GameplayEffectType.Instant), RemoveOther(Query())), out _).Issues.Count == 0);
        }

        // ── DV-17 결과값·부수 효과 ──
        private static void RunResultAndSideEffectChecks(Action<string, bool> check)
        {
            GameplayEffectAsset clean = MakeGe(GameplayEffectType.Duration, Modifier(ValidAttribute, Scalable(5f, default)));
            SetField(clean, "_durationMagnitude", Scalable(3f, default));
            SetComponents(clean, AssetTags(Inherited(added: new[] { Registered })), TargetTags(Inherited(added: new[] { Registered })));
            DataValidationContext context = Validate(clean, out DataValidationResult result);
            check("DV-17a 깨끗한 GE(Modifier·Duration·Component 2) → 문제 0, Valid", context.Issues.Count == 0 && result == DataValidationResult.Valid);

            GameplayEffectAsset invalid = MakeGe(GameplayEffectType.Instant, Modifier(default, Scalable(1f, default)));
            SetField(invalid, "_stackingType", GameplayEffectStackingType.AggregateBySource);
            context = Validate(invalid, out result);
            check("DV-17b 오류 + 경고가 함께 → 둘 다 남고 Invalid",
                context.Issues.Count == 2 && context.Issues.Any(i => i.Severity == DataValidationSeverity.Error) && context.Issues.Any(i => i.Severity == DataValidationSeverity.Warning) && result == DataValidationResult.Invalid);

            // 관측 장치 확인 — 검사 구간에 남긴 로그를 실제로 잡는지 알려진 입력으로 먼저 본다
            var captured = new List<string>(LogsDuringValidation);
            _isValidating = true;
            Debug.Log("[GEDataValidation PROBE] 로그 수집 확인");
            _isValidating = false;
            bool probeCaught = LogsDuringValidation.Count == captured.Count + 1;
            LogsDuringValidation.Clear();
            LogsDuringValidation.AddRange(captured);
            check("DV-17c 전제: 검사 구간 로그 수집 장치가 로그를 잡는다", probeCaught);

            check($"DV-17d 모든 검사 동안 Unity 로그 0건 (남은 로그: {string.Join(" | ", LogsDuringValidation)})", LogsDuringValidation.Count == 0);
        }

        // ── DV-23 비용(근사, 판정 없음) ──
        private static void RunCostMeasure(CurveTable table)
        {
            var row = new CurveTableRowHandle(table, DamageRow);
            var modifiers = new List<GameplayModifier>();
            for (int i = 0; i < 10; i++)
            {
                modifiers.Add(Modifier(ValidAttribute, Scalable(1f, row), Requirements(require: new[] { Registered }), Requirements(query: new[] { Registered })));
            }

            GameplayEffectAsset ge = MakeGe(GameplayEffectType.Duration, modifiers.ToArray());
            SetComponents(ge, AssetTags(Inherited(added: new[] { Registered })), TargetTags(Inherited(added: new[] { Registered })), TagRequirements(Requirements(require: new[] { Registered })), RemoveOther(Query(effectTags: new[] { Registered })));
            SetExecutions(ge, Execution(typeof(DamageExecution).AssemblyQualifiedName, ScopedModifier(CaptureOf(ValidAttribute))));
            ge.OnGameplayEffectChanged();

            const int iterations = 1000;
            Stopwatch stopwatch = Stopwatch.StartNew();
            for (int i = 0; i < iterations; i++)
            {
                ge.IsDataValid(new DataValidationContext(), GeName);
            }

            stopwatch.Stop();
            Debug.Log($"[GEDataValidation MEASURE] DV-23 Modifier 10·Component 4·Execution 1 GE 검사 1회 ≈ {stopwatch.Elapsed.TotalMilliseconds * 1000.0 / iterations:F1} µs ({iterations}회 평균, 1회 측정)");
        }

        // ── 검사 도우미 ──

        private static void OnLog(string message, string stackTrace, LogType type)
        {
            if (_isValidating)
            {
                LogsDuringValidation.Add($"{type}: {message}");
            }
        }

        private static DataValidationContext Validate(GameplayEffectAsset ge, out DataValidationResult result)
        {
            // 에셋을 불러오거나 편집할 때처럼 owner를 세운다
            ge.OnGameplayEffectChanged();
            return ValidateValue(ge, GeName, out result);
        }

        private static DataValidationContext ValidateValue(IDataValidatable target, string pathName, out DataValidationResult result)
        {
            var context = new DataValidationContext();
            _isValidating = true;
            try
            {
                result = target.IsDataValid(context, pathName);
            }
            finally
            {
                _isValidating = false;
            }

            return context;
        }

        private static DataValidationContext ValidateModifierAttribute(GameplayAttribute attribute)
        {
            return Validate(MakeGe(GameplayEffectType.Instant, Modifier(attribute, Scalable(1f, default))), out _);
        }

        private static DataValidationContext ValidateCustom(string calculationClassName)
        {
            return Validate(MakeGe(GameplayEffectType.Instant, Modifier(ValidAttribute, Custom(calculationClassName, default, new ScalableFloat(1f)))), out _);
        }

        private static DataValidationContext ValidateExecution(string calculationClassName, out DataValidationResult result)
        {
            GameplayEffectAsset ge = MakeGe(GameplayEffectType.Instant);
            SetExecutions(ge, Execution(calculationClassName));
            return Validate(ge, out result);
        }

        // 문제가 이것 하나뿐인지
        private static bool Only(DataValidationContext context, DataValidationSeverity severity, string path, string key)
        {
            return context.Issues.Count == 1 && Has(context, severity, path, key);
        }

        // 메시지가 "경로: …"로 시작하고 key를 담은 그 등급 문제가 정확히 하나인지
        private static bool Has(DataValidationContext context, DataValidationSeverity severity, string path, string key)
        {
            return context.Issues.Count(issue => issue.Severity == severity && issue.Message.StartsWith(path + ":", StringComparison.Ordinal) && issue.Message.Contains(key)) == 1;
        }

        // ── 데이터 만들기 ──

        private static GameplayEffectAsset MakeGe(GameplayEffectType type, params GameplayModifier[] modifiers)
        {
            GameplayEffectAsset ge = ScriptableObject.CreateInstance<GameplayEffectAsset>();
            ge.name = GeName;
            CreatedObjects.Add(ge);
            SetField(ge, "_type", type);
            SetField(ge, "_modifiers", new List<GameplayModifier>(modifiers));
            return ge;
        }

        private static void SetComponents(GameplayEffectAsset ge, params GameplayEffectComponent[] components)
        {
            SetField(ge, "_gameplayEffectComponents", new List<GameplayEffectComponent>(components));
        }

        private static GameplayEffectAsset WithComponent(GameplayEffectAsset ge, GameplayEffectComponent component)
        {
            SetComponents(ge, component);
            return ge;
        }

        private static void SetExecutions(GameplayEffectAsset ge, params GameplayEffectExecutionDefinition[] executions)
        {
            SetField(ge, "_executions", new List<GameplayEffectExecutionDefinition>(executions));
        }

        private static GameplayEffectAsset WithExecution(GameplayEffectAsset ge, GameplayEffectExecutionDefinition execution)
        {
            SetExecutions(ge, execution);
            return ge;
        }

        private static GameplayModifier Modifier(GameplayAttribute attribute, GameplayEffectModifierMagnitude magnitude, GameplayTagRequirements sourceTags = null, GameplayTagRequirements targetTags = null)
        {
            object boxed = default(GameplayModifier);
            SetField(boxed, "_attribute", attribute);
            SetField(boxed, "_modifierMagnitude", magnitude);
            SetField(boxed, "_sourceTags", sourceTags ?? new GameplayTagRequirements());
            SetField(boxed, "_targetTags", targetTags ?? new GameplayTagRequirements());
            return (GameplayModifier)boxed;
        }

        private static GameplayEffectModifierMagnitude Magnitude(MagnitudeCalculationType type, string fieldName, object value)
        {
            object boxed = GameplayEffectModifierMagnitude.CreateDefault();
            SetField(boxed, "_magnitudeCalculationType", type);
            SetField(boxed, fieldName, value);
            return (GameplayEffectModifierMagnitude)boxed;
        }

        private static GameplayEffectModifierMagnitude Scalable(float value, CurveTableRowHandle curve)
        {
            return Magnitude(MagnitudeCalculationType.ScalableFloat, "_scalableFloatMagnitude", new ScalableFloat(value, curve));
        }

        private static GameplayEffectModifierMagnitude AttributeBased(GameplayEffectAttributeCaptureDefinition capture, ScalableFloat? coefficient = null)
        {
            var attributeBased = new AttributeBasedFloat();
            SetField(attributeBased, "_backingAttribute", capture);
            if (coefficient.HasValue)
            {
                SetField(attributeBased, "_coefficient", coefficient.Value);
            }

            return Magnitude(MagnitudeCalculationType.AttributeBased, "_attributeBasedMagnitude", attributeBased);
        }

        private static GameplayEffectModifierMagnitude Custom(string calculationClassName, CurveTableRowHandle finalLookupCurve, ScalableFloat coefficient)
        {
            var custom = new CustomCalculationBasedFloat();
            SetField(custom, "_calculationClass", new SubclassOf<GameplayModMagnitudeCalculation>(calculationClassName));
            SetField(custom, "_coefficient", coefficient);
            SetField(custom, "_finalLookupCurve", finalLookupCurve);
            return Magnitude(MagnitudeCalculationType.CustomCalculationClass, "_customMagnitude", custom);
        }

        private static GameplayEffectModifierMagnitude SetByCaller(GameplayTag dataTag)
        {
            object boxed = default(SetByCallerFloat);
            SetField(boxed, "_dataTag", dataTag);
            return Magnitude(MagnitudeCalculationType.SetByCaller, "_setByCallerMagnitude", boxed);
        }

        private static GameplayEffectAttributeCaptureDefinition CaptureOf(GameplayAttribute attribute)
        {
            return new GameplayEffectAttributeCaptureDefinition(attribute, AttributeCaptureSource.Source, false);
        }

        private static GameplayEffectExecutionDefinition Execution(string calculationClassName, params GameplayEffectExecutionScopedModifierInfo[] calculationModifiers)
        {
            var execution = new GameplayEffectExecutionDefinition();
            SetField(execution, "_calculationClass", new SubclassOf<GameplayEffectExecution>(calculationClassName));
            SetField(execution, "_calculationModifiers", new List<GameplayEffectExecutionScopedModifierInfo>(calculationModifiers));
            return execution;
        }

        private static GameplayEffectExecutionScopedModifierInfo ScopedModifier(GameplayEffectAttributeCaptureDefinition capture, GameplayTagRequirements sourceTags = null)
        {
            var scopedModifier = new GameplayEffectExecutionScopedModifierInfo();
            SetField(scopedModifier, "_capturedAttribute", capture);
            if (sourceTags != null)
            {
                SetField(scopedModifier, "_sourceTags", sourceTags);
            }

            return scopedModifier;
        }

        private static AssetTagsGameplayEffectComponent AssetTags(InheritedTagContainer tags)
        {
            var component = new AssetTagsGameplayEffectComponent();
            SetField(component, "_inheritableAssetTags", tags);
            return component;
        }

        private static TargetTagsGameplayEffectComponent TargetTags(InheritedTagContainer tags)
        {
            var component = new TargetTagsGameplayEffectComponent();
            SetField(component, "_inheritableGrantedTagsContainer", tags);
            return component;
        }

        private static TargetTagRequirementsGameplayEffectComponent TagRequirements(GameplayTagRequirements removal)
        {
            var component = new TargetTagRequirementsGameplayEffectComponent();
            SetField(component, "_removalTagRequirements", removal);
            return component;
        }

        private static RemoveOtherGameplayEffectComponent RemoveOther(params GameplayEffectQuery[] queries)
        {
            var component = new RemoveOtherGameplayEffectComponent();
            SetField(component, "_removeGameplayEffectQueries", new List<GameplayEffectQuery>(queries));
            return component;
        }

        private static GameplayEffectQuery Query(GameplayTag[] effectTags = null, GameplayAttribute attribute = default)
        {
            var query = new GameplayEffectQuery();
            SetField(query, "_effectTagQuery", TagQuery(effectTags ?? Array.Empty<GameplayTag>()));
            SetField(query, "_modifyingAttribute", attribute);
            return query;
        }

        private static GameplayTagRequirements Requirements(GameplayTag[] require = null, GameplayTag[] ignore = null, GameplayTag[] query = null)
        {
            var requirements = new GameplayTagRequirements();
            SetField(requirements, "_requireTags", Container(require));
            SetField(requirements, "_ignoreTags", Container(ignore));
            SetField(requirements, "_tagQuery", TagQuery(query ?? Array.Empty<GameplayTag>()));
            return requirements;
        }

        // 결합 태그(CombinedTags)도 더한 태그로 채운다 — ⑥이 읽는다
        private static InheritedTagContainer Inherited(GameplayTag[] added = null, GameplayTag[] removed = null)
        {
            var inherited = new InheritedTagContainer();
            SetField(inherited, "_added", Container(added));
            SetField(inherited, "_removed", Container(removed));
            SetField(inherited, "_combinedTags", Container(added));
            return inherited;
        }

        // 미등록 태그는 AddTag가 부모 태그를 찾으며 매니저를 거치므로, 목록에 바로 넣는다
        private static GameplayTagContainer Container(GameplayTag[] tags)
        {
            var container = new GameplayTagContainer();
            SetField(container, "_gameplayTags", new List<GameplayTag>(tags ?? Array.Empty<GameplayTag>()));
            return container;
        }

        // 검사는 태그 사전만 읽으므로 사전만 채운다
        private static GameplayTagQuery TagQuery(GameplayTag[] tags)
        {
            object boxed = default(GameplayTagQuery);
            SetField(boxed, "_tagDictionary", new List<GameplayTag>(tags));
            return (GameplayTagQuery)boxed;
        }

        // 등록 여부를 묻지 않고 이름만 가진 태그 — 낡은 에셋에 남은 태그와 같은 상태
        private static GameplayTag MakeRawTag(string tagName)
        {
            object boxed = default(GameplayTag);
            SetField(boxed, "_name", new InternedName(tagName));
            return (GameplayTag)boxed;
        }

        private static CurveTable MakeTable()
        {
            CurveTable table = ScriptableObject.CreateInstance<CurveTable>();
            table.name = "CT_GEDataValidationSelfCheck";
            CreatedObjects.Add(table);
            var so = new SerializedObject(table);
            SerializedProperty rows = so.FindProperty("_rows");
            rows.arraySize = 1;
            SerializedProperty row = rows.GetArrayElementAtIndex(0);
            row.FindPropertyRelative("_rowName").stringValue = DamageRow;
            SerializedProperty keys = row.FindPropertyRelative("_curve._keys");
            keys.arraySize = 1;
            keys.GetArrayElementAtIndex(0).FindPropertyRelative("_time").floatValue = 1f;
            keys.GetArrayElementAtIndex(0).FindPropertyRelative("_value").floatValue = 1f;
            so.ApplyModifiedPropertiesWithoutUndo();
            return table;
        }

        private static void SetField(object target, string name, object value)
        {
            FieldInfo field = null;
            for (Type type = target.GetType(); type != null && field == null; type = type.BaseType)
            {
                field = type.GetField(name, InstanceFields);
            }

            if (field == null)
            {
                throw new MissingFieldException(target.GetType().Name, name);
            }

            field.SetValue(target, value);
        }
    }
}
