using System;
using Core.AbilitySystem.Tag;
using UnityEngine;

namespace Core.AbilitySystem.Effect
{
    /// <summary>SetByCaller magnitude 정의 — Spec을 만드는 쪽이 <see cref="DataTag"/>를 키로 넣은 값을 magnitude로 쓴다.</summary>
    /// <remarks>UE: FSetByCallerFloat</remarks>
    [Serializable]
    public struct SetByCallerMagnitude
    {
        [SerializeField] [GameplayTagCategories("SetByCaller")] private GameplayTag _dataTag;

        /// <summary>호출측이 <see cref="GameplayEffectSpec.SetSetByCallerMagnitude"/>로 값을 넣을 때 쓰는 키.</summary>
        public GameplayTag DataTag => _dataTag;
    }
}
