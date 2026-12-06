using System;
using System.Collections.Generic;
using System.Reflection;
using Core.AbilitySystem;
using Core.AbilitySystem.Attribute;
using Core.AbilitySystem.Editor;
using Core.AbilitySystem.Effect;
using Core.AbilitySystem.Tag;
using Core.Common;
using Core.Common.Curve;
using Game.Character;
using UnityEditor;
using UnityEngine;

namespace Test.Editor
{
    // 클릭 한 번으로 CustomCalculationClass magnitude(계산 클래스 GameplayModMagnitudeCalculation)를 검증하는 에디터 전용 셀프체크(Play 모드 불필요).
    // A: 계산식·레벨 / B: Final Lookup Curve / C: 캡처(Source·Target·live·snapshot·없음·정의 밖) / D: 계산 클래스 이름 오류·바뀜
    // G: Execution Calculation Modifier / H: 디버그 인스펙터 공급원 / I: 계산 클래스 헬퍼(SetByCaller·Source/Target 태그)
    // 기대값 근거는 UE 5.8 GameplayEffect.cpp·GameplayModMagnitudeCalculation.cpp — 케이스 표는 dev-docs/local/test/gameplay-effect/qa-2026-12-02-custom-calculation.md.
    public static class CustomCalculationSelfCheck
    {
        private const string GeName = "GE_CustomCalculationSelfCheck";
        private const string LevelRow = "Level";
        private const string FinalRow = "Final";
        private const float Eps = 0.001f;

        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags NonPublicStatic = BindingFlags.Static | BindingFlags.NonPublic;

        [NativeTag] private static readonly NativeGameplayTag SetByCallerTag = new("Test.CustomCalculation.SetByCaller");
        [NativeTag] private static readonly NativeGameplayTag ActorTag = new("Test.CustomCalculation.Actor");
        [NativeTag] private static readonly NativeGameplayTag SpecTag = new("Test.CustomCalculation.Spec");

        // ── 테스트용 계산 클래스 ──

        private sealed class ConstantTenCalculation : GameplayModMagnitudeCalculation
        {
            public override float CalculateBaseMagnitude(GameplayEffectSpec spec)
            {
                return 10f;
            }
        }

        private sealed class ConstantTwentyCalculation : GameplayModMagnitudeCalculation
        {
            public override float CalculateBaseMagnitude(GameplayEffectSpec spec)
            {
                return 20f;
            }
        }

        private sealed class SourceAttackLiveCalculation : GameplayModMagnitudeCalculation
        {
            public static readonly GameplayEffectAttributeCaptureDefinition AttackLive = new(CharacterAttributeSet.AttackAttribute, AttributeCaptureSource.Source, false);

            public SourceAttackLiveCalculation()
            {
                RelevantAttributesToCapture.Add(AttackLive);
            }

            public override float CalculateBaseMagnitude(GameplayEffectSpec spec)
            {
                GetCapturedAttributeMagnitude(AttackLive, spec, MakeEvaluationParameters(spec), out float attack);
                return attack * 2f;
            }
        }

        private sealed class SourceAttackSnapshotCalculation : GameplayModMagnitudeCalculation
        {
            public static readonly GameplayEffectAttributeCaptureDefinition AttackSnapshot = new(CharacterAttributeSet.AttackAttribute, AttributeCaptureSource.Source, true);

            public SourceAttackSnapshotCalculation()
            {
                RelevantAttributesToCapture.Add(AttackSnapshot);
            }

            public override float CalculateBaseMagnitude(GameplayEffectSpec spec)
            {
                GetCapturedAttributeMagnitude(AttackSnapshot, spec, MakeEvaluationParameters(spec), out float attack);
                return attack * 2f;
            }
        }

        private sealed class TargetStaminaCalculation : GameplayModMagnitudeCalculation
        {
            public static readonly GameplayEffectAttributeCaptureDefinition StaminaTarget = new(CharacterAttributeSet.StaminaAttribute, AttributeCaptureSource.Target, true);

            public TargetStaminaCalculation()
            {
                RelevantAttributesToCapture.Add(StaminaTarget);
            }

            public override float CalculateBaseMagnitude(GameplayEffectSpec spec)
            {
                GetCapturedAttributeMagnitude(StaminaTarget, spec, MakeEvaluationParameters(spec), out float stamina);
                return stamina;
            }
        }

        private sealed class SetByCallerCalculation : GameplayModMagnitudeCalculation
        {
            public override float CalculateBaseMagnitude(GameplayEffectSpec spec)
            {
                return GetSetByCallerMagnitudeByTag(spec, SetByCallerTag.GetTag());
            }
        }

        // 태그 헬퍼 6개가 각자 맞는 쪽 태그를 돌려주면 비트 하나씩 선다 — 전부 맞으면 63
        private sealed class TagHelperCalculation : GameplayModMagnitudeCalculation
        {
            public override float CalculateBaseMagnitude(GameplayEffectSpec spec)
            {
                GameplayTag actorTag = ActorTag.GetTag();
                GameplayTag specTag = SpecTag.GetTag();

                int bits = 0;
                bits |= HasOnly(GetSourceActorTags(spec), actorTag, specTag) ? 1 : 0;
                bits |= HasOnly(GetSourceSpecTags(spec), specTag, actorTag) ? 2 : 0;
                bits |= HasBoth(GetSourceAggregatedTags(spec), actorTag, specTag) ? 4 : 0;
                bits |= HasOnly(GetTargetActorTags(spec), actorTag, specTag) ? 8 : 0;
                bits |= HasOnly(GetTargetSpecTags(spec), specTag, actorTag) ? 16 : 0;
                bits |= HasBoth(GetTargetAggregatedTags(spec), actorTag, specTag) ? 32 : 0;
                return bits;
            }

            private static bool HasOnly(IReadOnlyGameplayTagContainer tags, GameplayTag expected, GameplayTag unexpected)
            {
                return tags.HasTagExact(expected) && !tags.HasTagExact(unexpected);
            }

            private static bool HasBoth(IReadOnlyGameplayTagContainer tags, GameplayTag first, GameplayTag second)
            {
                return tags.HasTagExact(first) && tags.HasTagExact(second);
            }
        }

        // 캡처 정의를 등록하지 않고 조회한다 — 정의 밖 조회의 진단 신호를 본다
        private sealed class UndeclaredCaptureCalculation : GameplayModMagnitudeCalculation
        {
            public static bool LastResult = true;

            public override float CalculateBaseMagnitude(GameplayEffectSpec spec)
            {
                LastResult = GetCapturedAttributeMagnitude(SourceAttackLiveCalculation.AttackLive, spec, MakeEvaluationParameters(spec), out float attack);
                return attack;
            }
        }

        [MenuItem("Tools/Ability System/Run Custom Calculation Self-Check")]
        public static void Run()
        {
            int passed = 0;
            int failed = 0;

            void Check(string label, bool condition)
            {
                if (condition)
                {
                    passed++;
                    Debug.Log($"[CustomCalculation PASS] {label}");
                }
                else
                {
                    failed++;
                    Debug.LogError($"[CustomCalculation FAIL] {label}");
                }
            }

            // 진단 신호(경고·에러)가 실제로 나는지·몇 번인지 세려고 로그를 엿듣는다
            var logs = new List<(LogType Type, string Message)>();
            void OnLog(string message, string stackTrace, LogType type)
            {
                if ((type == LogType.Warning || type == LogType.Error) && !message.StartsWith("[CustomCalculation PASS]") && !message.StartsWith("[CustomCalculation FAIL]"))
                {
                    logs.Add((type, message));
                }
            }

            CurveTable table = MakeTable();
            GameObject go = new GameObject("CustomCalculationSelfCheck_Temp");
            Application.logMessageReceived += OnLog;
            try
            {
                AbilitySystemComponent asc = go.AddComponent<AbilitySystemComponent>();
                EnsureInitialized(asc);
                asc.AddSpawnedAttribute(new CharacterAttributeSet());

                RunFormulaChecks(asc, table, logs, Check);
                RunFinalLookupCurveChecks(asc, table, logs, Check);
                RunCaptureChecks(asc, logs, Check);
                RunClassNameChecks(asc, logs, Check);
                RunCalculationModifierChecks(asc, Check);
                RunInspectorOriginChecks(asc, Check);
                RunHelperChecks(asc, logs, Check);
            }
            catch (Exception e)
            {
                Exception inner = e is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : e;
                Check($"검사 중 예외: {inner.GetType().Name} — {inner.Message}\n{inner.StackTrace}", false);
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(table);
            }

            Debug.Log($"[CustomCalculation Self-Check] passed {passed} / failed {failed}");
        }

        // ── A. 계산식·레벨 ──
        private static void RunFormulaChecks(AbilitySystemComponent asc, CurveTable table, List<(LogType Type, string Message)> logs, Action<string, bool> check)
        {
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            asc.SetAttributeBaseValue(speed, 0f);

            logs.Clear();
            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeCustomModifier(speed, typeof(ConstantTenCalculation), new ScalableFloat(2f), new ScalableFloat(3f), new ScalableFloat(4f)));
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge);
            check("A-1 Base 10, Coef 2, Pre 3, Post 4 → Speed 2 × (10 + 3) + 4 = 30, 경고 0", Approx(asc.GetAttributeCurrentValue(speed), 30f) && logs.Count == 0);
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);

            var levelCoefficient = new ScalableFloat(1f, new CurveTableRowHandle(table, LevelRow));
            ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeCustomModifier(speed, typeof(ConstantTenCalculation), levelCoefficient, new ScalableFloat(0f), new ScalableFloat(0f)));
            handle = asc.ApplyGameplayEffectToSelf(ge, default, 5f);
            check("A-2 Coef = 1 × 커브, 레벨 5 → Speed 10 × 3 = 30", Approx(asc.GetAttributeCurrentValue(speed), 30f));
            asc.RemoveActiveGameplayEffect(handle);

            handle = asc.ApplyGameplayEffectToSelf(ge, default, 1f);
            asc.SetActiveGameplayEffectLevel(handle, 5f);
            check("A-3 레벨 1 적용 뒤 레벨 5로 변경 → Speed 10 → 30", Approx(asc.GetAttributeCurrentValue(speed), 30f));
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);

            ge = MakeGameplayEffect(GameplayEffectType.Instant, MakeCustomModifier(speed, typeof(ConstantTenCalculation), new ScalableFloat(0.7f), new ScalableFloat(0f), new ScalableFloat(0f)));
            asc.ApplyGameplayEffectToSelf(ge);
            check("A-4 Instant, Base 10 × 0.7 → Speed Base 0 + 7", Approx(asc.GetAttributeBaseValue(speed), 7f));
            asc.SetAttributeBaseValue(speed, 0f);
            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── B. Final Lookup Curve ──
        // Final: Linear (1,10)(5,50) — 입력 3이면 30
        private static void RunFinalLookupCurveChecks(AbilitySystemComponent asc, CurveTable table, List<(LogType Type, string Message)> logs, Action<string, bool> check)
        {
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            asc.SetAttributeBaseValue(speed, 0f);

            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeCustomModifier(speed, typeof(ConstantTenCalculation), new ScalableFloat(0.3f), new ScalableFloat(0f), new ScalableFloat(0f), new CurveTableRowHandle(table, FinalRow)));
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge);
            check("B-1 식 결과 3 → Final 커브(1,10)(5,50)에 넣어 Speed 30", Approx(asc.GetAttributeCurrentValue(speed), 30f));
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);

            logs.Clear();
            ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeCustomModifier(speed, typeof(ConstantTenCalculation), new ScalableFloat(0.3f), new ScalableFloat(0f), new ScalableFloat(0f), new CurveTableRowHandle(table, "NoSuchRow")));
            handle = asc.ApplyGameplayEffectToSelf(ge);
            check($"B-2 없는 행 → 식 결과 그대로 Speed 3, 경고에 행 이름 (경고 {logs.Count})", Approx(asc.GetAttributeCurrentValue(speed), 3f) && logs.Exists(l => l.Type == LogType.Warning && l.Message.Contains("NoSuchRow")));
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── C. 캡처 ──
        private static void RunCaptureChecks(AbilitySystemComponent asc, List<(LogType Type, string Message)> logs, Action<string, bool> check)
        {
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            GameplayAttributeHandle attack = CharacterAttributeSet.AttackAttribute;
            GameplayAttributeHandle stamina = CharacterAttributeSet.StaminaAttribute;
            asc.SetAttributeBaseValue(speed, 0f);
            asc.SetAttributeBaseValue(attack, 20f);
            asc.SetAttributeBaseValue(stamina, 50f);

            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeCustomModifier(speed, typeof(SourceAttackLiveCalculation)));
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge);
            check("C-1 Source Attack 20 캡처, 계산 = Attack × 2 → Speed 40", Approx(asc.GetAttributeCurrentValue(speed), 40f));

            asc.SetAttributeBaseValue(attack, 35f);
            check("C-3 non-snapshot: 적용 뒤 Attack 35 → Speed 70 (다시 계산)", Approx(asc.GetAttributeCurrentValue(speed), 70f));

            asc.RemoveActiveGameplayEffect(handle);
            asc.SetAttributeBaseValue(attack, 20f);
            check("C-5 제거 뒤 Attack을 바꿔도 Speed = Base 0", Approx(asc.GetAttributeCurrentValue(speed), 0f));
            UnityEngine.Object.DestroyImmediate(ge);

            ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeCustomModifier(speed, typeof(SourceAttackSnapshotCalculation)));
            handle = asc.ApplyGameplayEffectToSelf(ge);
            asc.SetAttributeBaseValue(attack, 35f);
            check("C-4 snapshot: 적용 뒤 Attack 35로 바꿔도 Speed 40 유지", Approx(asc.GetAttributeCurrentValue(speed), 40f));
            asc.RemoveActiveGameplayEffect(handle);
            asc.SetAttributeBaseValue(attack, 20f);
            UnityEngine.Object.DestroyImmediate(ge);

            ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeCustomModifier(speed, typeof(TargetStaminaCalculation)));
            handle = asc.ApplyGameplayEffectToSelf(ge);
            check("C-2 Target Stamina 50 캡처 → Speed 50", Approx(asc.GetAttributeCurrentValue(speed), 50f));
            asc.RemoveActiveGameplayEffect(handle);

            // 대상에 어트리뷰트 Set이 없어도 UE처럼 aggregator를 만들어 캡처는 유효 — 값 0으로 계산된다(실패 아님)
            GameObject otherGo = new GameObject("CustomCalculationSelfCheck_NoSet");
            try
            {
                AbilitySystemComponent noSet = otherGo.AddComponent<AbilitySystemComponent>();
                EnsureInitialized(noSet);
                logs.Clear();
                ActiveGameplayEffectHandle noSetHandle = asc.ApplyGameplayEffectToTarget(ge, noSet);
                ActiveGameplayEffect noSetActive = noSet.GetActiveGameplayEffect(noSetHandle);
                float evaluated = noSetActive != null ? noSetActive.Spec.Modifiers[0].EvaluatedMagnitude : float.NaN;
                check($"C-6a 대상에 Stamina Set 없음 → 캡처 유효, 계산값 0, Spec 실패 경고 0 (값 {evaluated}, 로그 {Describe(logs)})", Approx(evaluated, 0f) && CountSpecFailures(logs) == 0);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(otherGo);
            }

            UnityEngine.Object.DestroyImmediate(ge);

            // Source(Instigator)가 없으면 Source 캡처가 무효라 계산 실패
            logs.Clear();
            ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeCustomModifier(speed, typeof(SourceAttackLiveCalculation)));
            handle = asc.ApplyGameplayEffectSpecToSelf(new GameplayEffectSpec(ge));
            check($"C-6b Instigator 없는 Spec → Source 캡처 무효, Speed 0, Spec 실패 경고 1 이상 (로그 {Describe(logs)})", Approx(asc.GetAttributeCurrentValue(speed), 0f) && CountSpecFailures(logs) >= 1);
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);

            logs.Clear();
            UndeclaredCaptureCalculation.LastResult = true;
            ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeCustomModifier(speed, typeof(UndeclaredCaptureCalculation)));
            handle = asc.ApplyGameplayEffectToSelf(ge);
            int errors = logs.FindAll(l => l.Type == LogType.Error && l.Message.Contains(nameof(UndeclaredCaptureCalculation))).Count;
            check($"C-7 정의 밖 캡처 조회 → false, 계산 클래스 이름이 든 에러 1 (에러 {errors})", !UndeclaredCaptureCalculation.LastResult && errors == 1);
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── D. 계산 클래스 이름 오류·바뀜 ──
        private static void RunClassNameChecks(AbilitySystemComponent asc, List<(LogType Type, string Message)> logs, Action<string, bool> check)
        {
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            asc.SetAttributeBaseValue(speed, 0f);

            logs.Clear();
            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeCustomModifier(speed, string.Empty));
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge);
            check($"D-1 클래스 빈칸 → Speed 0, Spec 계산 실패 경고 1, 해석 경고 0 (로그 {Describe(logs)})", Approx(asc.GetAttributeCurrentValue(speed), 0f) && CountSpecFailures(logs) == 1 && CountResolveWarnings(logs) == 0);
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);

            logs.Clear();
            GameplayModifier missingModifier = MakeCustomModifier(speed, "NoSuch.Calculation, NoSuchAssembly");
            ge = MakeGameplayEffect(GameplayEffectType.Infinite, missingModifier);
            handle = asc.ApplyGameplayEffectToSelf(ge);
            bool nameInWarning = logs.Exists(l => IsResolveWarning(l) && l.Message.Contains("NoSuch.Calculation"));
            check($"D-2 없는 타입 → Speed 0, 해석 경고 1(이름 포함), Spec 계산 실패 경고 (로그 {Describe(logs)})", Approx(asc.GetAttributeCurrentValue(speed), 0f) && CountResolveWarnings(logs) == 1 && nameInWarning && CountSpecFailures(logs) >= 1);

            logs.Clear();
            asc.SetActiveGameplayEffectLevel(handle, 2f);
            check($"D-4 같은 이름으로 다시 계산 → 해석 경고 추가 0, Spec 경고는 다시 남음 (로그 {Describe(logs)})", CountResolveWarnings(logs) == 0 && CountSpecFailures(logs) >= 1);
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);

            logs.Clear();
            ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeCustomModifier(speed, typeof(GameplayModMagnitudeCalculation).AssemblyQualifiedName), MakeCustomModifier(speed, typeof(CharacterAttributeSet).AssemblyQualifiedName));
            handle = asc.ApplyGameplayEffectToSelf(ge);
            check($"D-3 추상 베이스(해석은 되나 인스턴스 불가) / 계산 클래스가 아닌 타입 → Speed 0, 해석 경고 1(아닌 타입만), Spec 계산 실패 경고 2 (로그 {Describe(logs)})", Approx(asc.GetAttributeCurrentValue(speed), 0f) && CountResolveWarnings(logs) == 1 && CountSpecFailures(logs) == 2);
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);

            // 에디터에서 계산 클래스를 바꾼 것처럼 같은 데이터 객체의 이름만 바꾼다
            GameplayModifier modifier = MakeCustomModifier(speed, typeof(ConstantTenCalculation));
            ge = MakeGameplayEffect(GameplayEffectType.Infinite, modifier);
            handle = asc.ApplyGameplayEffectToSelf(ge);
            bool before = Approx(asc.GetAttributeCurrentValue(speed), 10f);
            asc.RemoveActiveGameplayEffect(handle);
            CustomCalculationBasedFloat custom = GetCustomMagnitude(modifier);
            SetPrivateField(custom, "_calculationClass", new SubclassOf<GameplayModMagnitudeCalculation>(typeof(ConstantTwentyCalculation).AssemblyQualifiedName));
            handle = asc.ApplyGameplayEffectToSelf(ge);
            check("D-5 같은 데이터의 계산 클래스 이름을 바꿈 → 10에서 새 클래스 값 20", before && Approx(asc.GetAttributeCurrentValue(speed), 20f));
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── G. Execution의 Calculation Modifier가 Custom ──
        // SpeedBoostExecution: Speed Base += (Health(Target) + Stamina(Source live)) × 0.01 + 10
        private static void RunCalculationModifierChecks(AbilitySystemComponent asc, Action<string, bool> check)
        {
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            asc.SetAttributeBaseValue(speed, 0f);
            asc.SetAttributeBaseValue(CharacterAttributeSet.HealthAttribute, 100f);
            asc.SetAttributeBaseValue(CharacterAttributeSet.StaminaAttribute, 50f);
            asc.SetAttributeBaseValue(CharacterAttributeSet.AttackAttribute, 20f);

            // Stamina 캡처에 AddBase(Attack × 2 = 40) → (100 + 90) × 0.01 + 10 = 11.9
            var scopedModifier = new GameplayEffectExecutionScopedModifierInfo();
            SetPrivateField(scopedModifier, "_capturedAttribute", SpeedBoostExecution.StaminaDef);
            SetPrivateField(scopedModifier, "_modifierOp", GameplayModifierOperation.AddBase);
            SetPrivateField(scopedModifier, "_modifierMagnitude", MakeCustomMagnitude(typeof(SourceAttackLiveCalculation).AssemblyQualifiedName, new ScalableFloat(1f), new ScalableFloat(0f), new ScalableFloat(0f), default));

            var executionDefinition = new GameplayEffectExecutionDefinition();
            SetPrivateField(executionDefinition, "_calculationClass", new SubclassOf<GameplayEffectExecution>(typeof(SpeedBoostExecution).AssemblyQualifiedName));
            SetPrivateField(executionDefinition, "_calculationModifiers", new List<GameplayEffectExecutionScopedModifierInfo> { scopedModifier });

            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Instant);
            SetPrivateField(ge, "_executions", new List<GameplayEffectExecutionDefinition> { executionDefinition });

            GameplayEffectSpec spec = asc.MakeOutgoingSpec(ge, default, 1f);
            bool registered = spec.CapturedRelevantAttributes.FindCaptureSpecByDefinition(SourceAttackLiveCalculation.AttackLive, true).IsValid;
            asc.ApplyGameplayEffectSpecToSelf(spec);
            check($"G-1 Calculation Modifier가 Custom(Attack × 2) → Attack 캡처 등록됨, Speed Base 11.9 (실제 {asc.GetAttributeBaseValue(speed)})", registered && Approx(asc.GetAttributeBaseValue(speed), 11.9f));
            asc.SetAttributeBaseValue(speed, 0f);
            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── H. 디버그 인스펙터의 캡처 공급원 ──
        private static void RunInspectorOriginChecks(AbilitySystemComponent asc, Action<string, bool> check)
        {
            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeCustomModifier(CharacterAttributeSet.SpeedAttribute, typeof(SourceAttackLiveCalculation)));
            GameplayEffectSpec spec = asc.MakeOutgoingSpec(ge, default, 1f);
            MethodInfo resolve = typeof(AbilitySystemInspectorGUI).GetMethod("ResolveCaptureOrigin", NonPublicStatic);
            string origin = (string)resolve.Invoke(null, new object[] { spec, SourceAttackLiveCalculation.AttackLive });
            check($"H-1 계산 클래스가 등록한 캡처의 공급원 = \"Modifier[0]\" (실제 \"{origin}\")", origin == "Modifier[0]");
            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── I. 계산 클래스 헬퍼 ──
        private static void RunHelperChecks(AbilitySystemComponent asc, List<(LogType Type, string Message)> logs, Action<string, bool> check)
        {
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            asc.SetAttributeBaseValue(speed, 0f);

            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeCustomModifier(speed, typeof(SetByCallerCalculation)));
            GameplayEffectSpec spec = asc.MakeOutgoingSpec(ge);
            spec.SetSetByCallerMagnitude(SetByCallerTag.GetTag(), 7f);
            logs.Clear();
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectSpecToSelf(spec);
            check($"I-1 SetByCaller 7 → Speed 7, 경고 0 ({Describe(logs)})", Approx(asc.GetAttributeCurrentValue(speed), 7f) && logs.Count == 0);
            asc.RemoveActiveGameplayEffect(handle);

            logs.Clear();
            handle = asc.ApplyGameplayEffectToSelf(ge);
            int missingErrors = logs.FindAll(l => l.Type == LogType.Error && l.Message.StartsWith("[GESpec]") && l.Message.Contains("SetByCaller")).Count;
            check($"I-2 SetByCaller 값 없음 → Speed 0, SetByCaller 에러 남김 (에러 {missingErrors})", Approx(asc.GetAttributeCurrentValue(speed), 0f) && missingErrors > 0);
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);

            GameplayTag actorTag = ActorTag.GetTag();
            GameplayTag specTag = SpecTag.GetTag();
            asc.AddLooseGameplayTag(actorTag);
            ge = MakeGameplayEffect(GameplayEffectType.Instant, MakeCustomModifier(speed, typeof(TagHelperCalculation)));
            spec = asc.MakeOutgoingSpec(ge);
            TagContainerAggregator capturedSourceTags = spec.CapturedSourceTags;
            TagContainerAggregator capturedTargetTags = spec.CapturedTargetTags;
            GameplayTagContainer sourceSpecTags = capturedSourceTags.GetSpecTags();
            GameplayTagContainer targetSpecTags = capturedTargetTags.GetSpecTags();
            sourceSpecTags.AddTag(specTag);
            targetSpecTags.AddTag(specTag);
            asc.ApplyGameplayEffectSpecToSelf(spec);
            float bits = asc.GetAttributeBaseValue(speed);
            check($"I-3 액터 태그(ASC 소유)·Spec 태그를 헬퍼 6개가 맞는 쪽에서 돌려줌 → 63 (실제 {bits})", Approx(bits, 63f));
            asc.RemoveLooseGameplayTag(actorTag);
            asc.SetAttributeBaseValue(speed, 0f);

            capturedSourceTags.GetAggregatedTags();
            capturedSourceTags.GetReadOnlyActorTags();
            capturedSourceTags.GetReadOnlySpecTags();
            bool validAfterReadOnly = IsAggregatedCacheValid(capturedSourceTags);
            capturedSourceTags.GetActorTags();
            bool validAfterMutable = IsAggregatedCacheValid(capturedSourceTags);
            check("I-4 읽기 전용 getter는 합친 태그 캐시를 유지, 수정 getter는 무효화", validAfterReadOnly && !validAfterMutable);
            UnityEngine.Object.DestroyImmediate(ge);
        }

        private static bool IsAggregatedCacheValid(TagContainerAggregator aggregator)
        {
            FieldInfo field = typeof(TagContainerAggregator).GetField("_cacheIsValid", NonPublicInstance);
            return field != null && (bool)field.GetValue(aggregator);
        }

        private static AggregatorEvaluateParameters MakeEvaluationParameters(GameplayEffectSpec spec)
        {
            TagContainerAggregator capturedSourceTags = spec.CapturedSourceTags;
            TagContainerAggregator capturedTargetTags = spec.CapturedTargetTags;
            return new AggregatorEvaluateParameters(capturedSourceTags.GetAggregatedTags(), capturedTargetTags.GetAggregatedTags());
        }

        private static int CountSpecFailures(List<(LogType Type, string Message)> logs)
        {
            return logs.FindAll(l => l.Type == LogType.Warning && l.Message.StartsWith("[GESpec]") && l.Message.Contains("Calculation Failed")).Count;
        }

        private static int CountResolveWarnings(List<(LogType Type, string Message)> logs)
        {
            return logs.FindAll(IsResolveWarning).Count;
        }

        // 계산 클래스 해석 경고(SubclassOf) — 정의를 만들 때(역직렬화·생성) 한 번, 해석할 기반 타입 이름이 붙는다
        private static bool IsResolveWarning((LogType Type, string Message) log)
        {
            return log.Type == LogType.Warning && log.Message.StartsWith($"[{nameof(GameplayModMagnitudeCalculation)}]") && log.Message.Contains("클래스 해석 실패");
        }

        private static string Describe(List<(LogType Type, string Message)> logs)
        {
            return $"Spec 실패 {CountSpecFailures(logs)}, 해석 {CountResolveWarnings(logs)}, 전체 {logs.Count}";
        }

        private static CurveTable MakeTable()
        {
            CurveTable table = ScriptableObject.CreateInstance<CurveTable>();
            table.name = "CT_CustomCalculationSelfCheck";
            var so = new SerializedObject(table);
            SerializedProperty rows = so.FindProperty("_rows");
            AddRow(rows, LevelRow, new Vector2(1f, 1f), new Vector2(5f, 3f));
            AddRow(rows, FinalRow, new Vector2(1f, 10f), new Vector2(5f, 50f));
            so.ApplyModifiedPropertiesWithoutUndo();
            return table;
        }

        private static void AddRow(SerializedProperty rows, string rowName, params Vector2[] keys)
        {
            rows.arraySize++;
            SerializedProperty row = rows.GetArrayElementAtIndex(rows.arraySize - 1);
            row.FindPropertyRelative("_rowName").stringValue = rowName;
            row.FindPropertyRelative("_curve._interpMode").enumValueIndex = (int)CurveInterpMode.Linear;
            SerializedProperty keysProperty = row.FindPropertyRelative("_curve._keys");
            keysProperty.arraySize = keys.Length;
            for (int i = 0; i < keys.Length; i++)
            {
                SerializedProperty key = keysProperty.GetArrayElementAtIndex(i);
                key.FindPropertyRelative("_time").floatValue = keys[i].x;
                key.FindPropertyRelative("_value").floatValue = keys[i].y;
            }
        }

        private static GameplayModifier MakeCustomModifier(GameplayAttributeHandle target, Type calculationClass)
        {
            return MakeCustomModifier(target, calculationClass.AssemblyQualifiedName);
        }

        private static GameplayModifier MakeCustomModifier(GameplayAttributeHandle target, Type calculationClass, ScalableFloat coefficient, ScalableFloat pre, ScalableFloat post, CurveTableRowHandle finalLookupCurve = default)
        {
            return MakeCustomModifier(target, calculationClass.AssemblyQualifiedName, coefficient, pre, post, finalLookupCurve);
        }

        private static GameplayModifier MakeCustomModifier(GameplayAttributeHandle target, string calculationClassName)
        {
            return MakeCustomModifier(target, calculationClassName, new ScalableFloat(1f), new ScalableFloat(0f), new ScalableFloat(0f));
        }

        private static GameplayModifier MakeCustomModifier(GameplayAttributeHandle target, string calculationClassName, ScalableFloat coefficient, ScalableFloat pre, ScalableFloat post, CurveTableRowHandle finalLookupCurve = default)
        {
            object boxed = GameplayModifier.CreateDefault();
            SetPrivateField(boxed, "_attribute", new GameplayAttribute(target));
            SetPrivateField(boxed, "_operation", GameplayModifierOperation.AddBase);
            SetPrivateField(boxed, "_modifierMagnitude", MakeCustomMagnitude(calculationClassName, coefficient, pre, post, finalLookupCurve));
            return (GameplayModifier)boxed;
        }

        private static GameplayEffectModifierMagnitude MakeCustomMagnitude(string calculationClassName, ScalableFloat coefficient, ScalableFloat pre, ScalableFloat post, CurveTableRowHandle finalLookupCurve)
        {
            var custom = new CustomCalculationBasedFloat();
            SetPrivateField(custom, "_calculationClass", new SubclassOf<GameplayModMagnitudeCalculation>(calculationClassName));
            SetPrivateField(custom, "_coefficient", coefficient);
            SetPrivateField(custom, "_preMultiplyAdditive", pre);
            SetPrivateField(custom, "_postMultiplyAdditive", post);
            SetPrivateField(custom, "_finalLookupCurve", finalLookupCurve);

            object magnitudeBoxed = GameplayEffectModifierMagnitude.CreateDefault();
            SetPrivateField(magnitudeBoxed, "_magnitudeCalculationType", MagnitudeCalculationType.CustomCalculationClass);
            SetPrivateField(magnitudeBoxed, "_customMagnitude", custom);
            return (GameplayEffectModifierMagnitude)magnitudeBoxed;
        }

        private static CustomCalculationBasedFloat GetCustomMagnitude(GameplayModifier modifier)
        {
            GameplayEffectModifierMagnitude magnitude = modifier.ModifierMagnitude;
            return (CustomCalculationBasedFloat)typeof(GameplayEffectModifierMagnitude).GetField("_customMagnitude", NonPublicInstance).GetValue(magnitude);
        }

        private static GameplayEffectAsset MakeGameplayEffect(GameplayEffectType type, params GameplayModifier[] modifiers)
        {
            GameplayEffectAsset ge = ScriptableObject.CreateInstance<GameplayEffectAsset>();
            ge.name = GeName;
            SetPrivateField(ge, "_type", type);
            SetPrivateField(ge, "_modifiers", new List<GameplayModifier>(modifiers));
            return ge;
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

        private static bool Approx(float a, float b)
        {
            return Mathf.Abs(a - b) < Eps;
        }
    }
}
