using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;

namespace Core.AbilitySystem
{
    /// <summary>
    /// Play 중 살아 있는 모든 ASC의 활성 GE를 프레임마다 Tick한다 — GameObject 비활성·ASC 꺼짐과 상관없이.
    /// UE는 GE 지속·주기를 월드 TimerManager로 돌려 Actor·컴포넌트 상태와 무관하다(<c>GameplayEffect.cpp:5363</c>).
    /// PlayerLoop Update 단계 끝(모든 Update 뒤, LateUpdate 전)에 등록 순서대로 돈다 — UE가 TimerManager를 액터 틱 그룹 뒤에 돌리는 자리(<c>LevelTick.cpp:1816</c>).
    /// </summary>
    internal static class AbilitySystemTicker
    {
        private static readonly List<AbilitySystemComponent> Registered = new();
        private static readonly List<AbilitySystemComponent> TickBuffer = new();

        internal static void Register(AbilitySystemComponent asc)
        {
            if (!Application.isPlaying || Registered.Contains(asc))
            {
                return;
            }

            Registered.Add(asc);
        }

        internal static void Unregister(AbilitySystemComponent asc)
        {
            Registered.Remove(asc);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Install()
        {
            Registered.Clear();

            PlayerLoopSystem root = PlayerLoop.GetCurrentPlayerLoop();
            PlayerLoopSystem[] phases = root.subSystemList;
            for (int i = 0; i < phases.Length; i++)
            {
                if (phases[i].type == typeof(UnityEngine.PlayerLoop.Update))
                {
                    phases[i].subSystemList = WithTickerLast(phases[i].subSystemList);
                    break;
                }
            }

            PlayerLoop.SetPlayerLoop(root);
        }

        // 도메인 리로드 없이 Play를 다시 시작해도 하나만 남도록 이전에 넣은 것을 빼고 끝에 붙인다.
        private static PlayerLoopSystem[] WithTickerLast(PlayerLoopSystem[] systems)
        {
            var result = new List<PlayerLoopSystem>();
            foreach (PlayerLoopSystem system in systems ?? Array.Empty<PlayerLoopSystem>())
            {
                if (system.type != typeof(AbilitySystemTicker))
                {
                    result.Add(system);
                }
            }

            result.Add(new PlayerLoopSystem { type = typeof(AbilitySystemTicker), updateDelegate = Tick });
            return result.ToArray();
        }

        // Tick 콜백이 ASC를 만들거나 파괴할 수 있어 사본을 돈다. 그 사이 파괴된 ASC는 건너뛴다.
        // 한 ASC의 콜백 예외가 뒤 ASC의 Tick을 막지 않도록 ASC마다 잡아 기록한다 — ASC마다 Update가 돌던 때 Unity가 해 주던 격리.
        private static void Tick()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            TickBuffer.Clear();
            TickBuffer.AddRange(Registered);
            foreach (AbilitySystemComponent asc in TickBuffer)
            {
                if (asc == null)
                {
                    continue;
                }

                try
                {
                    asc.TickActiveGameplayEffects();
                }
                catch (Exception e)
                {
                    Debug.LogException(e, asc);
                }
            }

            TickBuffer.Clear();
        }
    }
}
