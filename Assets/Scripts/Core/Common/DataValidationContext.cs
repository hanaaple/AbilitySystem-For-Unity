using System.Collections.Generic;

namespace Core.Common
{
    /// <summary>데이터 검증 중 나온 문제를 모은다. 검사하는 쪽(IsDataValid)이 문제를 넣고, 보여 주는 쪽이 <see cref="Issues"/>를 읽는다.</summary>
    /// <remarks>UE: FDataValidationContext</remarks>
    public sealed class DataValidationContext
    {
        private readonly List<DataValidationIssue> _issues = new();

        public IReadOnlyList<DataValidationIssue> Issues => _issues;

        /// <remarks>UE: FDataValidationContext::AddError</remarks>
        public void AddError(string message)
        {
            _issues.Add(new DataValidationIssue(DataValidationSeverity.Error, message));
        }

        /// <remarks>UE: FDataValidationContext::AddWarning</remarks>
        public void AddWarning(string message)
        {
            _issues.Add(new DataValidationIssue(DataValidationSeverity.Warning, message));
        }
    }
}
