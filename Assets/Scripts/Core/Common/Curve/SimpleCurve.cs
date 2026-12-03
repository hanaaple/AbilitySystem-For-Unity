using System;
using System.Collections.Generic;
using UnityEngine;

namespace Core.Common.Curve
{
    /// <summary>시간(레벨) 순으로 정렬된 키들을 Linear·Constant로 잇는 커브. 키 범위 밖은 양 끝 키 값을 유지한다.</summary>
    /// <remarks>UE: FSimpleCurve</remarks>
    [Serializable]
    public class SimpleCurve
    {
        [SerializeField] private CurveInterpMode _interpMode = CurveInterpMode.Linear;

        // Evaluate의 이진 탐색이 시간 오름차순·시간 중복 없음에 기대므로, 편집 함수가 이 순서를 지킨다
        [SerializeField] private List<SimpleCurveKey> _keys = new();

        public CurveInterpMode InterpMode => _interpMode;
        public IReadOnlyList<SimpleCurveKey> Keys => _keys;

        /// <remarks>UE: FSimpleCurve::Eval</remarks>
        public float Evaluate(float time)
        {
            int count = _keys.Count;
            if (count == 0)
            {
                return 0f;
            }

            if (time <= _keys[0].Time)
            {
                return _keys[0].Value;
            }

            if (time >= _keys[count - 1].Time)
            {
                return _keys[count - 1].Value;
            }

            int upper = FindFirstKeyAfter(time);
            SimpleCurveKey from = _keys[upper - 1];
            SimpleCurveKey to = _keys[upper];

            if (_interpMode == CurveInterpMode.Constant)
            {
                return from.Value;
            }

            float alpha = (time - from.Time) / (to.Time - from.Time);
            return Mathf.Lerp(from.Value, to.Value, alpha);
        }

        /// <summary>같은 시간의 키가 있으면 값만 바꾸고, 없으면 순서에 맞게 끼워 넣는다.</summary>
        /// <returns>키의 인덱스.</returns>
        /// <remarks>UE: FSimpleCurve::UpdateOrAddKey</remarks>
        internal int UpdateOrAddKey(float time, float value)
        {
            int existing = FindKeyIndex(time);
            if (existing >= 0)
            {
                _keys[existing] = new SimpleCurveKey(_keys[existing].Time, value);
                return existing;
            }

            int insertAt = FindFirstKeyAfter(time);
            _keys.Insert(insertAt, new SimpleCurveKey(time, value));
            return insertAt;
        }

        /// <summary>키를 옮긴다. 다른 키와 시간이 겹치면 시간은 그대로 두고 값만 바꾼다.</summary>
        /// <returns>옮긴 뒤 키의 인덱스(시간이 바뀌면 순서가 달라질 수 있다).</returns>
        internal int SetKey(int index, float time, float value)
        {
            int existing = FindKeyIndex(time);
            if (existing >= 0 && existing != index)
            {
                time = _keys[index].Time;
            }

            _keys.RemoveAt(index);
            int insertAt = FindFirstKeyAfter(time);
            _keys.Insert(insertAt, new SimpleCurveKey(time, value));
            return insertAt;
        }

        internal void RemoveKeyAt(int index)
        {
            _keys.RemoveAt(index);
        }

        internal void SetInterpMode(CurveInterpMode interpMode)
        {
            _interpMode = interpMode;
        }

        /// <returns>같은 시간(근사 비교)의 키 인덱스. 없으면 -1.</returns>
        internal int FindKeyIndex(float time)
        {
            for (int i = 0; i < _keys.Count; i++)
            {
                if (Mathf.Approximately(_keys[i].Time, time))
                {
                    return i;
                }
            }

            return -1;
        }

        private int FindFirstKeyAfter(float time)
        {
            int low = 0;
            int high = _keys.Count;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (_keys[mid].Time <= time)
                {
                    low = mid + 1;
                }
                else
                {
                    high = mid;
                }
            }

            return low;
        }
    }
}
