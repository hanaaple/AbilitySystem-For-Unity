using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Core.AbilitySystem.Abilities;
using Core.AbilitySystem.Attribute;
using Core.AbilitySystem.Attribute.Editor;
using Core.AbilitySystem.Effect;
using Core.AbilitySystem.Tag;
using UnityEditor;
using UnityEngine;

namespace Core.AbilitySystem.Editor
{
    /// <summary>ASC의 런타임 상태(AttributeSet 값·Active Effect·부여된 Ability·보유 Tag)를 IMGUI로 그리는 공용 로직. 컴포넌트 인스펙터(<see cref="AbilitySystemComponentDrawer"/>)와 독립 창(<see cref="AbilitySystemComponentWindow"/>)이 화면을 중복 구현하지 않게 한곳에 모았다.</summary>
    public static class AbilitySystemInspectorGUI
    {
        private const string SourceSpecsFieldName = "_sourceSpecs";
        private const string TargetSpecsFieldName = "_targetSpecs";

        private const float NameColumnWidth = 0.40f;
        private const float BaseColumnX = 0.42f;
        private const float BaseColumnWidth = 0.27f;
        private const float CurrentColumnX = 0.72f;
        private const float CurrentColumnWidth = 0.28f;

        // 캡처 컨테이너의 source/target 캡처 목록은 private이므로 리플렉션으로 읽어
        // 프로덕션 API에 디버그 전용 표면을 만들지 않고 인스펙터에만 노출한다.
        private static readonly FieldInfo SourceSpecsField = typeof(GameplayEffectAttributeCaptureSpecContainer).GetField(SourceSpecsFieldName, BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo TargetSpecsField = typeof(GameplayEffectAttributeCaptureSpecContainer).GetField(TargetSpecsFieldName, BindingFlags.Instance | BindingFlags.NonPublic);

        public static void DrawRuntimeAttributes(AbilitySystemComponent asc, ref bool foldout)
        {
            foldout = EditorGUILayout.Foldout(foldout, "Runtime Attributes", true, EditorStyles.foldoutHeader);
            if (!foldout)
            {
                return;
            }

            EditorGUI.indentLevel++;

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Runtime AttributeSets are available in Play Mode.", MessageType.Info);
                EditorGUI.indentLevel--;
                return;
            }

            IReadOnlyCollection<AttributeSet> spawnedSets = asc.GetSpawnedAttributes();

            if (spawnedSets.Count == 0)
            {
                EditorGUILayout.HelpBox("No spawned AttributeSets.", MessageType.Info);
                EditorGUI.indentLevel--;
                return;
            }

            foreach (AttributeSet attributeSet in spawnedSets)
            {
                DrawAttributeSet(attributeSet.GetType(), attributeSet);
            }

            EditorGUI.indentLevel--;
        }

        public static void DrawActiveEffects(AbilitySystemComponent asc, ref bool foldout)
        {
            foldout = EditorGUILayout.Foldout(foldout, "Active Effects", true, EditorStyles.foldoutHeader);
            if (!foldout)
            {
                return;
            }

            EditorGUI.indentLevel++;

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Active Effects are available in Play Mode.", MessageType.Info);
                EditorGUI.indentLevel--;
                return;
            }

            var activeEffects = new List<ActiveGameplayEffect>(asc.GetActiveGameplayEffects());

            if (activeEffects.Count == 0)
            {
                EditorGUILayout.HelpBox("No active effects.", MessageType.Info);
                EditorGUI.indentLevel--;
                return;
            }

            double worldTime = asc.GetWorldTime();
            int index = 0;
            foreach (ActiveGameplayEffect active in activeEffects)
            {
                if (index > 0)
                {
                    EditorGUILayout.Space(2f);
                }

                DrawActiveEffect(index++, active, worldTime);
            }

            EditorGUI.indentLevel--;
        }

        /// <summary>부여된 어빌리티 목록. 발동 중인 것은 [Active]로 표시한다.</summary>
        public static void DrawAbilities(AbilitySystemComponent asc, ref bool foldout)
        {
            foldout = EditorGUILayout.Foldout(foldout, "Abilities", true, EditorStyles.foldoutHeader);
            if (!foldout)
            {
                return;
            }

            EditorGUI.indentLevel++;
            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Granted Abilities are available in Play Mode.", MessageType.Info);
                EditorGUI.indentLevel--;
                return;
            }

            IReadOnlyList<GameplayAbilitySpec> specs = asc.GetActivatableAbilities();
            if (specs.Count == 0)
            {
                EditorGUILayout.HelpBox("No granted Abilities.", MessageType.Info);
            }

            foreach (GameplayAbilitySpec spec in specs)
            {
                string abilityName = spec.Ability != null ? spec.Ability.name : "(null)";
                string input = spec.InputID == GameplayAbilitySpec.NoInputID ? "-" : spec.InputID.ToString();
                string label = $"{abilityName}  (Lv {spec.Level}, Input {input})";
                EditorGUILayout.LabelField(label, spec.IsActive ? $"[Active] x{spec.ActiveCount}" : "", spec.IsActive ? EditorStyles.boldLabel : EditorStyles.label);
            }

            EditorGUI.indentLevel--;
        }

        /// <summary>ASC가 지금 가진 태그(GE 부여·느슨한 태그 합산).</summary>
        public static void DrawOwnedTags(AbilitySystemComponent asc, ref bool foldout)
        {
            foldout = EditorGUILayout.Foldout(foldout, "Owned Tags", true, EditorStyles.foldoutHeader);
            if (!foldout)
            {
                return;
            }

            EditorGUI.indentLevel++;
            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Owned Tags are available in Play Mode.", MessageType.Info);
                EditorGUI.indentLevel--;
                return;
            }

            IReadOnlyList<GameplayTag> tags = asc.GetOwnedGameplayTags().GetGameplayTagArray();
            if (tags.Count == 0)
            {
                EditorGUILayout.HelpBox("No owned Tags.", MessageType.Info);
            }

            foreach (GameplayTag tag in tags)
            {
                EditorGUILayout.LabelField(tag.ToString());
            }

            EditorGUI.indentLevel--;
        }

        private static void DrawAttributeSet(Type setType, AttributeSet attributeSet)
        {
            EditorGUILayout.LabelField(setType.Name, EditorStyles.boldLabel);

            EditorGUI.indentLevel++;

            FieldInfo[] fields = AttributeSet.GetAttributeDataFields(setType);
            if (fields.Length == 0)
            {
                EditorGUILayout.LabelField("No AttributeData fields.");
                EditorGUI.indentLevel--;
                return;
            }

            foreach (FieldInfo field in fields)
            {
                var data = (AttributeData)field.GetValue(attributeSet);
                DrawAttributeData(field.Name, data);
            }

            EditorGUI.indentLevel--;
        }

        private static void DrawAttributeData(string fieldName, AttributeData data)
        {
            Rect rect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
            Rect nameRect = new Rect(rect.x, rect.y, rect.width * NameColumnWidth, rect.height);
            Rect baseRect = new Rect(rect.x + rect.width * BaseColumnX, rect.y, rect.width * BaseColumnWidth, rect.height);
            Rect currentRect = new Rect(rect.x + rect.width * CurrentColumnX, rect.y, rect.width * CurrentColumnWidth, rect.height);

            EditorGUI.LabelField(nameRect, fieldName);
            EditorGUI.LabelField(baseRect, $"Base: {data.GetBaseValue():0.###}");
            EditorGUI.LabelField(currentRect, $"Current: {data.GetCurrentValue():0.###}");
        }

        private static void DrawActiveEffect(int index, ActiveGameplayEffect active, double worldTime)
        {
            GameplayEffectAsset def = active.Spec.Definition;

            EditorGUILayout.LabelField($"[{index}] {def.name}  ({def.Type})", EditorStyles.boldLabel);

            EditorGUI.indentLevel++;

            if (def.Type == GameplayEffectType.Duration)
            {
                EditorGUILayout.LabelField("Remaining", $"{active.GetTimeRemaining(worldTime):0.##} / {active.GetDuration():0.##} s");
            }

            float period = active.Spec.Period;
            if (period > 0f)
            {
                EditorGUILayout.LabelField("Next Period", $"{active.NextPeriodWorldTime:0.##} s (Period {period:0.##} s)");
            }

            DrawModifiers(active.Spec);
            DrawExecutions(active.Spec);
            DrawCapturedAttributes(active.Spec);

            EditorGUI.indentLevel--;
        }

        private static void DrawModifiers(GameplayEffectSpec spec)
        {
            EditorGUILayout.LabelField("Modifiers", EditorStyles.miniLabel);
            EditorGUI.indentLevel++;

            if (spec.Modifiers.Length == 0)
            {
                EditorGUILayout.LabelField("(none)");
            }
            else
            {
                for (int i = 0; i < spec.Modifiers.Length; i++)
                {
                    GameplayModifier def = spec.Definition.Modifiers[i];
                    EditorGUILayout.LabelField($"{def.ToResolvedAttribute()}  {def.Operation}  {spec.Modifiers[i].EvaluatedMagnitude:0.###}");
                }
            }

            EditorGUI.indentLevel--;
        }

        private static void DrawExecutions(GameplayEffectSpec spec)
        {
            EditorGUILayout.LabelField("Executions", EditorStyles.miniLabel);
            EditorGUI.indentLevel++;

            // 계산 클래스를 해석하지 못했거나 추상인 Execution은 공유 인스턴스가 없어 실행되지 않으므로 목록에서도 뺀다
            bool anyExecution = false;
            GameplayEffectAsset definition = spec.Definition;
            foreach (GameplayEffectExecutionDefinition executionDefinition in definition.Executions)
            {
                Type calculationClass = executionDefinition.CalculationClass;
                if (GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(calculationClass) != null)
                {
                    DrawExecutionRow(calculationClass);
                    anyExecution = true;
                }
            }

            if (!anyExecution)
            {
                EditorGUILayout.LabelField("(none)");
            }

            EditorGUI.indentLevel--;
        }

        /// <summary>Execution 한 줄. 더블클릭하면 해당 타입의 스크립트를 IDE로 연다(커서에 링크 힌트).</summary>
        private static void DrawExecutionRow(Type type)
        {
            Rect rect = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect());
            EditorGUI.LabelField(rect, $"{type.Name}  (double-click to open)", EditorStyles.linkLabel);
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);

            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.clickCount == 2 && rect.Contains(e.mousePosition))
            {
                OpenScriptForType(type);
                e.Use();
            }
        }

        /// <summary>타입 이름과 일치하는 <see cref="MonoScript"/> 에셋을 찾아 연다. <see cref="MonoScript.GetClass"/>가 파일명=클래스명일 때만 타입을 돌려주므로 그 규칙을 따르는 스크립트만 열린다(못 찾으면 경고).</summary>
        private static void OpenScriptForType(Type type)
        {
            foreach (string guid in AssetDatabase.FindAssets($"t:MonoScript {type.Name}"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                if (script != null && script.GetClass() == type)
                {
                    AssetDatabase.OpenAsset(script);
                    return;
                }
            }

            Debug.LogWarning($"[ASC Inspector] '{type.Name}' 스크립트 에셋을 찾지 못했다(파일명=클래스명이 아닐 수 있음).");
        }

        private static void DrawCapturedAttributes(GameplayEffectSpec spec)
        {
            EditorGUILayout.LabelField("Captured Attributes", EditorStyles.miniLabel);
            EditorGUI.indentLevel++;

            GameplayEffectAttributeCaptureSpecContainer container = spec.CapturedRelevantAttributes;
            if (container == null || SourceSpecsField == null || TargetSpecsField == null)
            {
                EditorGUILayout.LabelField("(unavailable)");
                EditorGUI.indentLevel--;
                return;
            }

            var sourceSpecs = SourceSpecsField.GetValue(container) as IReadOnlyList<GameplayEffectAttributeCaptureSpec>;
            var targetSpecs = TargetSpecsField.GetValue(container) as IReadOnlyList<GameplayEffectAttributeCaptureSpec>;

            int total = (sourceSpecs?.Count ?? 0) + (targetSpecs?.Count ?? 0);
            if (total == 0)
            {
                EditorGUILayout.LabelField("(none)");
                EditorGUI.indentLevel--;
                return;
            }

            DrawCaptureSpecList(spec, "Source", sourceSpecs);
            DrawCaptureSpecList(spec, "Target", targetSpecs);

            EditorGUI.indentLevel--;
        }

        private static void DrawCaptureSpecList(GameplayEffectSpec spec, string sourceLabel, IReadOnlyList<GameplayEffectAttributeCaptureSpec> specs)
        {
            if (specs == null)
            {
                return;
            }

            foreach (GameplayEffectAttributeCaptureSpec captureSpec in specs)
            {
                GameplayEffectAttributeCaptureDefinition def = captureSpec.BackingDefinition;
                string attributeName = def.Attribute.ToString();
                string snapshotTag = def.Snapshot ? "  (snapshot)" : "";
                string origin = ResolveCaptureOrigin(spec, def);

                string valueText;
                if (!captureSpec.IsValid)
                {
                    valueText = "미캡처/무효";
                }
                else
                {
                    // AttributeBased·Execution이 실제로 평가하는 문맥(이 Spec의 Source·Target 태그)으로 보여 준다
                    TagContainerAggregator capturedSourceTags = spec.CapturedSourceTags;
                    TagContainerAggregator capturedTargetTags = spec.CapturedTargetTags;
                    var evaluationParameters = new AggregatorEvaluateParameters(capturedSourceTags.GetAggregatedTags(), capturedTargetTags.GetAggregatedTags());

                    captureSpec.TryGetCapturedValue(AttributeCaptureValueType.BaseValue, evaluationParameters, out float baseValue);
                    captureSpec.TryGetCapturedValue(AttributeCaptureValueType.CurrentValue, evaluationParameters, out float currentValue);
                    valueText = $"Base: {baseValue:0.###}  Current: {currentValue:0.###}";
                }

                // 2-인자 LabelField(label,value)는 왼쪽을 labelWidth 고정폭에 그려 Attribute·Field·snapshot이 잘린다.
                // 한 줄 단일 문자열로 그려 컨트롤 전체 폭을 쓰게 한다(창을 늘린 만큼 다 보이도록).
                EditorGUILayout.LabelField($"{sourceLabel}  {attributeName}{snapshotTag}  «by {origin}»   →   {valueText}");
            }
        }

        /// <summary>이 캡처 정의를 컨테이너에 등록시킨 공급원을 역추적한다(<see cref="GameplayEffectSpec.SetupAttributeCaptureDefinitions"/>의 경로 — modifier magnitude(AttributeBased·계산 클래스) / Execution 계산 클래스의 캡처 정의). 컨테이너가 정의를 중복 제거하므로 여러 공급원이 같은 정의를 등록했으면 모두 모아 표시한다.</summary>
        private static string ResolveCaptureOrigin(GameplayEffectSpec spec, GameplayEffectAttributeCaptureDefinition def)
        {
            var origins = new List<string>();

            IReadOnlyList<GameplayModifier> modifiers = spec.Definition.Modifiers;
            for (int i = 0; i < modifiers.Count; i++)
            {
                GameplayModifier modifier = modifiers[i];
                GameplayEffectModifierMagnitude modifierMagnitude = modifier.ModifierMagnitude;
                if (modifierMagnitude.GetAttributeCaptureDefinitions().Contains(def))
                {
                    origins.Add($"Modifier[{i}]");
                }
            }

            GameplayEffectAsset definition = spec.Definition;
            foreach (GameplayEffectExecutionDefinition executionDefinition in definition.Executions)
            {
                var execution = GameplayEffectCalculation.GetDefaultObject<GameplayEffectExecution>(executionDefinition.CalculationClass);
                if (execution == null)
                {
                    continue;
                }

                IReadOnlyList<GameplayEffectAttributeCaptureDefinition> executionDefs = execution.GetAttributeCaptureDefinitions();
                if (executionDefs.Contains(def))
                {
                    origins.Add(execution.GetType().Name);
                }
            }

            return origins.Count == 0 ? "?" : string.Join(", ", origins);
        }
    }
}
