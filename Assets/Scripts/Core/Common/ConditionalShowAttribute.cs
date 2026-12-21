using System;
using UnityEngine;

namespace Core.Common
{
    public enum ConditionalOp
    {
        Equal,
        NotEqual,
        Greater,
        GreaterEqual,
        Less,
        LessEqual,
    }

    /// <summary>같은 클래스(struct) 안 다른 직렬화 필드 값에 따라 인스펙터에서 필드를 표시하거나 숨긴다. 여러 개 붙이면 모두 만족할 때만(AND) 보인다. 목록 필드엔 원소가 아니라 목록째 걸린다.</summary>
    /// <remarks>
    /// bool  : [ConditionalShow(nameof(_flag))]
    ///         [ConditionalShow(nameof(_flag), false)]
    /// enum  : [ConditionalShow(nameof(_type), MyEnum.Value)]
    ///         [ConditionalShow(nameof(_type), ConditionalOp.NotEqual, MyEnum.Value)]
    /// 숫자  : [ConditionalShow(nameof(_period), ConditionalOp.Greater, 0f)]
    /// </remarks>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = true, Inherited = true)]
    public sealed class ConditionalShowAttribute : PropertyAttribute
    {
        public string ConditionFieldName { get; }
        public ConditionalOp Op { get; }
        public object CompareValue { get; }

        /// <summary>bool 필드용.</summary>
        public ConditionalShowAttribute(string conditionFieldName, bool expectedValue = true) : this(conditionFieldName, ConditionalOp.Equal, expectedValue)
        {
        }

        /// <summary>enum 동등 비교용.</summary>
        public ConditionalShowAttribute(string conditionFieldName, object enumValue) : this(conditionFieldName, ConditionalOp.Equal, enumValue)
        {
        }

        /// <summary>연산자 비교용. enum·int·float 필드에 쓴다.</summary>
        public ConditionalShowAttribute(string conditionFieldName, ConditionalOp op, object compareValue) : base(applyToCollection: true)
        {
            ConditionFieldName = conditionFieldName;
            Op = op;
            CompareValue = compareValue;
        }
    }
}
