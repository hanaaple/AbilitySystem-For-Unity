using System.Collections.Generic;

namespace Core.AbilitySystem.Tag
{
    /// <summary><see cref="GameplayTagContainer"/>의 조회 전용 뷰. 받은 쪽이 태그를 고치면 안 되는 자리(UE의 <c>const FGameplayTagContainer&amp;</c>)에 쓴다.</summary>
    public interface IReadOnlyGameplayTagContainer
    {
        bool HasTag(GameplayTag tagToCheck);

        bool HasTagExact(GameplayTag tagToCheck);

        bool HasAny(IReadOnlyGameplayTagContainer containerToCheck);

        bool HasAnyExact(IReadOnlyGameplayTagContainer containerToCheck);

        bool HasAll(IReadOnlyGameplayTagContainer containerToCheck);

        bool HasAllExact(IReadOnlyGameplayTagContainer containerToCheck);

        int Num();

        bool IsValid();

        bool IsEmpty();

        GameplayTagContainer GetGameplayTagParents();

        GameplayTagContainer Filter(IReadOnlyGameplayTagContainer otherContainer);

        GameplayTagContainer FilterExact(IReadOnlyGameplayTagContainer otherContainer);

        bool MatchesQuery(GameplayTagQuery query);

        string ToStringSimple(bool quoted = false);

        IReadOnlyList<GameplayTag> GetGameplayTagArray();

        List<GameplayTag>.Enumerator GetEnumerator();

        bool IsValidIndex(int index);

        GameplayTag GetByIndex(int index);

        GameplayTag First();

        GameplayTag Last();
    }
}
