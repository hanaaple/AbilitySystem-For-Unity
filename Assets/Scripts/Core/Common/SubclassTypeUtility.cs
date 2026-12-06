using System;

namespace Core.Common
{
    /// <summary><see cref="SubclassOf{TBase}"/>에 저장된 AQN을 <see cref="Type"/>으로 되돌린다.</summary>
    public static class SubclassTypeUtility
    {
        /// <summary>비었거나 타입을 못 찾으면 null.</summary>
        public static Type Resolve(string aqn)
        {
            return string.IsNullOrEmpty(aqn) ? null : Type.GetType(aqn);
        }

        /// <summary><typeparamref name="TBase"/> 자신이나 그 하위가 아니면(비었거나·못 찾았거나·다른 계열) null. 추상 타입도 돌려준다 — 인스턴스가 필요한 쪽이 거른다.</summary>
        public static Type ResolveSubclass<TBase>(string aqn)
        {
            Type type = Resolve(aqn);
            if (type == null || !typeof(TBase).IsAssignableFrom(type))
            {
                return null;
            }

            return type;
        }
    }
}
