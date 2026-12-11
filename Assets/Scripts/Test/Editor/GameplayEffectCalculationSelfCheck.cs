using System;
using System.Collections.Generic;
using System.Reflection;
using Core.AbilitySystem;
using Core.AbilitySystem.Attribute;
using Core.AbilitySystem.Editor;
using Core.AbilitySystem.Effect;
using Core.AbilitySystem.Effect.Editor;
using Core.Common;
using Game.Character;
using UnityEditor;
using UnityEngine;

namespace Test.Editor
{
    // 클릭 한 번으로 GE 계산 클래스(Execution·MMC)의 타입당 공유 인스턴스와 Spec의 Execution 해석을 검증하는 에디터 전용 셀프체크(Play 모드 불필요).
    // I-1~2: 공유 인스턴스 조회 / I-3~4: Spec 생성·적용·Clone / I-5~7: 해석 실패·빈칸·이름 바뀜 / I-8~9: 디버그 인스펙터·에디터 후보 / I-10: 데모 Execution 선언 / I-11: MMC / I-12·X-2~8: Execution 출력 × 스택 수
    // 케이스 표는 dev-docs/local/test/gameplay-effect/qa-2026-12-05-execution-cdo.md, X는 qa-2026-12-10-factor-in-stack-count.md.
    public static class GameplayEffectCalculationSelfCheck
    {
        private const string GeName = "GE_CalculationSelfCheck";
        private const string MissingClassName = "NoSuch.Execution, NoSuchAssembly";
        private const float Eps = 0.001f;

        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags NonPublicStatic = BindingFlags.Static | BindingFlags.NonPublic;

        // ── 테스트용 계산 클래스 — 생성·실행 횟수를 센다 ──

        private sealed class CountingExecution : GameplayEffectExecution
        {
            public static readonly GameplayEffectAttributeCaptureDefinition StaminaDef = new(CharacterAttributeSet.StaminaAttribute, AttributeCaptureSource.Source, false);

            public static int ConstructedCount;
            public static int ExecutedCount;
            public static GameplayEffectExecution LastExecuted;

            public CountingExecution()
            {
                ConstructedCount++;
                RelevantAttributesToCapture.Add(StaminaDef);
            }

            public override void Execute(GameplayEffectExecutionParameters parameters, GameplayEffectExecutionOutput output)
            {
                ExecutedCount++;
                LastExecuted = this;
                output.AddOutputModifier(CharacterAttributeSet.SpeedAttribute, 1f, GameplayModifierOperation.AddBase);
            }
        }

        private sealed class SecondExecution : GameplayEffectExecution
        {
            public override void Execute(GameplayEffectExecutionParameters parameters, GameplayEffectExecutionOutput output)
            {
                output.AddOutputModifier(CharacterAttributeSet.SpeedAttribute, 100f, GameplayModifierOperation.AddBase);
            }
        }

        // 스택 수를 직접 곱하고 표시한다 — GE가 다시 쌓으면 스택²이 된다
        private sealed class ManualStackExecution : GameplayEffectExecution
        {
            public override void Execute(GameplayEffectExecutionParameters parameters, GameplayEffectExecutionOutput output)
            {
                GameplayEffectSpec spec = parameters.Spec;
                output.AddOutputModifier(CharacterAttributeSet.SpeedAttribute, 100f * spec.StackCount, GameplayModifierOperation.AddBase);
                output.MarkStackCountHandledManually();
            }
        }

        private sealed class MarkOnlyExecution : GameplayEffectExecution
        {
            public override void Execute(GameplayEffectExecutionParameters parameters, GameplayEffectExecutionOutput output)
            {
                output.AddOutputModifier(CharacterAttributeSet.SpeedAttribute, 100f, GameplayModifierOperation.AddBase);
                output.MarkStackCountHandledManually();
            }
        }

        private sealed class PlusOneExecution : GameplayEffectExecution
        {
            public override void Execute(GameplayEffectExecutionParameters parameters, GameplayEffectExecutionOutput output)
            {
                output.AddOutputModifier(CharacterAttributeSet.SpeedAttribute, 1f, GameplayModifierOperation.AddBase);
            }
        }

        private sealed class CountingCalculation : GameplayModMagnitudeCalculation
        {
            public static int ConstructedCount;

            public CountingCalculation()
            {
                ConstructedCount++;
            }

            public override float CalculateBaseMagnitude(GameplayEffectSpec spec)
            {
                return 5f;
            }
        }

        [MenuItem("Tools/Ability System/Run GE Calculation Self-Check")]
        public static void Run()
        {
            int passed = 0;
            int failed = 0;

            void Check(string label, bool condition)
            {
                if (condition)
                {
                    passed++;
                    Debug.Log($"[GECalculation PASS] {label}");
                }
                else
                {
                    failed++;
                    Debug.LogError($"[GECalculation FAIL] {label}");
                }
            }

            // 진단 신호(경고·에러)가 실제로 나는지·몇 번인지 세려고 로그를 엿듣는다
            var logs = new List<(LogType Type, string Message)>();
            void OnLog(string message, string stackTrace, LogType type)
            {
                if ((type == LogType.Warning || type == LogType.Error) && !message.StartsWith("[GECalculation PASS]") && !message.StartsWith("[GECalculation FAIL]"))
                {
                    logs.Add((type, message));
                }
            }

            GameObject go = new GameObject("GameplayEffectCalculationSelfCheck_Temp");
            Application.logMessageReceived += OnLog;
            try
            {
                AbilitySystemComponent asc = go.AddComponent<AbilitySystemComponent>();
                EnsureInitialized(asc);
                asc.AddSpawnedAttribute(new CharacterAttributeSet());

                RunDefaultObjectChecks(logs, Check);
                RunSpecChecks(asc, logs, Check);
                RunResolveChecks(asc, logs, Check);
                RunEditorChecks(asc, Check);
                RunDemoDeclarationChecks(Check);
                RunMagnitudeCalculationChecks(asc, Check);
                RunExecutionStackChecks(asc, logs, Check);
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
            }

            Debug.Log($"[GECalculation Self-Check] passed {passed} / failed {failed}");
        }

        // ── I-1~2. 공유 인스턴스 조회 ──
        private static void RunDefaultObjectChecks(List<(LogType Type, string Message)> logs, Action<string, bool> check)
        {
            var first = GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(typeof(CountingExecution));
            var second = GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(typeof(CountingExecution));
            var other = GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(typeof(SecondExecution));
            var calculation = GameplayEffectCalculation.GetDefaultObject<GameplayModMagnitudeCalculation>(typeof(CountingCalculation));
            check($"I-1 같은 타입 → 같은 인스턴스, 다른 타입 → 다른 인스턴스, 생성자 1회 (생성 {CountingExecution.ConstructedCount})", first is CountingExecution && ReferenceEquals(first, second) && other is SecondExecution && !ReferenceEquals(first, other) && calculation is CountingCalculation && CountingExecution.ConstructedCount == 1);

            logs.Clear();
            bool allNull = GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(null) == null
                && GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(typeof(GameplayEffectExecution)) == null
                && GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(typeof(CountingCalculation)) == null
                && GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(typeof(CharacterAttributeSet)) == null;
            check($"I-2 null·추상 베이스·다른 계열·계산 클래스 아님 → null, 경고 0 (로그 {logs.Count})", allNull && logs.Count == 0);
        }

        // ── I-3~4. Spec 생성·적용·Clone ──
        private static void RunSpecChecks(AbilitySystemComponent asc, List<(LogType Type, string Message)> logs, Action<string, bool> check)
        {
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            asc.SetAttributeBaseValue(speed, 0f);
            GameplayEffectAsset ge = MakeGameplayEffect(MakeExecution(typeof(CountingExecution).AssemblyQualifiedName));
            var defaultObject = GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(typeof(CountingExecution));
            int constructedBefore = CountingExecution.ConstructedCount;
            int executedBefore = CountingExecution.ExecutedCount;

            logs.Clear();
            GameplayEffectSpec specA = asc.MakeOutgoingSpec(ge, default, 1f);
            GameplayEffectSpec specB = asc.MakeOutgoingSpec(ge, default, 1f);
            bool registered = IsCaptureRegistered(specA, CountingExecution.StaminaDef) && IsCaptureRegistered(specB, CountingExecution.StaminaDef);
            asc.ApplyGameplayEffectSpecToSelf(specA);
            asc.ApplyGameplayEffectSpecToSelf(specB);
            int executed = CountingExecution.ExecutedCount - executedBefore;
            int constructed = CountingExecution.ConstructedCount - constructedBefore;
            float speedValue = asc.GetAttributeBaseValue(speed);
            check($"I-3 Spec 2개 생성·적용 → 둘 다 캡처 등록, 실행 2회(실제 {executed}), 실행 인스턴스 = 공유 인스턴스, 생성 추가 0(실제 {constructed}), Speed 2(실제 {speedValue}), 경고 0(실제 {logs.Count})", registered && executed == 2 && ReferenceEquals(CountingExecution.LastExecuted, defaultObject) && constructed == 0 && Approx(speedValue, 2f) && logs.Count == 0);

            GameplayEffectSpec clone = specA.Clone();
            executedBefore = CountingExecution.ExecutedCount;
            asc.ApplyGameplayEffectSpecToSelf(clone);
            check($"I-4 Clone한 Spec 적용 → 실행 1회, 캡처 등록 유지 (Speed {asc.GetAttributeBaseValue(speed)})", CountingExecution.ExecutedCount - executedBefore == 1 && IsCaptureRegistered(clone, CountingExecution.StaminaDef) && Approx(asc.GetAttributeBaseValue(speed), 3f));

            asc.SetAttributeBaseValue(speed, 0f);
            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── I-5~7. 해석 실패·빈칸·이름 바뀜 ──
        private static void RunResolveChecks(AbilitySystemComponent asc, List<(LogType Type, string Message)> logs, Action<string, bool> check)
        {
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            asc.SetAttributeBaseValue(speed, 0f);

            logs.Clear();
            GameplayEffectAsset ge = MakeGameplayEffect(MakeExecution(MissingClassName), MakeExecution(typeof(CountingExecution).AssemblyQualifiedName));
            asc.ApplyGameplayEffectSpecToSelf(asc.MakeOutgoingSpec(ge, default, 1f));
            asc.ApplyGameplayEffectSpecToSelf(asc.MakeOutgoingSpec(ge, default, 1f));
            int resolveWarnings = logs.FindAll(l => IsResolveWarning(l) && l.Message.Contains("NoSuch.Execution")).Count;
            int specWarnings = logs.FindAll(l => IsSpecSkipWarning(l, 0)).Count;
            check($"I-5 없는 계산 클래스 + 정상 Execution, Spec 2회 → 해석 경고 1(AQN 포함, 실제 {resolveWarnings}), Spec 경고 2(GE 이름·0번, 실제 {specWarnings}), 정상 Execution 실행 Speed 2(실제 {asc.GetAttributeBaseValue(speed)}), 전체 경고 {logs.Count}", resolveWarnings == 1 && specWarnings == 2 && logs.Count == 3 && Approx(asc.GetAttributeBaseValue(speed), 2f));
            asc.SetAttributeBaseValue(speed, 0f);
            UnityEngine.Object.DestroyImmediate(ge);

            logs.Clear();
            ge = MakeGameplayEffect(MakeExecution(string.Empty));
            asc.ApplyGameplayEffectSpecToSelf(asc.MakeOutgoingSpec(ge, default, 1f));
            check($"I-6 계산 클래스 빈칸 → UE처럼 조용히 건너뜀: 경고 0, Speed 0 (로그 {Describe(logs)})", logs.Count == 0 && Approx(asc.GetAttributeBaseValue(speed), 0f));
            UnityEngine.Object.DestroyImmediate(ge);

            // 에디터에서 계산 클래스를 바꾼 것처럼 같은 정의 객체의 이름만 바꾼다
            GameplayEffectExecutionDefinition executionDefinition = MakeExecution(typeof(CountingExecution).AssemblyQualifiedName);
            ge = MakeGameplayEffect(executionDefinition);
            Type before = executionDefinition.CalculationClass;
            SetPrivateField(executionDefinition, "_calculationClass", new SubclassOf<GameplayEffectExecution>(typeof(SecondExecution).AssemblyQualifiedName));
            Type after = executionDefinition.CalculationClass;
            asc.ApplyGameplayEffectSpecToSelf(asc.MakeOutgoingSpec(ge, default, 1f));
            check($"I-7 같은 정의의 계산 클래스 이름을 바꿈 → Counting에서 Second로 다시 해석, 새 클래스가 실행 Speed 100 (실제 {asc.GetAttributeBaseValue(speed)})", before == typeof(CountingExecution) && after == typeof(SecondExecution) && Approx(asc.GetAttributeBaseValue(speed), 100f));
            asc.SetAttributeBaseValue(speed, 0f);
            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── I-8~9. 디버그 인스펙터 공급원·에디터 후보 ──
        private static void RunEditorChecks(AbilitySystemComponent asc, Action<string, bool> check)
        {
            GameplayEffectAsset ge = MakeGameplayEffect(MakeExecution(typeof(CountingExecution).AssemblyQualifiedName));
            GameplayEffectSpec spec = asc.MakeOutgoingSpec(ge, default, 1f);
            MethodInfo resolve = typeof(AbilitySystemInspectorGUI).GetMethod("ResolveCaptureOrigin", NonPublicStatic);
            string origin = (string)resolve.Invoke(null, new object[] { spec, CountingExecution.StaminaDef });
            check($"I-8 Execution이 선언한 캡처의 공급원 = \"{nameof(CountingExecution)}\" (실제 \"{origin}\")", origin == nameof(CountingExecution));
            UnityEngine.Object.DestroyImmediate(ge);

            MethodInfo getCandidates = typeof(GameplayEffectAssetDrawer).GetMethod("GetCaptureDefinitions", NonPublicStatic);
            object candidates = getCandidates.Invoke(null, new object[] { typeof(CountingExecution).AssemblyQualifiedName });
            var defaultObject = GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(typeof(CountingExecution));
            check("I-9 에디터 Backing Data 후보 = 공유 인스턴스의 캡처 목록(같은 목록)", ReferenceEquals(candidates, defaultObject.GetAttributeCaptureDefinitions()));
        }

        // ── I-10. 데모 Execution 선언이 변경 전 배열과 같은지 ──
        private static void RunDemoDeclarationChecks(Action<string, bool> check)
        {
            IReadOnlyList<GameplayEffectAttributeCaptureDefinition> damage = GetDefinitions(typeof(DamageExecution));
            bool damageSame = damage.Count == 2
                && damage[0].Equals(new GameplayEffectAttributeCaptureDefinition(CharacterAttributeSet.AttackAttribute, AttributeCaptureSource.Source, true))
                && damage[1].Equals(new GameplayEffectAttributeCaptureDefinition(CharacterAttributeSet.ShieldAttribute, AttributeCaptureSource.Target, false));
            IReadOnlyList<GameplayEffectAttributeCaptureDefinition> speedBoost = GetDefinitions(typeof(SpeedBoostExecution));
            bool speedBoostSame = speedBoost.Count == 2
                && speedBoost[0].Equals(new GameplayEffectAttributeCaptureDefinition(CharacterAttributeSet.HealthAttribute, AttributeCaptureSource.Target, true))
                && speedBoost[1].Equals(new GameplayEffectAttributeCaptureDefinition(CharacterAttributeSet.StaminaAttribute, AttributeCaptureSource.Source, false));
            check("I-10 Damage = [Attack Source snapshot, Shield Target live], SpeedBoost = [Health Target snapshot, Stamina Source live]", damageSame && speedBoostSame);
        }

        // ── I-11. MMC도 공유 인스턴스 ──
        private static void RunMagnitudeCalculationChecks(AbilitySystemComponent asc, Action<string, bool> check)
        {
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            asc.SetAttributeBaseValue(speed, 0f);
            GameplayEffectAsset ge = MakeGameplayEffect(MakeCustomModifier(speed, typeof(CountingCalculation).AssemblyQualifiedName));
            GameplayEffectCalculation.GetDefaultObject<GameplayModMagnitudeCalculation>(typeof(CountingCalculation));
            int constructedBefore = CountingCalculation.ConstructedCount;

            ActiveGameplayEffectHandle first = asc.ApplyGameplayEffectToSelf(ge);
            ActiveGameplayEffectHandle second = asc.ApplyGameplayEffectToSelf(ge);
            float current = asc.GetAttributeCurrentValue(speed);
            int constructed = CountingCalculation.ConstructedCount - constructedBefore;
            check($"I-11 MMC Modifier GE 두 번 적용 → 생성 추가 0(실제 {constructed}), Speed 10(실제 {current})", constructed == 0 && CountingCalculation.ConstructedCount == 1 && Approx(current, 10f));
            asc.RemoveActiveGameplayEffect(first);
            asc.RemoveActiveGameplayEffect(second);
            UnityEngine.Object.DestroyImmediate(ge);
        }

        // UE ExecuteActiveEffectsFrom(GameplayEffect.cpp:3138-3161) — Execution 출력 modifier도 스택 수만큼 쌓되, 출력에 MarkStackCountHandledManually가 표시되면 안 쌓는다.
        // GE의 bFactorInStackCount는 Execution 출력에 영향이 없다(:3153은 출력 표시만 본다).
        private static void RunExecutionStackChecks(AbilitySystemComponent asc, List<(LogType Type, string Message)> logs, Action<string, bool> check)
        {
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            logs.Clear();

            float stacked = ExecuteWithStackCount(asc, 3, true, typeof(SecondExecution));
            check($"I-12 (X-1) 스택 수 3인 Spec 실행 → Execution 출력(+100)도 3배, Speed 300 (실제 {stacked})", Approx(stacked, 300f));

            float manual = ExecuteWithStackCount(asc, 3, true, typeof(ManualStackExecution));
            check($"X-2 Execution이 100×스택 수를 내고 표시 → 다시 안 쌓음, Speed 300(쌓으면 900) (실제 {manual})", Approx(manual, 300f));

            float factorOff = ExecuteWithStackCount(asc, 3, false, typeof(SecondExecution));
            check($"X-3 GE 스택 수 반영 끔이어도 표시 안 한 Execution 출력은 3배, Speed 300 (실제 {factorOff})", Approx(factorOff, 300f));

            float factorOffMarked = ExecuteWithStackCount(asc, 3, false, typeof(MarkOnlyExecution));
            check($"X-4 끔 + 표시 → 한 번 값, Speed 100 (실제 {factorOffMarked})", Approx(factorOffMarked, 100f));

            float singleStack = ExecuteWithStackCount(asc, 1, true, typeof(MarkOnlyExecution));
            check($"X-5 스택 1 + 표시 → Speed 100 (실제 {singleStack})", Approx(singleStack, 100f));

            float perOutput = ExecuteWithStackCount(asc, 3, true, typeof(MarkOnlyExecution), typeof(PlusOneExecution));
            check($"X-6 Execution 둘 — 앞(+100) 표시, 뒤(+1) 표시 안 함, 스택 3 → 표시는 그 출력에만, Speed 103 (실제 {perOutput})", Approx(perOutput, 103f));

            check($"X-8 X-1~6 정상 경로에서 경고·에러 0 (로그 {logs.Count})", logs.Count == 0);

            logs.Clear();
            bool threw = false;
            bool marked = true;
            try
            {
                GameplayEffectExecutionOutput uncreated = default;
                uncreated.MarkStackCountHandledManually();
                marked = uncreated.IsStackCountHandledManually;
            }
            catch (Exception)
            {
                threw = true;
            }

            int markWarnings = logs.FindAll(l => l.Type == LogType.Warning && l.Message.StartsWith("[GEExecutionOutput]")).Count;
            check($"X-7 Create() 없이 만든 출력에 표시 → 예외 없음, 표시 안 됨, 경고 1 (경고 {markWarnings}, 전체 {logs.Count})", !threw && !marked && markWarnings == 1 && logs.Count == 1);
            logs.Clear();

            asc.SetAttributeBaseValue(speed, 0f);
        }

        // Speed 0에서 Instant GE(주어진 Execution들)를 스택 수 stackCount인 Spec으로 실행하고 Speed Base를 돌려준다
        private static float ExecuteWithStackCount(AbilitySystemComponent asc, int stackCount, bool factorInStackCount, params Type[] executionClasses)
        {
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            asc.SetAttributeBaseValue(speed, 0f);

            var executions = new GameplayEffectExecutionDefinition[executionClasses.Length];
            for (int i = 0; i < executionClasses.Length; i++)
            {
                executions[i] = MakeExecution(executionClasses[i].AssemblyQualifiedName);
            }

            GameplayEffectAsset ge = MakeGameplayEffect(executions);
            SetPrivateField(ge, "_factorInStackCount", factorInStackCount);
            try
            {
                GameplayEffectSpec spec = asc.MakeOutgoingSpec(ge, default, 1f);
                spec.SetStackCount(stackCount);
                asc.ApplyGameplayEffectSpecToSelf(spec);
                return asc.GetAttributeBaseValue(speed);
            }
            finally
            {
                asc.SetAttributeBaseValue(speed, 0f);
                UnityEngine.Object.DestroyImmediate(ge);
            }
        }

        private static IReadOnlyList<GameplayEffectAttributeCaptureDefinition> GetDefinitions(Type executionClass)
        {
            var execution = GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(executionClass);
            return execution.GetAttributeCaptureDefinitions();
        }

        private static bool IsCaptureRegistered(GameplayEffectSpec spec, GameplayEffectAttributeCaptureDefinition definition)
        {
            GameplayEffectAttributeCaptureSpecContainer captured = spec.CapturedRelevantAttributes;
            GameplayEffectAttributeCaptureSpec captureSpec = captured.FindCaptureSpecByDefinition(definition, true);
            return captureSpec.IsValid;
        }

        // 계산 클래스 해석 경고(SubclassOf) — 정의를 만들 때(역직렬화·생성) 한 번
        private static bool IsResolveWarning((LogType Type, string Message) log)
        {
            return log.Type == LogType.Warning && log.Message.StartsWith($"[{nameof(GameplayEffectExecution)}]") && log.Message.Contains("클래스 해석 실패");
        }

        // Spec이 실행하지 못할 Execution을 건너뛸 때 — Spec마다, 어느 GE인지 담는다
        private static bool IsSpecSkipWarning((LogType Type, string Message) log, int index)
        {
            return log.Type == LogType.Warning && log.Message.StartsWith("[GESpec]") && log.Message.Contains(GeName) && log.Message.Contains($"{index}번 Execution");
        }

        private static string Describe(List<(LogType Type, string Message)> logs)
        {
            return $"해석 {logs.FindAll(IsResolveWarning).Count}, Spec {logs.FindAll(l => IsSpecSkipWarning(l, 0)).Count}, 전체 {logs.Count}";
        }

        private static GameplayEffectExecutionDefinition MakeExecution(string calculationClassName)
        {
            var executionDefinition = new GameplayEffectExecutionDefinition();
            SetPrivateField(executionDefinition, "_calculationClass", new SubclassOf<GameplayEffectExecution>(calculationClassName));
            return executionDefinition;
        }

        private static GameplayEffectAsset MakeGameplayEffect(params GameplayEffectExecutionDefinition[] executions)
        {
            GameplayEffectAsset ge = ScriptableObject.CreateInstance<GameplayEffectAsset>();
            ge.name = GeName;
            SetPrivateField(ge, "_type", GameplayEffectType.Instant);
            // 에셋은 역직렬화로 목록이 늘 채워지지만 CreateInstance로 만든 GE는 Modifiers가 null이다
            SetPrivateField(ge, "_modifiers", new List<GameplayModifier>());
            SetPrivateField(ge, "_executions", new List<GameplayEffectExecutionDefinition>(executions));
            return ge;
        }

        private static GameplayEffectAsset MakeGameplayEffect(GameplayModifier modifier)
        {
            GameplayEffectAsset ge = ScriptableObject.CreateInstance<GameplayEffectAsset>();
            ge.name = GeName;
            SetPrivateField(ge, "_type", GameplayEffectType.Infinite);
            SetPrivateField(ge, "_modifiers", new List<GameplayModifier> { modifier });
            return ge;
        }

        private static GameplayModifier MakeCustomModifier(GameplayAttributeHandle target, string calculationClassName)
        {
            var custom = new CustomCalculationBasedFloat();
            SetPrivateField(custom, "_calculationClass", new SubclassOf<GameplayModMagnitudeCalculation>(calculationClassName));

            object magnitudeBoxed = GameplayEffectModifierMagnitude.CreateDefault();
            SetPrivateField(magnitudeBoxed, "_magnitudeCalculationType", MagnitudeCalculationType.CustomCalculationClass);
            SetPrivateField(magnitudeBoxed, "_customMagnitude", custom);

            object boxed = GameplayModifier.CreateDefault();
            SetPrivateField(boxed, "_attribute", new GameplayAttribute(target));
            SetPrivateField(boxed, "_operation", GameplayModifierOperation.AddBase);
            SetPrivateField(boxed, "_modifierMagnitude", (GameplayEffectModifierMagnitude)magnitudeBoxed);
            return (GameplayModifier)boxed;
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
