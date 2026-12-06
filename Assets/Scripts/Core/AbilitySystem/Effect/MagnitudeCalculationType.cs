namespace Core.AbilitySystem.Effect
{
    /// <remarks>UE: EGameplayEffectMagnitudeCalculation</remarks>
    public enum MagnitudeCalculationType
    {
        ScalableFloat,            // 고정 float 값 or Level 별 float Table
        AttributeBased,           // 어트리뷰트 값 기반: (AttrValue + PreAdd) * Coefficient + PostAdd
        CustomCalculationClass,   // 계산 클래스(GameplayModMagnitudeCalculation) 값 기반: (CalcValue + PreAdd) * Coefficient + PostAdd
        SetByCaller,              // Spec을 만드는 쪽이 태그를 키로 넣은 값
    }
}
