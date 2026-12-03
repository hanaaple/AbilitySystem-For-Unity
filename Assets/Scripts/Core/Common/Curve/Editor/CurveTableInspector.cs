using UnityEditor;
using UnityEngine;

namespace Core.Common.Curve.Editor
{
    [CustomEditor(typeof(CurveTable))]
    internal sealed class CurveTableInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if (GUILayout.Button("Open Curve Table Editor", GUILayout.Height(24f)))
            {
                CurveTableEditorWindow.Open((CurveTable)target);
            }

            EditorGUILayout.Space();

            // 편집은 창에서 사본에 하고 저장 때 반영한다. 인스펙터가 에셋을 바로 고치면 그 흐름을 건너뛰고, 창에 저장 안 된 변경이 있으면 저장 때 덮인다
            using (new EditorGUI.DisabledScope(true))
            {
                DrawDefaultInspector();
            }
        }
    }
}
