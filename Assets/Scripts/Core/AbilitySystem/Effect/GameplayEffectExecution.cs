using System;
using Core.AbilitySystem.Attribute;

namespace Core.AbilitySystem.Effect
{
    /// <summary>
    /// GE 실행 시 커스텀 계산 로직을 수행하는 추상 클래스 — 단순 Modifier로 표현하기 어려운 복합 계산(예: Source Damage - Target Armor)용.
    /// Execute() 안에서 output.AddOutputModifier()로 결과를 내면 ASC가 BaseValue에 즉시 적용한다. 입력(parameters)과 출력(output)은 분리해 받는다.
    /// 하위 클래스에 <see cref="Core.Common.SubclassMenuAttribute"/>를 붙이면 선택 팝업에서 놓일 위치(트리 경로)를 정할 수 있다.
    /// </summary>
    public abstract class GameplayEffectExecution
    {
        /// <summary>이 Execution이 캡처할 어트리뷰트 정의들 — <see cref="GameplayEffectSpec"/>이 읽어 캡처 컨테이너에 등록. 하위는 보통 static 배열을 돌려주고, 캡처가 없으면 override 안 함(기본 빈 목록).</summary>
        public virtual ReadOnlySpan<GameplayEffectAttributeCaptureDefinition> Defs()
        {
            return default;
        }

        // TODO Transient(임시 변수) 집계기 — GE 에셋이 Calculation Modifier로 값을 넣고 Execute가 읽는 태그 이름 변수.
        //  선언: Defs()처럼 virtual 함수로 쓸 수 있는 태그를 돌려준다(예: TransientAggregatorIdentifiers() → { Execution.SpeedBoost.Bonus }).
        //  편집기는 이 태그를 Backing Data 선택지에 같이 띄우고, Execute는 parameters.AttemptCalculateTransientAggregatorMagnitude(태그, …)로 읽는다.
        //  그 태그에 건 modifier가 없으면 false라 기본값은 Execute가 정한다.

        public abstract void Execute(GameplayEffectExecutionParameters parameters, GameplayEffectExecutionOutput output);
    }
}
