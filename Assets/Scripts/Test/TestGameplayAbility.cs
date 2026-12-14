using System;
using Core.AbilitySystem.Abilities;
using Core.AbilitySystem.Effect;
using Core.Common;
using UnityEngine;

namespace Test
{
    /// <summary>
    /// 하위 클래스 필드가 <see cref="GameplayAbilityAsset"/> 인스펙터에 그려지고 저장되는지, 부여 때 복제되는지 확인하기 위한 테스트 어빌리티.
    /// 발동하면 즉발형으로 커밋 → <c>_testEffect</c>를 Owner에 적용 → 종료한다. 커밋에 실패하면 효과 없이 취소로 끝낸다.
    /// </summary>
    [Serializable]
    [SubclassMenu("Test")]
    public sealed class TestGameplayAbility : GameplayAbility
    {
        [SerializeField] private float _testValue;
        [SerializeField] private GameplayEffectAsset _testEffect;

        public override void ActivateAbility(GameplayAbilitySpecHandle handle, GameplayAbilityGameObjectInfo gameObjectInfo)
        {
            if (!CommitAbility(handle, gameObjectInfo))
            {
                EndAbility(handle, gameObjectInfo, true);
                return;
            }

            ApplyGameplayEffectToOwner(handle, gameObjectInfo, _testEffect, GetAbilityLevel(handle, gameObjectInfo));
            EndAbility(handle, gameObjectInfo, false);
        }
    }
}
