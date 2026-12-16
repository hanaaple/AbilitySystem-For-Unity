using System;
using UnityEngine;

namespace Core.Common
{
    /// <summary>인스펙터 라벨을 필드 이름 대신 이 글로 그린다(단위 표기·짧은 이름). 툴팁은 필드 [Tooltip]을 그대로 쓴다.</summary>
    [AttributeUsage(AttributeTargets.Field, Inherited = true)]
    public sealed class InspectorLabelAttribute : PropertyAttribute
    {
        public string Text { get; }

        public InspectorLabelAttribute(string text) : base(applyToCollection: true)
        {
            Text = text;
        }
    }
}
