using AsrsDemo.Domain.Common;

namespace AsrsDemo.Domain.Alarms;

public enum AlarmSeverity
{
    Warning,
    Error,
    Critical,
}

public enum AlarmStatus
{
    Raised,
    Acknowledged,
    Cleared,
}

public sealed class Alarm
{
    private static readonly StateTransitions<AlarmStatus> Transitions = new(new Dictionary<AlarmStatus, AlarmStatus[]>
    {
        [AlarmStatus.Raised] = [AlarmStatus.Acknowledged],
        [AlarmStatus.Acknowledged] = [AlarmStatus.Cleared],
    });

    public Alarm(string code, int? craneNo, string? taskNo, AlarmSeverity severity, DateTime occurredAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        Code = code;
        CraneNo = craneNo;
        TaskNo = taskNo;
        Severity = severity;
        OccurredAt = occurredAt;
    }

    public long Id { get; private set; }

    /// <summary>이상 코드(8장). 예: E101</summary>
    public string Code { get; private set; }

    public int? CraneNo { get; private set; }
    public string? TaskNo { get; private set; }
    public AlarmSeverity Severity { get; private set; }
    public AlarmStatus Status { get; private set; } = AlarmStatus.Raised;
    public DateTime OccurredAt { get; private set; }
    public DateTime? AckAt { get; private set; }
    public DateTime? ClearedAt { get; private set; }
    /// <summary>자동 조치와 작업자가 입력한 조치 내용.</summary>
    public string? ActionNote { get; private set; }

    public void Acknowledge(DateTime now)
    {
        MoveTo(AlarmStatus.Acknowledged);
        AckAt = now;
    }

    /// <summary>조치 내용을 덧붙인다.</summary>
    public void RecordAction(string note)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(note);
        ActionNote = ActionNote is null ? note : $"{ActionNote} · {note}";
    }

    /// <summary>해제한다. 그 전에 조치 내용이 기록돼 있어야 한다.</summary>
    public void Clear(DateTime now)
    {
        if (ActionNote is null)
        {
            throw new InvalidOperationException($"알람 {Code}의 조치 내용이 없어 해제할 수 없습니다.");
        }

        MoveTo(AlarmStatus.Cleared);
        ClearedAt = now;
    }

    private void MoveTo(AlarmStatus next) => Status = Transitions.Move($"알람 {Code}", Status, next);
}
