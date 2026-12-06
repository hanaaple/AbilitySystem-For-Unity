using System;
using System.Collections.Generic;

namespace Core.AbilitySystem.Effect
{
    /// <summary>
    /// GE 계산 클래스(<see cref="GameplayEffectExecution"/>·<see cref="GameplayModMagnitudeCalculation"/>)의 공통 베이스. 캡처할 어트리뷰트는 서브클래스 생성자에서 <see cref="RelevantAttributesToCapture"/>에 넣는다.
    /// 인스턴스는 타입당 하나(<see cref="GetDefaultObject{T}"/>)를 모든 GE·Spec이 같이 쓴다 — 서브클래스 필드에 적용 건마다 달라지는 값을 두지 않는다(그런 값은 Spec에 있다).
    /// </summary>
    /// <remarks>UE: UGameplayEffectCalculation</remarks>
    public abstract class GameplayEffectCalculation
    {
        private static readonly Dictionary<Type, GameplayEffectCalculation> DefaultObjects = new();

        /// <remarks>UE: UGameplayEffectCalculation::RelevantAttributesToCapture</remarks>
        protected List<GameplayEffectAttributeCaptureDefinition> RelevantAttributesToCapture { get; } = new();

        /// <remarks>UE: UGameplayEffectCalculation::GetAttributeCaptureDefinitions</remarks>
        public virtual IReadOnlyList<GameplayEffectAttributeCaptureDefinition> GetAttributeCaptureDefinitions()
        {
            return RelevantAttributesToCapture;
        }

        /// <summary>계산 클래스의 공유 인스턴스. 처음 찾을 때 만든다. <paramref name="calculationClass"/>가 <typeparamref name="T"/>의 구체 서브클래스가 아니면 null.</summary>
        /// <remarks>UE: UClass::GetDefaultObject</remarks>
        public static T GetDefaultObject<T>(Type calculationClass) where T : GameplayEffectCalculation
        {
            if (calculationClass == null || calculationClass.IsAbstract || !typeof(T).IsAssignableFrom(calculationClass))
            {
                return null;
            }

            if (!DefaultObjects.TryGetValue(calculationClass, out GameplayEffectCalculation defaultObject))
            {
                defaultObject = (GameplayEffectCalculation)Activator.CreateInstance(calculationClass);
                DefaultObjects[calculationClass] = defaultObject;
            }

            return (T)defaultObject;
        }
    }
}
