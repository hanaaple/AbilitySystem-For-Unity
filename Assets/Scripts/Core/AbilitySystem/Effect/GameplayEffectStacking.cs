namespace Core.AbilitySystem.Effect
{
    /// <summary>같은 GE가 다시 걸릴 때 기존 활성 GE에 합칠지, 무엇을 기준으로 같은 GE로 볼지.</summary>
    /// <remarks>UE: EGameplayEffectStackingType</remarks>
    public enum GameplayEffectStackingType
    {
        /// <summary>합치지 않는다 — 걸 때마다 새 활성 GE.</summary>
        None,

        /// <summary>시전자(Instigator ASC)마다 하나.</summary>
        AggregateBySource,

        /// <summary>대상마다 하나 — 누가 걸었든 합친다.</summary>
        AggregateByTarget,
    }

    /// <summary>합쳐질 때 지속 시간을 어떻게 할지.</summary>
    /// <remarks>UE: EGameplayEffectStackingDurationPolicy</remarks>
    public enum GameplayEffectStackingDurationPolicy
    {
        RefreshOnSuccessfulApplication,
        NeverRefresh,

        /// <summary>새 적용의 지속 시간에 기존 GE의 남은 시간을 더해 지금부터 다시 센다.</summary>
        ExtendDuration,
    }

    /// <summary>합쳐질 때 주기 타이머를 처음부터 다시 셀지.</summary>
    /// <remarks>UE: EGameplayEffectStackingPeriodPolicy</remarks>
    public enum GameplayEffectStackingPeriodPolicy
    {
        ResetOnSuccessfulApplication,
        NeverReset,
    }

    /// <summary>지속 시간이 끝났을 때 활성 GE를 어떻게 할지.</summary>
    /// <remarks>UE: EGameplayEffectStackingExpirationPolicy</remarks>
    public enum GameplayEffectStackingExpirationPolicy
    {
        ClearEntireStack,
        RemoveSingleStackAndRefreshDuration,
        RefreshDuration,
    }
}
