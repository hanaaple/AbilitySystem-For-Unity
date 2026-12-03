using System;
using UnityEngine;

namespace Core.Common.Curve
{
    /// <summary>커브 테이블의 한 행을 가리키는 참조 — 테이블 에셋 + 행 이름.</summary>
    /// <remarks>UE: FCurveTableRowHandle</remarks>
    [Serializable]
    public struct CurveTableRowHandle
    {
        [SerializeField] private CurveTable _curveTable;
        [SerializeField] private string _rowName;

        public CurveTable CurveTable => _curveTable;
        public string RowName => _rowName;

        /// <summary>테이블이 비었으면 true. 행 이름만 있는 경우도 null로 본다.</summary>
        /// <remarks>UE: FCurveTableRowHandle::IsNull</remarks>
        public bool IsNull => _curveTable == null;

        public CurveTableRowHandle(CurveTable curveTable, string rowName)
        {
            _curveTable = curveTable;
            _rowName = rowName;
        }

        /// <returns>가리키는 행의 커브. 테이블이 없거나 행이 없으면 null.</returns>
        /// <remarks>UE: FCurveTableRowHandle::GetCurve</remarks>
        public SimpleCurve GetCurve(string contextString, bool warnIfNotFound = true)
        {
            if (_curveTable == null)
            {
                return null;
            }

            return _curveTable.FindCurve(_rowName, contextString, warnIfNotFound);
        }
    }
}
