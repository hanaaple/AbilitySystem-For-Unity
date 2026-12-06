using System;
using UnityEngine;

namespace Core.Common
{
    /// <summary>
    /// <see cref="SubclassSelectorAttribute"/> 문자열 필드의 해석 결과를 그 필드 옆에 들고 있는 캐시 — 쓸 때마다 AQN을 해석하지 않고, 문자열이 바뀔 때(에디터 편집)만 다시 해석한다.
    /// 해석 실패 경고도 그때 한 번만 남긴다. 값 타입이라 readonly가 아닌 필드에 두어야 결과가 남는다.
    /// </summary>
    public struct SubclassTypeCache<TBase>
    {
        private string _resolvedName;
        private Type _resolvedType;

        /// <summary><typeparamref name="TBase"/>의 구체 서브클래스. 비었거나 해석에 실패하면 null.</summary>
        public Type Resolve(string aqn)
        {
            if (!string.Equals(_resolvedName, aqn, StringComparison.Ordinal))
            {
                _resolvedType = SubclassTypeUtility.ResolveConcreteSubclass<TBase>(aqn);
                _resolvedName = aqn;
                if (_resolvedType == null && !string.IsNullOrEmpty(aqn))
                {
                    Debug.LogWarning($"[{typeof(TBase).Name}] 클래스 해석 실패 — '{aqn}'. {typeof(TBase).Name}의 구체 서브클래스여야 한다.");
                }
            }

            return _resolvedType;
        }
    }
}
