using System;
using UnityEngine;

namespace Core.Common.Curve
{
    /// <remarks>UE: FSimpleCurveKey</remarks>
    [Serializable]
    public struct SimpleCurveKey
    {
        [SerializeField] private float _time;
        [SerializeField] private float _value;

        public float Time => _time;
        public float Value => _value;

        public SimpleCurveKey(float time, float value)
        {
            _time = time;
            _value = value;
        }
    }
}
