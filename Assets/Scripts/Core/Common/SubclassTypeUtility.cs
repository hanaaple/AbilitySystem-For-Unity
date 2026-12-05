using System;

namespace Core.Common
{
    /// <summary><see cref="SubclassSelectorAttribute"/> 문자열 필드에 저장된 AQN을 <see cref="Type"/>으로 되돌린다.</summary>
    public static class SubclassTypeUtility
    {
        /// <summary>비었거나 타입을 못 찾으면 null.</summary>
        public static Type Resolve(string aqn)
        {
            return string.IsNullOrEmpty(aqn) ? null : Type.GetType(aqn);
        }

        /// <summary><typeparamref name="TBase"/>의 구체 서브클래스가 아니면(비었거나·못 찾았거나·추상·다른 계열) null.</summary>
        public static Type ResolveConcreteSubclass<TBase>(string aqn)
        {
            Type type = Resolve(aqn);
            if (type == null || type.IsAbstract || !typeof(TBase).IsAssignableFrom(type))
            {
                return null;
            }

            return type;
        }
    }
}
