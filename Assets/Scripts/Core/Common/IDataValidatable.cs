namespace Core.Common
{
    /// <summary>자기 설정을 스스로 검사하는 데이터. 문제를 <see cref="DataValidationContext"/>에 넣고 결과를 돌려준다 — 안에 든 데이터는 각자의 IsDataValid로 넘긴다. 구현은 에디터 전용(<c>#if UNITY_EDITOR</c>)으로 둔다.</summary>
    /// <remarks>UE: UObject::IsDataValid (+ FScalableFloat 등 값 타입의 IsDataValid)</remarks>
    public interface IDataValidatable
    {
        /// <param name="pathName">메시지에 붙일 이 데이터의 위치. 에셋이면 에셋 이름.</param>
        DataValidationResult IsDataValid(DataValidationContext context, string pathName);
    }
}
