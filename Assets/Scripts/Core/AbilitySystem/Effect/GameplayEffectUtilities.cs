using UnityEngine;

namespace Core.AbilitySystem.Effect
{
    /// <remarks>UE: GameplayEffectUtilities</remarks>
    public static class GameplayEffectUtilities
    {
        /// <summary>연산이 효과 없음으로 보는 magnitude. Additive 곱·나눗셈은 1, 나머지는 0.</summary>
        /// <remarks>UE: GameplayEffectUtilities::GetModifierBiasByModifierOp</remarks>
        public static float GetModifierBiasByModifierOp(GameplayModifierOperation modOp)
        {
            return modOp == GameplayModifierOperation.MultiplyAdditive || modOp == GameplayModifierOperation.DivideAdditive ? 1f : 0f;
        }

        /// <summary>
        /// 한 스택의 magnitude를 스택 수만큼 쌓은 값. Override는 스택 수와 상관없이 그대로이고,
        /// 나머지는 bias를 뺀 몫을 MultiplyCompound면 스택 수만큼 거듭제곱, 그 밖은 스택 수만큼 곱한 뒤 bias를 되돌린다.
        /// </summary>
        /// <remarks>UE: GameplayEffectUtilities::ComputeStackedModifierMagnitude</remarks>
        public static float ComputeStackedModifierMagnitude(float baseComputedMagnitude, int stackCount, GameplayModifierOperation modOp)
        {
            if (modOp == GameplayModifierOperation.Override)
            {
                return baseComputedMagnitude;
            }

            stackCount = Mathf.Max(stackCount, 0);
            float operationBias = GetModifierBiasByModifierOp(modOp);
            float stackMagnitude = baseComputedMagnitude - operationBias;
            stackMagnitude = modOp == GameplayModifierOperation.MultiplyCompound ? Mathf.Pow(stackMagnitude, stackCount) : stackMagnitude * stackCount;

            return stackMagnitude + operationBias;
        }
    }
}
