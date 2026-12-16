using System;

namespace Core.AbilitySystem.Effect
{
    /// <summary>활성 GE 하나의 수명 이벤트. 적용별 상태를 필드에 둘 수 없는 쪽(GE Component)이 적용별 정리(태그 구독 해제 등)를 여기에 건다.</summary>
    /// <remarks>UE: FActiveGameplayEffectEvents</remarks>
    public sealed class ActiveGameplayEffectEvents
    {
        /// <summary>GE가 활성 목록에서 빠지고 Owner에 건 효과를 거둔 뒤 한 번.</summary>
        public event Action<ActiveGameplayEffect> OnEffectRemoved;

        /// <summary>스택이 더해지거나 빠질 때. 상한에 찬 채로 다시 걸려 수가 그대로여도 부른다. 인자는 핸들, 새 스택 수, 이전 스택 수.</summary>
        /// <remarks>UE: FActiveGameplayEffectEvents::OnStackChanged</remarks>
        public event Action<ActiveGameplayEffectHandle, int, int> OnStackChanged;

        internal void BroadcastEffectRemoved(ActiveGameplayEffect removedEffect)
        {
            OnEffectRemoved?.Invoke(removedEffect);
        }

        internal void BroadcastStackChanged(ActiveGameplayEffectHandle handle, int newStackCount, int previousStackCount)
        {
            OnStackChanged?.Invoke(handle, newStackCount, previousStackCount);
        }
    }
}
