using System;
using System.Collections.Generic;
using System.Reflection;
using Core.AbilitySystem;
using Core.AbilitySystem.Attribute;
using Core.AbilitySystem.Effect;
using Core.AbilitySystem.GameplayEffectComponents;
using Core.AbilitySystem.Tag;
using Core.Common.Curve;
using Game.Character;
using UnityEditor;
using UnityEngine;

namespace Test.Editor
{
    // 클릭 한 번으로 ScalableFloat(값 × 커브 테이블 행)가 GE 레벨에 따라 계산되는지 검증하는 에디터 전용 셀프체크(Play 모드 불필요).
    // A: 값 계산 / B: Modifier·AttributeBased 계수 / C: Spec 주기 / D: 레벨이 다른 스택 적용이 주기 GE 여부를 뒤집을 때
    // E: 걸린 GE의 레벨 변경 / F: 행 이름이 비었거나 틀렸을 때의 경고 / G: 걸린 동안 커브 테이블 값 변경 / H: 꺼진 GE·라이브 캡처와 레벨 변경
    // 테스트 어셈블리는 커브 테이블의 internal 편집 API를 못 써서 SerializedObject로 채운다.
    public static class ScalableFloatSelfCheck
    {
        private const string DamageRow = "Damage";
        private const string PeriodRow = "Period";
        private const string EmptyRow = "Empty";
        private const string GeName = "GE_ScalableFloatSelfCheck";
        private const float Eps = 0.001f;

        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [NativeTag] private static readonly NativeGameplayTag GrantedTag = new("Test.ScalableFloat.Granted");

        [MenuItem("Tools/Ability System/Run Scalable Float Self-Check")]
        public static void Run()
        {
            int passed = 0;
            int failed = 0;

            void Check(string label, bool condition)
            {
                if (condition)
                {
                    passed++;
                    Debug.Log($"[ScalableFloat PASS] {label}");
                }
                else
                {
                    failed++;
                    Debug.LogError($"[ScalableFloat FAIL] {label}");
                }
            }

            // 행을 못 찾을 때 경고가 실제로 남는지 세려고 로그를 엿듣는다
            var warnings = new List<string>();
            void OnLog(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && (message.StartsWith("[CurveTable]") || message.StartsWith("[ScalableFloat]")))
                {
                    warnings.Add(message);
                }
            }

            CurveTable table = MakeTable();
            GameObject go = new GameObject("ScalableFloatSelfCheck_Temp");
            Application.logMessageReceived += OnLog;
            try
            {
                RunValueChecks(table, Check);
                RunWarningChecks(table, warnings, Check);

                AbilitySystemComponent asc = go.AddComponent<AbilitySystemComponent>();
                EnsureInitialized(asc);
                AddCharacterSet(asc, 100f);

                RunMagnitudeChecks(asc, table, Check);
                RunPeriodChecks(asc, table, Check);
                RunStackPeriodFlipChecks(asc, table, Check);
                RunSetLevelChecks(asc, table, Check);
                RunSetLevelPeriodChecks(asc, table, Check);
                RunMissingRowInEffectCheck(asc, table, warnings, Check);
                RunTableEditWhileActiveChecks(asc, table, Check);
                RunInhibitedLevelChangeChecks(asc, table, Check);
                RunLiveCaptureLevelChangeChecks(asc, table, Check);
            }
            catch (Exception e)
            {
                Exception inner = e is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : e;
                Check($"검사 중 예외: {inner.GetType().Name} — {inner.Message}", false);
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(table);
            }

            Debug.Log($"[ScalableFloat Self-Check] passed {passed} / failed {failed}");
        }

        // ── A. 값 계산 ──
        // Damage: Linear (1,1)(5,3) — 레벨 3이면 2배, 범위 밖은 양 끝 값
        private static void RunValueChecks(CurveTable table, Action<string, bool> check)
        {
            check("A-1 커브 없음 → Value", Approx(new ScalableFloat(5f).GetValueAtLevel(3f), 5f));

            var damage = new ScalableFloat(10f, new CurveTableRowHandle(table, DamageRow));
            check("A-2 레벨 1 → 10 × 1", Approx(damage.GetValueAtLevel(1f), 10f));
            check("A-3 레벨 3 → 10 × 2", Approx(damage.GetValueAtLevel(3f), 20f));
            check("A-4 레벨 5 → 10 × 3", Approx(damage.GetValueAtLevel(5f), 30f));
            check("A-5 범위 아래(레벨 0) → 첫 키 값", Approx(damage.GetValueAtLevel(0f), 10f));
            check("A-6 범위 위(레벨 9) → 마지막 키 값", Approx(damage.GetValueAtLevel(9f), 30f));

            var missingRow = new ScalableFloat(10f, new CurveTableRowHandle(table, "NoSuchRow"));
            check("A-7 없는 행 → Value(경고)", Approx(missingRow.GetValueAtLevel(3f, "SelfCheck"), 10f));

            var rowWithoutTable = new ScalableFloat(10f, new CurveTableRowHandle(null, DamageRow));
            check("A-8 테이블 없이 행 이름만 → Value(경고)", Approx(rowWithoutTable.GetValueAtLevel(3f, "SelfCheck"), 10f));
        }

        // ── B. GE magnitude가 Spec 레벨로 계산되는지 ──
        private static void RunMagnitudeChecks(AbilitySystemComponent asc, CurveTable table, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            var damage = new ScalableFloat(10f, new CurveTableRowHandle(table, DamageRow));

            asc.SetAttributeBaseValue(health, 100f);
            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeModifier(health, damage));
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge, default, 3f);
            check("B-1 Scalable Float magnitude 레벨 3 → Health 100 + 20", Approx(asc.GetAttributeCurrentValue(health), 120f));
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);

            asc.SetAttributeBaseValue(speed, 0f);
            var captureHealth = new GameplayEffectAttributeCaptureDefinition(health, AttributeCaptureSource.Source, true);
            var coefficient = new ScalableFloat(1f, new CurveTableRowHandle(table, DamageRow));
            ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeAttributeBasedModifier(speed, captureHealth, coefficient, new ScalableFloat(0f), new ScalableFloat(0f)));
            handle = asc.ApplyGameplayEffectToSelf(ge, default, 5f);
            check("B-2 AttributeBased Coefficient 레벨 5 → Speed 100 × 3", Approx(asc.GetAttributeCurrentValue(speed), 300f));
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);

            var preAdd = new ScalableFloat(10f, new CurveTableRowHandle(table, DamageRow));
            var postAdd = new ScalableFloat(1f, new CurveTableRowHandle(table, DamageRow));
            ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeAttributeBasedModifier(speed, captureHealth, new ScalableFloat(1f), preAdd, postAdd));
            handle = asc.ApplyGameplayEffectToSelf(ge, default, 5f);
            check("B-3 AttributeBased Pre·Post-Add 레벨 5 → Speed (100 + 30) × 1 + 3", Approx(asc.GetAttributeCurrentValue(speed), 133f));
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── C. 주기가 Spec 레벨로 계산되는지 ──
        // Period: Constant (1,0)(2,1)(3,0.5) — 레벨 1이면 0(주기 아님), 레벨 2면 Value × 1
        private static void RunPeriodChecks(AbilitySystemComponent asc, CurveTable table, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            asc.SetAttributeBaseValue(health, 100f);

            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeModifier(health, new ScalableFloat(10f)));
            SetPrivateField(ge, "_period", new ScalableFloat(2f, new CurveTableRowHandle(table, PeriodRow)));
            SetPrivateField(ge, "_executePeriodicEffectOnApplication", false);

            check("C-1 레벨 1 Spec 주기 → 2 × 0 = 0", Approx(asc.MakeOutgoingSpec(ge, default, 1f).Period, 0f));
            check("C-2 레벨 2 Spec 주기 → 2 × 1 = 2", Approx(asc.MakeOutgoingSpec(ge, default, 2f).Period, 2f));

            ActiveGameplayEffectsContainer container = GetContainer(asc);
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge, default, 2f);
            AdvanceTime(container, 1.5f);
            check("C-3 레벨 2(주기 2초) 1.5초 뒤 → 아직 실행 안 함, Health Base 100", Approx(asc.GetAttributeBaseValue(health), 100f));
            AdvanceTime(container, 0.6f);
            check("C-4 2.1초 뒤 → 1회 실행, Health Base 110", Approx(asc.GetAttributeBaseValue(health), 110f));
            asc.RemoveActiveGameplayEffect(handle);

            handle = asc.ApplyGameplayEffectToSelf(ge, default, 1f);
            check("C-5 레벨 1(주기 0) → 주기 GE가 아니라 mod로 걸림, Health Current 110 + 10", Approx(asc.GetAttributeCurrentValue(health), 120f));
            asc.RemoveActiveGameplayEffect(handle);
            check("C-6 제거 → Health Current 110 복귀", Approx(asc.GetAttributeCurrentValue(health), 110f));

            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── D. 스택 합치기에서 새 레벨이 주기 GE 여부를 뒤집을 때 걸린 효과를 바꿔 끼우는지 ──
        private static void RunStackPeriodFlipChecks(AbilitySystemComponent asc, CurveTable table, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            asc.SetAttributeBaseValue(health, 100f);

            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeModifier(health, new ScalableFloat(10f)));
            SetPrivateField(ge, "_period", new ScalableFloat(1f, new CurveTableRowHandle(table, PeriodRow)));
            SetPrivateField(ge, "_executePeriodicEffectOnApplication", false);
            SetPrivateField(ge, "_stackingType", GameplayEffectStackingType.AggregateByTarget);
            // 스택이 늘면 magnitude도 늘어 주기 여부 뒤집기만 보려고 스택 1에 묶는다
            SetPrivateField(ge, "_stackLimitCount", 1);
            GameplayTag grantedTag = AddGrantedTag(ge);

            ActiveGameplayEffectsContainer container = GetContainer(asc);

            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge, default, 1f);
            check("D-1 레벨 1(주기 아님) 적용 → mod로 Health Current 110", Approx(asc.GetAttributeCurrentValue(health), 110f));

            int tagEvents = 0;
            OnGameplayEffectTagCountChanged onTag = (tag, count) => tagEvents++;
            asc.RegisterGameplayTagEvent(grantedTag, onTag, GameplayTagEventType.NewOrRemoved);

            asc.ApplyGameplayEffectToSelf(ge, default, 2f);
            check("D-2 레벨 2(주기 1초)로 다시 적용 → mod를 걷어 Health Current 100", Approx(asc.GetAttributeCurrentValue(health), 100f));

            AdvanceTime(container, 1.1f);
            check("D-3 1.1초 뒤 → 주기 실행으로 Health Base 110", Approx(asc.GetAttributeBaseValue(health), 110f));

            asc.ApplyGameplayEffectToSelf(ge, default, 1f);
            check("D-4 레벨 1로 다시 적용 → mod로 다시 걸려 Health Current 120", Approx(asc.GetAttributeCurrentValue(health), 120f));
            check("D-5 주기 여부가 뒤집혀도 부여 태그는 그대로(생김·없어짐 이벤트 0)", tagEvents == 0 && asc.GetTagCount(grantedTag) == 1);
            asc.UnregisterGameplayTagEvent(onTag, grantedTag, GameplayTagEventType.NewOrRemoved);

            asc.RemoveActiveGameplayEffect(handle);
            check("D-6 제거 → 남은 mod 없이 Health Current = Base 110, 태그 해제", Approx(asc.GetAttributeCurrentValue(health), 110f) && asc.GetTagCount(grantedTag) == 0);

            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── E. 걸린 GE의 레벨을 바꿀 때 magnitude가 새 레벨로 다시 계산되는지 ──
        private static void RunSetLevelChecks(AbilitySystemComponent asc, CurveTable table, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            asc.SetAttributeBaseValue(health, 100f);

            var damage = new ScalableFloat(10f, new CurveTableRowHandle(table, DamageRow));
            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeModifier(health, damage));
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge, default, 1f);
            check("E-1 레벨 1 적용 → Health Current 100 + 10", Approx(asc.GetAttributeCurrentValue(health), 110f));
            asc.SetActiveGameplayEffectLevel(handle, 5f);
            check("E-2 레벨 5로 변경 → 100 + 30", Approx(asc.GetAttributeCurrentValue(health), 130f));
            asc.SetActiveGameplayEffectLevel(handle, 3f);
            check("E-3 레벨 3으로 변경 → 100 + 20", Approx(asc.GetAttributeCurrentValue(health), 120f));
            asc.RemoveActiveGameplayEffect(handle);
            check("E-4 제거 → Health Current 100", Approx(asc.GetAttributeCurrentValue(health), 100f));
            UnityEngine.Object.DestroyImmediate(ge);

            asc.SetAttributeBaseValue(speed, 0f);
            var captureHealth = new GameplayEffectAttributeCaptureDefinition(health, AttributeCaptureSource.Source, true);
            var coefficient = new ScalableFloat(1f, new CurveTableRowHandle(table, DamageRow));
            ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeAttributeBasedModifier(speed, captureHealth, coefficient, new ScalableFloat(0f), new ScalableFloat(0f)));
            handle = asc.ApplyGameplayEffectToSelf(ge, default, 1f);
            asc.SetActiveGameplayEffectLevel(handle, 5f);
            check("E-5 AttributeBased 계수 레벨 1 → 5 변경 → Speed 100 × 3", Approx(asc.GetAttributeCurrentValue(speed), 300f));
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── E. 걸린 GE의 레벨 변경이 주기를 바꿀 때 ──
        // Period: Constant (1,0)(2,1)(3,0.5)
        private static void RunSetLevelPeriodChecks(AbilitySystemComponent asc, CurveTable table, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            asc.SetAttributeBaseValue(health, 100f);

            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeModifier(health, new ScalableFloat(10f)));
            SetPrivateField(ge, "_period", new ScalableFloat(1f, new CurveTableRowHandle(table, PeriodRow)));
            SetPrivateField(ge, "_executePeriodicEffectOnApplication", false);
            GameplayTag grantedTag = AddGrantedTag(ge);

            ActiveGameplayEffectsContainer container = GetContainer(asc);
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge, default, 1f);
            check("E-6 레벨 1(주기 아님) 적용 → mod로 Health Current 110", Approx(asc.GetAttributeCurrentValue(health), 110f));

            // 주기 아님으로 오래 걸려 있던 GE가 주기 GE가 돼도 밀린 실행을 몰아서 하지 않아야 한다
            AdvanceTime(container, 5f);

            int tagEvents = 0;
            OnGameplayEffectTagCountChanged onTag = (tag, count) => tagEvents++;
            asc.RegisterGameplayTagEvent(grantedTag, onTag, GameplayTagEventType.AnyCountChange);

            asc.SetActiveGameplayEffectLevel(handle, 2f);
            check("E-7 레벨 2(주기 1초)로 변경 → mod를 걷어 Health Current 100", Approx(asc.GetAttributeCurrentValue(health), 100f));
            AdvanceTime(container, 0.5f);
            check("E-8 변경 0.5초 뒤 → 아직 실행 안 함(밀린 실행 없음), Health Base 100", Approx(asc.GetAttributeBaseValue(health), 100f));
            AdvanceTime(container, 0.6f);
            check("E-9 변경 1.1초 뒤 → 1회 실행, Health Base 110", Approx(asc.GetAttributeBaseValue(health), 110f));

            asc.SetActiveGameplayEffectLevel(handle, 1f);
            check("E-10 레벨 1로 다시 변경 → mod로 다시 걸려 Health Current 120", Approx(asc.GetAttributeCurrentValue(health), 120f));
            AdvanceTime(container, 3f);
            check("E-11 주기 아님 상태에선 시간이 지나도 실행 안 함, Health Base 110", Approx(asc.GetAttributeBaseValue(health), 110f));
            check("E-12 주기 여부가 뒤집혀도 부여 태그는 그대로(개수 변화 이벤트 0)", tagEvents == 0 && asc.GetTagCount(grantedTag) == 1);
            asc.UnregisterGameplayTagEvent(onTag, grantedTag, GameplayTagEventType.AnyCountChange);

            asc.RemoveActiveGameplayEffect(handle);
            check("E-13 제거 → 남은 mod 없이 Health Current = Base 110, 태그 해제", Approx(asc.GetAttributeCurrentValue(health), 110f) && asc.GetTagCount(grantedTag) == 0);

            // 주기 GE끼리 주기만 바뀔 때 — 이미 예약된 다음 실행은 그대로, 그 뒤부터 새 주기
            SetPrivateField(ge, "_period", new ScalableFloat(2f, new CurveTableRowHandle(table, PeriodRow)));
            handle = asc.ApplyGameplayEffectToSelf(ge, default, 2f);
            AdvanceTime(container, 1.5f);
            asc.SetActiveGameplayEffectLevel(handle, 3f);
            check("E-14 레벨 2(주기 2초) → 3(주기 1초) 변경, Spec 주기 1", Approx(GetActiveSpec(asc, handle).Period, 1f));
            AdvanceTime(container, 0.6f);
            check("E-15 적용 2.1초 뒤 → 예약된 1회 실행, Health Base 120", Approx(asc.GetAttributeBaseValue(health), 120f));
            AdvanceTime(container, 1f);
            check("E-16 그 1초 뒤 → 새 주기로 1회 더, Health Base 130", Approx(asc.GetAttributeBaseValue(health), 130f));
            asc.RemoveActiveGameplayEffect(handle);

            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── F. 행 이름이 비었거나 틀렸을 때 경고가 남는지, 정상일 땐 안 남는지 ──
        private static void RunWarningChecks(CurveTable table, List<string> warnings, Action<string, bool> check)
        {
            warnings.Clear();
            new ScalableFloat(10f, new CurveTableRowHandle(table, DamageRow)).GetValueAtLevel(3f, "SelfCheck");
            new ScalableFloat(10f).GetValueAtLevel(3f, "SelfCheck");
            check("F-1 정상 행·커브 없음 → 경고 0", warnings.Count == 0);

            warnings.Clear();
            float emptyName = new ScalableFloat(10f, new CurveTableRowHandle(table, string.Empty)).GetValueAtLevel(3f, "SelfCheck");
            check("F-2 테이블은 있고 행 이름이 빔 → Value, 경고 1", Approx(emptyName, 10f) && warnings.Count == 1);

            warnings.Clear();
            new ScalableFloat(10f, new CurveTableRowHandle(table, "NoSuchRow")).GetValueAtLevel(3f, "SelfCheck");
            check("F-3 없는 행 → 경고 1, 테이블·행 이름·문맥이 메시지에", warnings.Count == 1 && warnings[0].Contains(table.name) && warnings[0].Contains("NoSuchRow") && warnings[0].Contains("SelfCheck"));

            warnings.Clear();
            new ScalableFloat(10f, new CurveTableRowHandle(null, DamageRow)).GetValueAtLevel(3f, "SelfCheck");
            check("F-4 테이블 없이 행 이름만 → 경고 1", warnings.Count == 1);

            warnings.Clear();
            float noKeys = new ScalableFloat(10f, new CurveTableRowHandle(table, EmptyRow)).GetValueAtLevel(3f, "SelfCheck");
            check("F-5 키가 없는 행 → 10 × 0 = 0, 경고 0", Approx(noKeys, 0f) && warnings.Count == 0);
        }

        // ── F. GE 적용 중 행을 못 찾으면 Value로 적용되고 경고에 GE 이름이 남는지 ──
        private static void RunMissingRowInEffectCheck(AbilitySystemComponent asc, CurveTable table, List<string> warnings, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            asc.SetAttributeBaseValue(health, 100f);

            var missing = new ScalableFloat(10f, new CurveTableRowHandle(table, "RenamedRow"));
            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeModifier(health, missing));
            warnings.Clear();
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge, default, 3f);
            check("F-6 GE의 행이 없음 → Value로 Health Current 110", Approx(asc.GetAttributeCurrentValue(health), 110f));
            check("F-7 경고에 GE 이름이 남음", warnings.Count > 0 && warnings.TrueForAll(w => w.Contains(GeName)));
            asc.RemoveActiveGameplayEffect(handle);
            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── G. 걸린 동안 커브 테이블 값을 바꿀 때 ──
        // 걸린 GE는 적용 때 계산한 값을 유지하고, 레벨 변경·재적용 때 새 값을 읽는다(UE도 다시 계산할 계기가 있어야 반영)
        private static void RunTableEditWhileActiveChecks(AbilitySystemComponent asc, CurveTable table, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            asc.SetAttributeBaseValue(health, 100f);

            var damage = new ScalableFloat(10f, new CurveTableRowHandle(table, DamageRow));
            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeModifier(health, damage));
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge, default, 3f);

            // Damage (5,3) → (5,5): 레벨 3 = 3, 레벨 5 = 5
            SetKeyValue(table, DamageRow, 1, 5f);
            try
            {
                check("G-1 테이블 값 변경 → 걸린 GE는 적용 때 값 유지, Health Current 120", Approx(asc.GetAttributeCurrentValue(health), 120f));
                asc.SetActiveGameplayEffectLevel(handle, 5f);
                check("G-2 레벨 변경 → 새 테이블 값으로 100 + 50", Approx(asc.GetAttributeCurrentValue(health), 150f));
                asc.RemoveActiveGameplayEffect(handle);
                handle = asc.ApplyGameplayEffectToSelf(ge, default, 3f);
                check("G-3 다시 적용 → 새 테이블 값으로 100 + 30", Approx(asc.GetAttributeCurrentValue(health), 130f));
                asc.RemoveActiveGameplayEffect(handle);
            }
            finally
            {
                SetKeyValue(table, DamageRow, 1, 3f);
                UnityEngine.Object.DestroyImmediate(ge);
            }
        }

        // ── H. 꺼진(inhibit) GE의 레벨 변경이 주기 여부를 뒤집을 때 — 켤 때 새 레벨 기준으로 걸리는지 ──
        private static void RunInhibitedLevelChangeChecks(AbilitySystemComponent asc, CurveTable table, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            asc.SetAttributeBaseValue(health, 100f);

            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeModifier(health, new ScalableFloat(10f)));
            SetPrivateField(ge, "_period", new ScalableFloat(1f, new CurveTableRowHandle(table, PeriodRow)));
            SetPrivateField(ge, "_executePeriodicEffectOnApplication", false);

            ActiveGameplayEffectsContainer container = GetContainer(asc);
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge, default, 1f);
            SetInhibit(container, handle, true);
            check("H-1 레벨 1(주기 아님) 적용 뒤 끔 → mod 빠짐, Health Current 100", Approx(asc.GetAttributeCurrentValue(health), 100f));

            asc.SetActiveGameplayEffectLevel(handle, 2f);
            check("H-2 꺼진 채 레벨 2(주기)로 변경 → 그대로 100", Approx(asc.GetAttributeCurrentValue(health), 100f));
            SetInhibit(container, handle, false);
            check("H-3 다시 켬 → 주기 GE라 mod 없이 Current 100", Approx(asc.GetAttributeCurrentValue(health), 100f));
            AdvanceTime(container, 1.1f);
            check("H-4 1.1초 뒤 → 주기 실행, Health Base 110", Approx(asc.GetAttributeBaseValue(health), 110f));

            SetInhibit(container, handle, true);
            asc.SetActiveGameplayEffectLevel(handle, 1f);
            check("H-5 끈 채 레벨 1(주기 아님)로 변경 → mod 없음, Current = Base 110", Approx(asc.GetAttributeCurrentValue(health), 110f));
            SetInhibit(container, handle, false);
            check("H-6 다시 켬 → mod로 걸려 Current 120", Approx(asc.GetAttributeCurrentValue(health), 120f));

            asc.RemoveActiveGameplayEffect(handle);
            check("H-7 제거 → Current = Base 110", Approx(asc.GetAttributeCurrentValue(health), 110f));
            UnityEngine.Object.DestroyImmediate(ge);
        }

        // ── H. 라이브(non-snapshot) 캡처 + 레벨 변경 — 레벨을 바꾼 뒤에도 캡처 값 변화를 따라가는지 ──
        private static void RunLiveCaptureLevelChangeChecks(AbilitySystemComponent asc, CurveTable table, Action<string, bool> check)
        {
            GameplayAttributeHandle health = CharacterAttributeSet.HealthAttribute;
            GameplayAttributeHandle speed = CharacterAttributeSet.SpeedAttribute;
            asc.SetAttributeBaseValue(health, 100f);
            asc.SetAttributeBaseValue(speed, 0f);

            var liveHealth = new GameplayEffectAttributeCaptureDefinition(health, AttributeCaptureSource.Source, false);
            var coefficient = new ScalableFloat(1f, new CurveTableRowHandle(table, DamageRow));
            GameplayEffectAsset ge = MakeGameplayEffect(GameplayEffectType.Infinite, MakeAttributeBasedModifier(speed, liveHealth, coefficient, new ScalableFloat(0f), new ScalableFloat(0f)));
            ActiveGameplayEffectHandle handle = asc.ApplyGameplayEffectToSelf(ge, default, 1f);
            check("H-8 라이브 캡처 레벨 1 → Speed 100 × 1", Approx(asc.GetAttributeCurrentValue(speed), 100f));

            asc.SetActiveGameplayEffectLevel(handle, 5f);
            check("H-9 레벨 5로 변경 → Speed 100 × 3", Approx(asc.GetAttributeCurrentValue(speed), 300f));

            asc.SetAttributeBaseValue(health, 50f);
            check("H-10 레벨 변경 뒤 Health 50 → Speed 50 × 3 (라이브 추종 유지)", Approx(asc.GetAttributeCurrentValue(speed), 150f));

            asc.RemoveActiveGameplayEffect(handle);
            asc.SetAttributeBaseValue(health, 100f);
            check("H-11 제거 뒤 Health를 바꿔도 Speed 0 (연결 해제)", Approx(asc.GetAttributeCurrentValue(speed), 0f));
            UnityEngine.Object.DestroyImmediate(ge);
        }

        private static void SetInhibit(ActiveGameplayEffectsContainer container, ActiveGameplayEffectHandle handle, bool inhibit)
        {
            typeof(ActiveGameplayEffectsContainer).GetMethod("SetActiveGameplayEffectInhibit", NonPublicInstance).Invoke(container, new object[] { handle, inhibit });
        }

        private static CurveTable MakeTable()
        {
            CurveTable table = ScriptableObject.CreateInstance<CurveTable>();
            table.name = "CT_ScalableFloatSelfCheck";
            var so = new SerializedObject(table);
            SerializedProperty rows = so.FindProperty("_rows");
            AddRow(rows, DamageRow, CurveInterpMode.Linear, new Vector2(1f, 1f), new Vector2(5f, 3f));
            AddRow(rows, PeriodRow, CurveInterpMode.Constant, new Vector2(1f, 0f), new Vector2(2f, 1f), new Vector2(3f, 0.5f));
            AddRow(rows, EmptyRow, CurveInterpMode.Linear);
            so.ApplyModifiedPropertiesWithoutUndo();
            return table;
        }

        private static void AddRow(SerializedProperty rows, string rowName, CurveInterpMode interpMode, params Vector2[] keys)
        {
            rows.arraySize++;
            SerializedProperty row = rows.GetArrayElementAtIndex(rows.arraySize - 1);
            row.FindPropertyRelative("_rowName").stringValue = rowName;
            row.FindPropertyRelative("_curve._interpMode").enumValueIndex = (int)interpMode;
            SerializedProperty keysProperty = row.FindPropertyRelative("_curve._keys");
            keysProperty.arraySize = keys.Length;
            for (int i = 0; i < keys.Length; i++)
            {
                SerializedProperty key = keysProperty.GetArrayElementAtIndex(i);
                key.FindPropertyRelative("_time").floatValue = keys[i].x;
                key.FindPropertyRelative("_value").floatValue = keys[i].y;
            }
        }

        private static void SetKeyValue(CurveTable table, string rowName, int keyIndex, float value)
        {
            var so = new SerializedObject(table);
            SerializedProperty rows = so.FindProperty("_rows");
            for (int i = 0; i < rows.arraySize; i++)
            {
                SerializedProperty row = rows.GetArrayElementAtIndex(i);
                if (row.FindPropertyRelative("_rowName").stringValue == rowName)
                {
                    row.FindPropertyRelative("_curve._keys").GetArrayElementAtIndex(keyIndex).FindPropertyRelative("_value").floatValue = value;
                }
            }

            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static GameplayTag AddGrantedTag(GameplayEffectAsset ge)
        {
            GameplayTag tag = GrantedTag.GetTag();
            var grant = new TargetTagsGameplayEffectComponent();
            grant.GetConfiguredTargetTagChanges().AddTag(tag);
            SetPrivateField(ge, "_gameplayEffectComponents", new List<GameplayEffectComponent> { grant });
            ge.OnGameplayEffectChanged();
            return tag;
        }

        private static GameplayEffectSpec GetActiveSpec(AbilitySystemComponent asc, ActiveGameplayEffectHandle handle)
        {
            return GetContainer(asc).GetActiveGameplayEffect(handle).Spec;
        }

        private static void AddCharacterSet(AbilitySystemComponent asc, float health)
        {
            CharacterAttributeSet attributeSet = new CharacterAttributeSet();
            attributeSet.Health = new AttributeData(health, health);
            asc.AddSpawnedAttribute(attributeSet);
        }

        private static GameplayModifier MakeModifier(GameplayAttributeHandle handle, ScalableFloat magnitude)
        {
            object boxed = default(GameplayModifier);
            SetPrivateField(boxed, "_attribute", new GameplayAttribute(handle));
            SetPrivateField(boxed, "_operation", GameplayModifierOperation.AddBase);
            object magnitudeBoxed = default(GameplayEffectModifierMagnitude);
            SetPrivateField(magnitudeBoxed, "_magnitudeCalculationType", MagnitudeCalculationType.ScalableFloat);
            SetPrivateField(magnitudeBoxed, "_scalableFloatMagnitude", magnitude);
            SetPrivateField(boxed, "_modifierMagnitude", (GameplayEffectModifierMagnitude)magnitudeBoxed);
            return (GameplayModifier)boxed;
        }

        private static GameplayModifier MakeAttributeBasedModifier(GameplayAttributeHandle target, GameplayEffectAttributeCaptureDefinition captureDef, ScalableFloat coefficient, ScalableFloat pre, ScalableFloat post)
        {
            AttributeBasedFloat attributeBased = new AttributeBasedFloat();
            SetPrivateField(attributeBased, "_backingAttribute", captureDef);
            SetPrivateField(attributeBased, "_captureValueType", AttributeCaptureValueType.CurrentValue);
            SetPrivateField(attributeBased, "_coefficient", coefficient);
            SetPrivateField(attributeBased, "_preMultiplyAdditive", pre);
            SetPrivateField(attributeBased, "_postMultiplyAdditive", post);

            object boxed = default(GameplayModifier);
            SetPrivateField(boxed, "_attribute", new GameplayAttribute(target));
            SetPrivateField(boxed, "_operation", GameplayModifierOperation.AddBase);
            object magnitudeBoxed = default(GameplayEffectModifierMagnitude);
            SetPrivateField(magnitudeBoxed, "_magnitudeCalculationType", MagnitudeCalculationType.AttributeBased);
            SetPrivateField(magnitudeBoxed, "_attributeBasedMagnitude", attributeBased);
            SetPrivateField(boxed, "_modifierMagnitude", (GameplayEffectModifierMagnitude)magnitudeBoxed);
            return (GameplayModifier)boxed;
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

        private static ActiveGameplayEffectsContainer GetContainer(AbilitySystemComponent asc)
        {
            FieldInfo containerField = typeof(AbilitySystemComponent).GetField("_activeGameplayEffectsContainer", NonPublicInstance);
            return containerField?.GetValue(asc) as ActiveGameplayEffectsContainer;
        }

        // 에디터에선 Time.time이 흐르지 않아, 컨테이너 시계를 지금 시각 + seconds로 바꿔 끼우고 Tick한다.
        private static void AdvanceTime(ActiveGameplayEffectsContainer container, float seconds)
        {
            double worldTime = container.GetWorldTime() + seconds;
            Func<double> worldTimeSource = () => worldTime;
            typeof(ActiveGameplayEffectsContainer).GetMethod("SetWorldTimeSource", NonPublicInstance).Invoke(container, new object[] { worldTimeSource });
            container.Tick();
        }

        private static bool Approx(float a, float b)
        {
            return Mathf.Abs(a - b) < Eps;
        }
    }
}
