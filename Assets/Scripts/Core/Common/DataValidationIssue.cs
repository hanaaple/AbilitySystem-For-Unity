namespace Core.Common
{
    public enum DataValidationSeverity
    {
        Warning,
        Error,
    }

    /// <summary>데이터 검증에서 나온 문제 하나 — 등급과 메시지(메시지에 문제 위치를 담는다).</summary>
    /// <remarks>UE: FDataValidationContext의 Issue</remarks>
    public readonly struct DataValidationIssue
    {
        public DataValidationIssue(DataValidationSeverity severity, string message)
        {
            Severity = severity;
            Message = message;
        }

        public DataValidationSeverity Severity { get; }
        public string Message { get; }
    }
}
