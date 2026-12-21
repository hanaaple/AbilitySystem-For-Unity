using System;
using System.Collections.Generic;
using Core.AbilitySystem.Attribute;
using UnityEngine;

namespace Core.AbilitySystem.Effect
{
    /// <summary>
    /// Execution의 계산 결과를 담는 출력 컨테이너 — Execution은 여기에만 쓰고 어트리뷰트를 직접 건드리지 않는다. 값으로 넘겨도 같은 버퍼를 가리켜 추가분·표시가 호출측에 반영된다.
    /// 반드시 <see cref="Create"/>로 만든다 — struct라 default/new()면 내부 버퍼가 null이다.
    /// </summary>
    /// <remarks>UE: FGameplayEffectCustomExecutionOutput</remarks>
    public readonly struct GameplayEffectExecutionOutput
    {
        private const int DefaultCapacity = 4;

        private readonly OutputBuffer _buffer;

        public IReadOnlyList<GameplayModifierEvaluatedData> OutputModifiers => _buffer?.Modifiers ?? (IReadOnlyList<GameplayModifierEvaluatedData>)Array.Empty<GameplayModifierEvaluatedData>();

        /// <summary>Execution이 출력 modifier에 스택 수를 직접 반영했는지 — true면 GE가 출력에 스택 수를 쌓지 않는다.</summary>
        /// <remarks>UE: FGameplayEffectCustomExecutionOutput::IsStackCountHandledManually</remarks>
        public bool IsStackCountHandledManually => _buffer != null && _buffer.StackCountHandledManually;

        public GameplayEffectExecutionOutput(int capacity)
        {
            _buffer = new OutputBuffer(capacity);
        }

        public static GameplayEffectExecutionOutput Create()
        {
            return new GameplayEffectExecutionOutput(DefaultCapacity);
        }

        public void AddOutputModifier(GameplayAttributeHandle handle, float magnitude, GameplayModifierOperation operation)
        {
            AddOutputModifier(new GameplayModifierEvaluatedData(handle, magnitude, operation));
        }

        public void AddOutputModifier(GameplayModifierEvaluatedData evaluatedData)
        {
            if (_buffer == null)
            {
                Debug.LogWarning("[GEExecutionOutput] Create() 없이 만든 인스턴스라 출력이 무시됩니다.");
                return;
            }

            _buffer.Modifiers.Add(evaluatedData);
        }

        /// <summary>Execution이 출력 modifier에 스택 수를 직접 반영했다고 표시한다 — GE가 출력에 스택 수를 다시 쌓지 않는다.</summary>
        /// <remarks>UE: FGameplayEffectCustomExecutionOutput::MarkStackCountHandledManually</remarks>
        public void MarkStackCountHandledManually()
        {
            if (_buffer == null)
            {
                Debug.LogWarning("[GEExecutionOutput] Create() 없이 만든 인스턴스라 표시가 무시됩니다.");
                return;
            }

            _buffer.StackCountHandledManually = true;
        }

        // struct를 값으로 넘겨도 Execution이 쓴 출력·표시가 호출측에 남도록 참조로 둔다.
        private sealed class OutputBuffer
        {
            public readonly List<GameplayModifierEvaluatedData> Modifiers;
            public bool StackCountHandledManually;

            public OutputBuffer(int capacity)
            {
                Modifiers = new List<GameplayModifierEvaluatedData>(capacity);
            }
        }
    }
}
