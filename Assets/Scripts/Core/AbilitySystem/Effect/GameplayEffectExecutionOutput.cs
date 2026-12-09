using System;
using System.Collections.Generic;
using Core.AbilitySystem.Attribute;
using UnityEngine;

namespace Core.AbilitySystem.Effect
{
    /// <summary>
    /// Execution의 계산 결과를 담는 출력 컨테이너 — Execution은 여기에만 쓰고 어트리뷰트를 직접 건드리지 않는다. 값으로 넘겨도 같은 List라 추가분이 호출측에 반영된다.
    /// 반드시 <see cref="Create"/>로 만든다 — struct라 default/new()면 내부 버퍼가 null이다.
    /// </summary>
    public readonly struct GameplayEffectExecutionOutput
    {
        private const int DefaultCapacity = 4;

        private readonly List<GameplayModifierEvaluatedData> _outputModifiers;

        // TODO MarkStackCountHandledManually — Execution이 스택 수를 직접 반영했다고 표시해 출력 modifier에 스택 수를 쌓지 않게 한다(지금은 늘 쌓는다)

        public IReadOnlyList<GameplayModifierEvaluatedData> OutputModifiers => _outputModifiers ?? (IReadOnlyList<GameplayModifierEvaluatedData>)Array.Empty<GameplayModifierEvaluatedData>();

        public GameplayEffectExecutionOutput(int capacity)
        {
            _outputModifiers = new List<GameplayModifierEvaluatedData>(capacity);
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
            if (_outputModifiers == null)
            {
                Debug.LogWarning("[GEExecutionOutput] Create() 없이 만든 인스턴스라 출력이 무시됩니다.");
                return;
            }

            _outputModifiers.Add(evaluatedData);
        }
    }
}
