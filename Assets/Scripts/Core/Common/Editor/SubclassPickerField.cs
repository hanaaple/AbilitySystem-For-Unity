using System;
using UnityEditor;
using UnityEngine;

namespace Core.Common.Editor
{
    /// <summary>
    /// 서브클래스 선택기의 한 줄 — 왼쪽은 선택된 타입의 소스 스크립트를 오브젝트 참조 필드처럼(단일 클릭→Project ping, 더블 클릭→스크립트 열기), 오른쪽은 타입 선택 풀다운 버튼.
    /// 무엇을 고르고 어디에 넣을지는 호출측(<see cref="SubclassOfDrawer"/>·<see cref="SerializeReferenceSelectorDrawer"/>, 어트리뷰트 선택기)이 정한다.
    /// </summary>
    internal static class SubclassPickerField
    {
        private const float DropdownWidth = 18f;
        private const float Gap = 2f;

        /// <summary>
        /// 한 줄을 그리고 풀다운 버튼이 눌렸으면 true. <paramref name="popupRect"/>는 팝업을 띄울 자리 — 버튼이 아니라 필드 영역 기준(왼쪽 정렬)이되, 필드가 팝업 최소폭보다 넓으면 최소폭으로 고정해 과하게 넓어지지 않게 한다.
        /// <paramref name="currentName"/>은 <paramref name="current"/>가 null일 때 None(빈 이름)과 Missing(해석 실패)을 가르는 데 쓴다.
        /// </summary>
        public static bool Draw(Rect position, Type current, string currentName, out Rect popupRect)
        {
            string display = current != null
                ? ObjectNames.NicifyVariableName(current.Name)
                : string.IsNullOrEmpty(currentName) ? "None" : "Missing";

            return DrawWithDisplay(position, current, display, out popupRect);
        }

        /// <summary>
        /// 표시 글자를 호출측이 정하는 한 줄(예: 어트리뷰트 선택기의 "Set.Attribute"). <paramref name="scriptType"/>은 아이콘·ping/open 대상 스크립트의 타입이고, null이면 비활성 표시만 한다.
        /// </summary>
        public static bool DrawWithDisplay(Rect position, Type scriptType, string display, out Rect popupRect)
        {
            Rect scriptRect = new Rect(position.x, position.y, position.width - DropdownWidth - Gap, position.height);
            Rect dropdownRect = new Rect(position.xMax - DropdownWidth, position.y, DropdownWidth, position.height);

            DrawScriptField(scriptRect, scriptType, display);

            popupRect = position;
            if (popupRect.width > SubclassAdvancedDropdown.MinWidth)
            {
                popupRect.width = SubclassAdvancedDropdown.MinWidth;
            }

            return EditorGUI.DropdownButton(dropdownRect, GUIContent.none, FocusType.Keyboard, EditorStyles.miniPullDown);
        }

        private static void DrawScriptField(Rect rect, Type scriptType, string display)
        {
            MonoScript script = scriptType != null ? EditorTypeUtility.FindScript(scriptType) : null;

            Texture icon = script != null ? AssetPreview.GetMiniThumbnail(script) : null;

            // 칸보다 긴 내용은 IMGUI가 아이콘째 밀어 왼쪽부터 잘린다. 이름 끝을 줄여 아이콘·앞부분을 남기고, 전체 이름은 툴팁으로 둔다
            string shown = TruncateToFit(display, icon, rect, EditorStyles.objectField);
            var content = new GUIContent(shown, icon, display);

            // 스크립트를 못 찾으면(None·Missing·파일명≠클래스명) ping/open 대상이 없으므로 비활성 표시.
            // 시각만 오브젝트 필드 스타일 박스로 그린다.
            using (new EditorGUI.DisabledScope(script == null))
            {
                GUI.Label(rect, content, EditorStyles.objectField);
            }

            // 클릭/더블클릭은 MouseDown 이벤트에서 직접 처리한다.
            // GUI.Button은 MouseUp에 발동하는데 그 시점 clickCount가 더블클릭을 신뢰성 있게 담지 못한다.
            if (script != null && Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition))
            {
                if (Event.current.clickCount >= 2)
                {
                    AssetDatabase.OpenAsset(script);
                }
                else
                {
                    EditorGUIUtility.PingObject(script);
                }

                Event.current.Use();
            }
        }

        // 아이콘을 포함한 내용이 rect에 들어가도록 text 끝을 "…"로 줄인다. 다 들어가면 그대로.
        // 아이콘은 원본 크기가 아니라 줄 높이에 맞춰 그려지므로 CalcSize에 넣지 않고 줄 높이만큼 자리로 뺀다.
        private static string TruncateToFit(string text, Texture icon, Rect rect, GUIStyle style)
        {
            float textWidth = rect.width - (icon != null ? rect.height : 0f);
            if (style.CalcSize(new GUIContent(text)).x <= textWidth)
            {
                return text;
            }

            for (int length = text.Length - 1; length > 0; length--)
            {
                string candidate = text.Substring(0, length).TrimEnd() + "…";
                if (style.CalcSize(new GUIContent(candidate)).x <= textWidth)
                {
                    return candidate;
                }
            }

            return "…";
        }
    }
}
