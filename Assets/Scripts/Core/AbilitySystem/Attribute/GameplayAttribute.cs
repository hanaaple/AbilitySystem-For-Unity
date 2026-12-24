using System;
using Core.Common;
using UnityEngine;
using UnityEngine.Serialization;

namespace Core.AbilitySystem.Attribute
{
    /// <summary>
    /// "어느 AttributeSet의 어느 필드냐"를 문자열 쌍(AQN + 필드명)으로 담는 직렬화용 참조 데이터.
    /// </summary>
    [Serializable]
    public struct GameplayAttribute : IEquatable<GameplayAttribute>
#if UNITY_EDITOR
        , IDataValidatable
#endif
    {
        [SerializeField] [FormerlySerializedAs("attributeSetTypeName")] private string _attributeSetTypeName;
        [SerializeField] [FormerlySerializedAs("fieldName")] private string _fieldName;

        public string AttributeSetTypeName => _attributeSetTypeName;
        public string FieldName => _fieldName;
        ///<summary>attributeSet·Field 문자열 중 하나라도 비었는지. 비지 않아도 타입 해석 성공까진 보장하지 않는다(그건 <see cref="ToAttributeHandle"/>).</summary>
        public bool IsEmpty => string.IsNullOrEmpty(_attributeSetTypeName) || string.IsNullOrEmpty(_fieldName);

        public GameplayAttribute(string attributeSetTypeName, string fieldName)
        {
            _attributeSetTypeName = attributeSetTypeName;
            _fieldName = fieldName;
        }

        public GameplayAttribute(GameplayAttributeHandle handle)
        {
            _attributeSetTypeName = handle.AttributeSetType?.AssemblyQualifiedName;
            _fieldName = handle.FieldName;
        }

        public override bool Equals(object obj)
        {
            return obj is GameplayAttribute other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(_attributeSetTypeName, _fieldName);
        }

        public override string ToString()
        {
            if (IsEmpty)
            {
                return "(none)";
            }

            var type = Type.GetType(_attributeSetTypeName);
            return $"{(type != null ? type.Name : _attributeSetTypeName)}.{_fieldName}";
        }

        public GameplayAttributeHandle ToAttributeHandle()
        {
            if (IsEmpty)
            {
                return default;
            }

            var type = Type.GetType(_attributeSetTypeName);
            GameplayAttributeHandle.TryCreate(type, _fieldName, out GameplayAttributeHandle handle);
            return handle;
        }

        public bool Equals(GameplayAttribute other)
        {
            return _attributeSetTypeName == other._attributeSetTypeName && _fieldName == other._fieldName;
        }

#if UNITY_EDITOR
        /// <summary>문자열이 있는데 AttributeSet 타입이나 필드를 찾지 못하면 오류. 비었으면 검사하지 않는다(꼭 골라야 하는지는 쓰는 쪽이 정한다).</summary>
        public DataValidationResult IsDataValid(DataValidationContext context, string pathName)
        {
            if (IsEmpty)
            {
                return DataValidationResult.NotValidated;
            }

            var type = Type.GetType(_attributeSetTypeName);
            if (type == null)
            {
                context.AddError($"{pathName}: AttributeSet 타입 '{_attributeSetTypeName}'을 찾지 못했다.");
                return DataValidationResult.Invalid;
            }

            if (!GameplayAttributeHandle.TryCreate(type, _fieldName, out _))
            {
                context.AddError($"{pathName}: '{type.Name}'에 어트리뷰트 필드 '{_fieldName}'가 없다.");
                return DataValidationResult.Invalid;
            }

            return DataValidationResult.Valid;
        }
#endif
    }
}
