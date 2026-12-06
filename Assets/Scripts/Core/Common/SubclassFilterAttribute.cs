using System;

namespace Core.Common
{
    /// <summary>
    /// <see cref="SubclassOf{TBase}"/>·[SerializeReferenceSelector] 필드에서 고를 수 있는 타입을 거르는 조건. 에디터 선택 후보에만 쓰고 런타임 해석에는 쓰지 않는다.
    /// 붙이지 않으면 public·추상 아님·제네릭 아님·무인자 생성자가 있는 하위 클래스만 후보다(베이스 자신 제외).
    /// </summary>
    /// <remarks>UE: TSubclassOf 메타 지정자(AllowAbstract·MustImplement·AllowedClasses·DisallowedClasses)</remarks>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SubclassFilterAttribute : Attribute
    {
        /// <summary>추상 클래스도 후보에 넣는다. [SerializeReference]는 인스턴스를 만들어야 해서 무시한다.</summary>
        public bool AllowAbstract { get; set; }

        /// <summary>베이스 타입 자신도 후보에 넣는다. 다른 조건은 똑같이 걸린다 — 베이스가 추상이면 <see cref="AllowAbstract"/>도 있어야 한다.</summary>
        public bool IncludeBaseType { get; set; }

        /// <summary>이 인터페이스들을 모두 구현한 타입만.</summary>
        public Type[] MustImplement { get; set; }

        /// <summary>비어 있지 않으면 이 타입들 중 하나이거나 그 하위인 타입만.</summary>
        public Type[] AllowedTypes { get; set; }

        /// <summary>이 타입들과 그 하위는 뺀다.</summary>
        public Type[] DisallowedTypes { get; set; }

        /// <summary>이 타입들만 정확히 뺀다(하위는 남긴다). 리스트 중복 제외처럼 그리는 쪽이 상황에 따라 채운다.</summary>
        public Type[] ExcludedTypes { get; set; }

        /// <summary>조건을 그대로 복사한다 — 필드의 필터를 바꾸지 않고 그리는 쪽 조건(제외 타입·추상 금지 등)을 덧붙일 때 쓴다.</summary>
        public SubclassFilterAttribute Clone()
        {
            return (SubclassFilterAttribute)MemberwiseClone();
        }
    }
}
