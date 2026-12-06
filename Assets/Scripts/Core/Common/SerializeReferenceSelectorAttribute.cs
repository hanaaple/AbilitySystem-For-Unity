using System;
using UnityEngine;

namespace Core.Common
{
    /// <summary>[SerializeReference] 필드에 붙여 <see cref="BaseType"/>의 구체 서브클래스를 골라 인스턴스를 넣게 하는 속성(고른 인스턴스의 필드까지 그림). 타입만 가리키는 참조는 이 속성 대신 <see cref="SubclassOf{TBase}"/>를 쓴다. 자주 쓰는 베이스는 이 속성을 상속한 별칭 속성으로 감쌀 수 있다(드로어는 useForChildren로 공용).</summary>
    [AttributeUsage(AttributeTargets.Field)]
    public class SerializeReferenceSelectorAttribute : PropertyAttribute
    {
        public Type BaseType { get; }

        public SerializeReferenceSelectorAttribute(Type baseType)
        {
            BaseType = baseType;
        }
    }
}
