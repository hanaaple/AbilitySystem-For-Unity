using System;
using UnityEngine;

namespace Core.Common.Curve
{
    /// <summary>커브 테이블의 한 행을 가리키는 참조 — 테이블 에셋 + 행 이름.</summary>
    /// <remarks>UE: FCurveTableRowHandle</remarks>
    [Serializable]
    public struct CurveTableRowHandle
#if UNITY_EDITOR
        : IDataValidatable
#endif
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

#if UNITY_EDITOR
        /// <summary>테이블이 있으면 행 이름이 비었거나 테이블에 없을 때 오류. 테이블 없이 행 이름만 있으면 경고(런타임은 Value만 쓴다).</summary>
        /// <remarks>UE: FScalableFloat::IsDataValid의 커브 행 검사</remarks>
        public DataValidationResult IsDataValid(DataValidationContext context, string pathName)
        {
            if (_curveTable != null)
            {
                if (string.IsNullOrEmpty(_rowName))
                {
                    context.AddError($"{pathName}: 커브 테이블 행 이름이 비었다.");
                    return DataValidationResult.Invalid;
                }

                if (_curveTable.FindCurve(_rowName, pathName, false) == null)
                {
                    context.AddError($"{pathName}: 커브 테이블 '{_curveTable.name}'에 '{_rowName}' 행이 없다.");
                    return DataValidationResult.Invalid;
                }
            }
            else if (!string.IsNullOrEmpty(_rowName))
            {
                context.AddWarning($"{pathName}: '{_rowName}' 행 이름은 있는데 커브 테이블이 없다. Value만 쓴다.");
            }

            return DataValidationResult.Valid;
        }
#endif
    }
}
