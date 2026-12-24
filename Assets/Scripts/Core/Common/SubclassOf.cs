using System;
using UnityEngine;

namespace Core.Common
{
    /// <summary>
    /// <typeparamref name="TBase"/>(자신 또는 하위) 타입 하나를 가리키는 직렬화 타입 참조. AQN 문자열로 저장하고, 인스펙터에서는 서브클래스 드롭다운으로 그린다(후보 조건은 필드의 <see cref="SubclassFilterAttribute"/>, 에디터 전용).
    /// 해석은 역직렬화·생성 때 한 번만 한다 — 쓸 때마다 AQN을 해석하지 않고, 해석 실패 경고도 그때 한 번 남긴다. 에디터에서 고르면 대상 객체가 다시 역직렬화되며 새로 해석된다.
    /// </summary>
    /// <remarks>UE: TSubclassOf</remarks>
    [Serializable]
    public struct SubclassOf<TBase> : ISerializationCallbackReceiver
#if UNITY_EDITOR
        , IDataValidatable
#endif
    {
        [SerializeField] private string _typeName;

        [NonSerialized] private Type _type;

        /// <summary><typeparamref name="TBase"/> 자신 또는 하위 타입(추상일 수 있음). 비었거나 해석에 실패하면 null.</summary>
        public Type Type => _type;

        /// <summary>타입 이름이 비었는가 — 미지정(빈칸)과 해석 실패를 가르는 데 쓴다.</summary>
        public bool IsEmpty => string.IsNullOrEmpty(_typeName);

        public SubclassOf(string typeName)
        {
            _typeName = typeName;
            _type = Resolve(typeName);
        }

#if UNITY_EDITOR
        /// <summary>타입 이름이 있는데 해석에 실패했거나 추상이면 오류 — 인스턴스를 만들 수 없다. 비었으면 검사하지 않는다(꼭 골라야 하는지는 쓰는 쪽이 정한다).</summary>
        public DataValidationResult IsDataValid(DataValidationContext context, string pathName)
        {
            if (IsEmpty)
            {
                return DataValidationResult.NotValidated;
            }

            if (_type == null)
            {
                context.AddError($"{pathName}: 클래스 '{_typeName}'를 찾지 못했다. {typeof(TBase).Name} 자신이나 그 하위 타입이어야 한다.");
                return DataValidationResult.Invalid;
            }

            if (_type.IsAbstract)
            {
                context.AddError($"{pathName}: '{_type.Name}'는 추상 클래스라 인스턴스를 만들 수 없다.");
                return DataValidationResult.Invalid;
            }

            return DataValidationResult.Valid;
        }
#endif

        void ISerializationCallbackReceiver.OnBeforeSerialize()
        {
        }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            _type = Resolve(_typeName);
        }

        private static Type Resolve(string typeName)
        {
            Type type = SubclassTypeUtility.ResolveSubclass<TBase>(typeName);
            if (type == null && !string.IsNullOrEmpty(typeName))
            {
                Debug.LogWarning($"[{typeof(TBase).Name}] 클래스 해석 실패 — '{typeName}'. {typeof(TBase).Name} 자신이나 그 하위 타입이어야 한다.");
            }

            return type;
        }
    }
}
