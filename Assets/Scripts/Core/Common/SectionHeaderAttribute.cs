using System;
using UnityEngine;

namespace Core.Common
{
    /// <summary>필드 위에 묶음 제목을 그린다. [Header]와 달리 필드의 일부라 [ConditionalShow]로 필드가 숨으면 제목도 함께 숨는다.</summary>
    /// <remarks>[ConditionalShow]보다 뒤, [Indent]보다 앞에 붙인다 — 드로어가 붙인 순서대로 이어져, 숨김이 제목까지 덮고 들여쓰기는 필드에만 걸린다.</remarks>
    [AttributeUsage(AttributeTargets.Field, Inherited = true)]
    public sealed class SectionHeaderAttribute : PropertyAttribute
    {
        public string Title { get; }

        public SectionHeaderAttribute(string title) : base(applyToCollection: true)
        {
            Title = title;
        }
    }
}
