namespace Core.AbilitySystem.Effect
{
    /// <summary>
    /// GE 실행 시 커스텀 계산 로직을 수행하는 추상 클래스 — 단순 Modifier로 표현하기 어려운 복합 계산(예: Source Damage - Target Armor)용.
    /// Execute() 안에서 output.AddOutputModifier()로 결과를 내면 ASC가 BaseValue에 즉시 적용한다. 입력(parameters)과 출력(output)은 분리해 받는다.
    /// 하위 클래스에 <see cref="Core.Common.SubclassMenuAttribute"/>를 붙이면 선택 팝업에서 놓일 위치(트리 경로)를 정할 수 있다.
    /// </summary>
    /// <remarks>UE: UGameplayEffectExecutionCalculation</remarks>
    public abstract class GameplayEffectExecution : GameplayEffectCalculation
    {
        // TODO Transient(임시 변수) 집계기 — GE 에셋이 Calculation Modifier로 값을 넣고 Execute가 읽는 태그 이름 변수.
        //  선언: 캡처처럼 생성자에서 쓸 수 있는 태그를 등록한다(예: { Execution.SpeedBoost.Bonus }).
        //  편집기는 이 태그를 Backing Data 선택지에 같이 띄우고, Execute는 parameters.AttemptCalculateTransientAggregatorMagnitude(태그, …)로 읽는다.
        //  그 태그에 건 modifier가 없으면 false라 기본값은 Execute가 정한다.

        /// <remarks>UE: UGameplayEffectExecutionCalculation::Execute</remarks>
        public abstract void Execute(GameplayEffectExecutionParameters parameters, GameplayEffectExecutionOutput output);
    }
}
