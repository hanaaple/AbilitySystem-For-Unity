using System.Collections.Generic;
using UnityEngine;

namespace Core.Common.Curve
{
    /// <summary>이름 붙은 커브(행)들을 모은 에셋.</summary>
    /// <remarks>UE: UCurveTable (SimpleCurves 모드)</remarks>
    [CreateAssetMenu(menuName = "Ability System/Curve Table", fileName = "CT_New")]
    public class CurveTable : ScriptableObject
    {
        [SerializeField] private List<CurveTableRow> _rows = new();

        public IReadOnlyList<CurveTableRow> Rows => _rows;

        /// <returns>이름이 같은 행의 커브. 없으면 null.</returns>
        /// <remarks>UE: UCurveTable::FindSimpleCurve</remarks>
        public SimpleCurve FindCurve(string rowName, string contextString, bool warnIfNotFound = true)
        {
            foreach (CurveTableRow row in _rows)
            {
                if (row.RowName == rowName)
                {
                    return row.Curve;
                }
            }

            if (warnIfNotFound)
            {
                Debug.LogWarning($"[CurveTable] '{name}'에 '{rowName}' 행이 없다 ({contextString}).");
            }

            return null;
        }

        internal CurveTableRow AddRow(string rowName)
        {
            var row = new CurveTableRow(rowName);
            _rows.Add(row);
            return row;
        }

        internal void RemoveRowAt(int index)
        {
            _rows.RemoveAt(index);
        }
    }
}
