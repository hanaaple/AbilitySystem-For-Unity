using System;
using UnityEngine;

namespace Core.Common
{
    /// <summary>인스펙터에서 필드를 지정한 칸만큼 들여 그린다. [Header] 묶음 아래 필드를 제목보다 한 칸 들일 때 쓴다.</summary>
    /// <remarks>목록 필드엔 원소가 아니라 목록째 걸린다. [ConditionalShow] 등 다른 속성 드로어와 함께 붙여도 체인으로 이어져 각자 동작한다.</remarks>
    [AttributeUsage(AttributeTargets.Field, Inherited = true)]
    public sealed class IndentAttribute : PropertyAttribute
    {
        public int Level { get; }

        public IndentAttribute(int level = 1) : base(applyToCollection: true)
        {
            Level = level;
        }
    }
}
