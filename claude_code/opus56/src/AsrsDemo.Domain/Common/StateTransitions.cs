namespace AsrsDemo.Domain.Common;

public sealed class InvalidStateTransitionException(string target, object from, object to)
    : InvalidOperationException($"{target}: {from} 상태에서 {to} 상태로 바꿀 수 없습니다.");

/// <summary>허용된 상태 전이표. 표에 없는 전이는 예외로 처리한다.</summary>
public sealed class StateTransitions<TState>(IReadOnlyDictionary<TState, TState[]> allowed)
    where TState : struct, Enum
{
    public bool IsAllowed(TState from, TState to) =>
        allowed.TryGetValue(from, out var targets) && targets.Contains(to);

    /// <param name="target">예외 메시지에 표시할 대상(예: 작업 번호).</param>
    /// <returns>전이 후 상태.</returns>
    public TState Move(string target, TState from, TState to) =>
        IsAllowed(from, to) ? to : throw new InvalidStateTransitionException(target, from, to);
}
