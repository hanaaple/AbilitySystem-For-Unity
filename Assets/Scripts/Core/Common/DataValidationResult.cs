namespace Core.Common
{
    /// <summary>데이터 검증 결과. 검사한 항목이 없으면 <see cref="NotValidated"/>.</summary>
    /// <remarks>UE: EDataValidationResult</remarks>
    public enum DataValidationResult
    {
        Invalid,
        Valid,
        NotValidated,
    }

    public static class DataValidationResultExtensions
    {
        /// <summary>두 결과를 합친다 — 하나라도 Invalid면 Invalid, 아니면 하나라도 Valid면 Valid, 둘 다 검사 안 했으면 NotValidated.</summary>
        /// <remarks>UE: CombineDataValidationResults</remarks>
        public static DataValidationResult Combine(this DataValidationResult result, DataValidationResult other)
        {
            if (result == DataValidationResult.Invalid || other == DataValidationResult.Invalid)
            {
                return DataValidationResult.Invalid;
            }

            if (result == DataValidationResult.Valid || other == DataValidationResult.Valid)
            {
                return DataValidationResult.Valid;
            }

            return DataValidationResult.NotValidated;
        }
    }
}
