using System.Collections.Generic;
using Core.AbilitySystem.Editor;
using Core.AbilitySystem.Tag.Editor;
using Core.Common.Editor;
using UnityEditor;
using UnityEngine;

namespace Core.AbilitySystem.Effect.Editor
{
    /// <summary>
    /// GameplayEffectModifierMagnitude를 옅은 박스 안에 그린다 — 접기 제목 + Calc Type + 값 영역. 값 영역은 Calc Type 뒤 필드를 차례로 그리고,
    /// 어느 필드가 보일지는 각 필드의 [ConditionalShow]가 정한다(드로어는 Calc Type별 필드를 모른다). 대응 필드가 없는 미구현 타입만 안내를 그린다.
    /// 접으면 제목 옆 한 줄 요약만 남는다. GE Modifier와 Execution Calculation Modifier가 같이 쓴다.
    /// </summary>
    [CustomPropertyDrawer(typeof(GameplayEffectModifierMagnitude))]
    public sealed class GameplayEffectModifierMagnitudeDrawer : PropertyDrawer
    {
        private const string MagnitudeCalculationTypeName = "_magnitudeCalculationType";
        private const string ScalableFloatMagnitudeName = "_scalableFloatMagnitude";
        private const string SetByCallerDataTagPath = "_setByCallerMagnitude._dataTag";

        private const string Title = "Modifier Magnitude";
        private const float LineGap = 4f;
        private const float BoxPadX = 4f;
        private const float BoxPadY = 3f;
        private const int PlannedHelpBoxLines = 2;

        // 부모 인스펙터의 다른 접기(Source/Target Tags)와 화살표 자리를 맞춘다.
        private const float FoldoutIndent = 10f;

        // 접으면 제목 줄만, 펼치면 Calc Type + 값 영역까지. 값 영역의 각 행 위에 LineGap을 둔다.
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float lineH = EditorGUIUtility.singleLineHeight;
            float spacing = lineH + LineGap;
            if (!property.isExpanded)
            {
                return spacing;
            }

            float height = spacing + lineH;
            foreach (SerializedProperty payload in GetPayloads(property))
            {
                float payloadH = EditorGUI.GetPropertyHeight(payload, true);
                if (payloadH > 0f)
                {
                    height += LineGap + payloadH;
                }
            }

            if (IsPlanned(GetCalc(property)))
            {
                height += LineGap + lineH * PlannedHelpBoxLines;
            }

            return height;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            SerializedProperty calcType = property.FindPropertyRelative(MagnitudeCalculationTypeName);
            MagnitudeCalculationType calc = GetCalc(property);

            float lineH = EditorGUIUtility.singleLineHeight;
            float spacing = lineH + LineGap;

            // 박스는 내용보다 조금 넓게 칠해 위아래 행과 구분한다.
            Rect boxRect = new Rect(position.x - BoxPadX, position.y - BoxPadY, position.width + BoxPadX * 2, GetPropertyHeight(property, label) + BoxPadY * 2);
            EditorGUI.DrawRect(boxRect, new Color(0f, 0f, 0f, 0.12f));

            string title = property.isExpanded ? Title : $"{Title}   —   {GetSummary(property, calc)}";
            Rect foldoutRect = new Rect(position.x + FoldoutIndent, position.y, position.width - FoldoutIndent, lineH);
            property.isExpanded = EditorGUI.Foldout(foldoutRect, property.isExpanded, title, true, EditorDrawUtility.BoldFoldoutStyle);

            if (!property.isExpanded)
            {
                return;
            }

            float y = position.y + spacing;
            EditorGUI.PropertyField(new Rect(position.x, y, position.width, lineH), calcType, new GUIContent("Calc Type"));
            y += lineH;

            foreach (SerializedProperty payload in GetPayloads(property))
            {
                float payloadH = EditorGUI.GetPropertyHeight(payload, true);
                if (payloadH <= 0f)
                {
                    continue;
                }

                y += LineGap;
                EditorGUI.PropertyField(new Rect(position.x, y, position.width, payloadH), payload, true);
                y += payloadH;
            }

            if (IsPlanned(calc))
            {
                y += LineGap;
                Rect helpRect = new Rect(position.x, y, position.width, lineH * PlannedHelpBoxLines);
                EditorGUI.HelpBox(helpRect, $"{ObjectNames.NicifyVariableName(calc.ToString())}: 구현 예정. 지금은 적용하면 계산 실패로 0이 들어가고 경고가 남는다.", MessageType.Info);
            }
        }

        private static MagnitudeCalculationType GetCalc(SerializedProperty property)
        {
            SerializedProperty calcType = property.FindPropertyRelative(MagnitudeCalculationTypeName);
            return (MagnitudeCalculationType)calcType.enumValueIndex;
        }

        // 대응 필드가 없어 [ConditionalShow]로 표현할 수 없는 타입 — 안내만 그린다.
        private static bool IsPlanned(MagnitudeCalculationType calc)
        {
            return calc == MagnitudeCalculationType.CustomCalculationClass;
        }

        /// <summary>Calc Type을 뺀 직계 자식 필드(Calc Type별 값). 새 Calc Type은 필드 + [ConditionalShow]만 추가하면 여기 잡힌다.</summary>
        private static List<SerializedProperty> GetPayloads(SerializedProperty property)
        {
            var payloads = new List<SerializedProperty>();
            SerializedProperty iterator = property.Copy();
            SerializedProperty end = property.GetEndProperty();

            bool enterChildren = true;
            while (iterator.NextVisible(enterChildren) && !SerializedProperty.EqualContents(iterator, end))
            {
                enterChildren = false;
                if (iterator.name != MagnitudeCalculationTypeName)
                {
                    payloads.Add(iterator.Copy());
                }
            }

            return payloads;
        }

        /// <summary>접었을 때 제목 옆에 붙이는 한 줄 요약.</summary>
        private static string GetSummary(SerializedProperty property, MagnitudeCalculationType calc)
        {
            string calcLabel = ObjectNames.NicifyVariableName(calc.ToString());
            switch (calc)
            {
                case MagnitudeCalculationType.ScalableFloat:
                {
                    SerializedProperty scalableFloat = property.FindPropertyRelative(ScalableFloatMagnitudeName);
                    return $"{calcLabel}  {ScalableFloatDrawer.GetSummary(scalableFloat)}";
                }

                case MagnitudeCalculationType.SetByCaller:
                {
                    SerializedProperty setByCallerDataTag = property.FindPropertyRelative(SetByCallerDataTagPath);
                    List<string> tagNames = GameplayTagPropertyHandle.ReadTagNames(setByCallerDataTag, false);
                    return tagNames.Count > 0 ? $"{calcLabel}  {tagNames[0]}" : $"{calcLabel}  (태그 없음)";
                }

                case MagnitudeCalculationType.CustomCalculationClass:
                {
                    return $"{calcLabel} (구현 예정)";
                }

                default:
                {
                    return calcLabel;
                }
            }
        }
    }
}
