using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Core.Common.Editor
{
    /// <summary>
    /// 인스펙터에 대상의 데이터 검증 결과를 그린다 — 오류와 경고를 등급마다 상자 하나로, 문제가 없으면 아무것도 그리지 않는다.
    /// 인스펙터가 하나씩 들고 Layout 이벤트마다 다시 검사해, 대상이 아닌 곳(태그 목록·커브 테이블·코드)이 바뀌어도 바로 반영된다.
    /// </summary>
    /// <remarks>UE: UGameplayEffect::EditorStatusText</remarks>
    public sealed class DataValidationStatusBox
    {
        private const string ErrorIconName = "console.erroricon";
        private const string WarningIconName = "console.warnicon";

        private string _errorText;
        private string _warningText;

        public void Draw(IDataValidatable target, string pathName)
        {
            // Layout과 Repaint가 같은 상자를 그려야 하므로 Layout에서만 다시 검사한다
            if (Event.current.type == EventType.Layout)
            {
                var context = new DataValidationContext();
                target.IsDataValid(context, pathName);
                _errorText = JoinMessages(context, DataValidationSeverity.Error);
                _warningText = JoinMessages(context, DataValidationSeverity.Warning);
            }

            if (_errorText != null)
            {
                DrawBox(_errorText, ErrorIconName);
            }

            if (_warningText != null)
            {
                DrawBox(_warningText, WarningIconName);
            }
        }

        // EditorGUILayout.HelpBox는 컨트롤 ID를 써서, 입력 도중 상자가 생기면 뒤 칸들의 ID가 밀려 입력이 다른 칸에 들어간다
        private static void DrawBox(string text, string iconName)
        {
            GUIContent icon = EditorGUIUtility.IconContent(iconName);
            var content = new GUIContent(text, icon.image);
            Rect rect = GUILayoutUtility.GetRect(content, EditorStyles.helpBox);
            if (Event.current.type == EventType.Repaint)
            {
                EditorStyles.helpBox.Draw(rect, content, false, false, false, false);
            }
        }

        /// <returns>그 등급의 메시지를 줄마다 하나씩 이은 글. 없으면 null.</returns>
        private static string JoinMessages(DataValidationContext context, DataValidationSeverity severity)
        {
            var messages = new List<string>();
            foreach (DataValidationIssue issue in context.Issues)
            {
                if (issue.Severity == severity)
                {
                    messages.Add(issue.Message);
                }
            }

            return messages.Count > 0 ? string.Join("\n", messages) : null;
        }
    }
}
