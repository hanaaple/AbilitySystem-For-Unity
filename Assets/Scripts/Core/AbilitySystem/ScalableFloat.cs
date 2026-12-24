using System;
using Core.Common;
using Core.Common.Curve;
using UnityEngine;

namespace Core.AbilitySystem
{
    /// <summary>레벨에 따라 커지는 수치 — 커브 테이블 행이 있으면 Value × 커브(레벨), 없으면 Value.</summary>
    /// <remarks>UE: FScalableFloat</remarks>
    [Serializable]
    public struct ScalableFloat
#if UNITY_EDITOR
        : IDataValidatable
#endif
    {
        [SerializeField] private float _value;
        [SerializeField] private CurveTableRowHandle _curve;

        public float Value => _value;
        public CurveTableRowHandle Curve => _curve;

        public ScalableFloat(float value)
        {
            _value = value;
            _curve = default;
        }

        public ScalableFloat(float value, CurveTableRowHandle curve)
        {
            _value = value;
            _curve = curve;
        }

        /// <summary>행을 못 찾으면 경고를 남기고 Value를 쓴다.</summary>
        /// <remarks>UE: FScalableFloat::GetValueAtLevel</remarks>
        public float GetValueAtLevel(float level, string contextString = null)
        {
            if (!_curve.IsNull)
            {
                SimpleCurve curve = _curve.GetCurve(contextString);
                if (curve != null)
                {
                    return _value * curve.Evaluate(level);
                }
            }
            else if (!string.IsNullOrEmpty(_curve.RowName))
            {
                Debug.LogWarning($"[ScalableFloat] '{_curve.RowName}' 행 이름은 있는데 커브 테이블이 없다 ({contextString}). Value를 쓴다.");
            }

            return _value;
        }

#if UNITY_EDITOR
        /// <summary>커브 테이블 행 설정을 검사한다 — 테이블이 있는데 행이 비었거나 없으면 오류, 테이블 없이 행 이름만 있으면 경고.</summary>
        /// <remarks>UE: FScalableFloat::IsDataValid</remarks>
        public DataValidationResult IsDataValid(DataValidationContext context, string pathName)
        {
            return _curve.IsDataValid(context, pathName);
        }
#endif
    }
}
