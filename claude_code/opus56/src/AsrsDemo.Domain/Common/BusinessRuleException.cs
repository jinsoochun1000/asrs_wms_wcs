namespace AsrsDemo.Domain.Common;

/// <summary>업무 규칙 위반. 메시지를 작업자에게 그대로 보여준다.</summary>
public sealed class BusinessRuleException(string message) : Exception(message);
