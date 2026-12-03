using System;
using UnityEngine;

namespace Core.Common.Curve
{
    /// <summary>커브 테이블의 한 행 — 이름으로 찾는 커브 하나.</summary>
    [Serializable]
    public class CurveTableRow
    {
        [SerializeField] private string _rowName;
        [SerializeField] private SimpleCurve _curve = new();

        public string RowName => _rowName;
        public SimpleCurve Curve => _curve;

        public CurveTableRow(string rowName)
        {
            _rowName = rowName;
        }

        internal void SetRowName(string rowName)
        {
            _rowName = rowName;
        }
    }
}
