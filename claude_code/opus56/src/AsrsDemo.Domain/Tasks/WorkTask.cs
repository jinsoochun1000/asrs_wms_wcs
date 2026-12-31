using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Orders;

namespace AsrsDemo.Domain.Tasks;

/// <summary>파렛트 1개를 옮기는 작업.</summary>
public sealed class WorkTask
{
    private static readonly StateTransitions<WorkTaskStatus> Transitions = new(new Dictionary<WorkTaskStatus, WorkTaskStatus[]>
    {
        [WorkTaskStatus.Created] = [WorkTaskStatus.Sent, WorkTaskStatus.Cancelled],
        [WorkTaskStatus.Sent] = [WorkTaskStatus.Queued, WorkTaskStatus.Error, WorkTaskStatus.Cancelled],
        [WorkTaskStatus.Queued] = [WorkTaskStatus.Executing, WorkTaskStatus.Error, WorkTaskStatus.Cancelled],
        [WorkTaskStatus.Executing] = [WorkTaskStatus.Completed, WorkTaskStatus.Error],
        // 이상·재시작 복구(8장)에서 작업자가 고르는 재개 / 재실행 / 완료 처리 / 취소
        [WorkTaskStatus.Error] = [WorkTaskStatus.Executing, WorkTaskStatus.Queued, WorkTaskStatus.Completed, WorkTaskStatus.Cancelled],
    });

    public WorkTask(
        string taskNo,
        WorkTaskType taskType,
        string? orderNo,
        int? orderLineNo,
        string lpn,
        string fromPos,
        string toPos,
        int craneNo,
        int priority,
        DateTime createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskNo);
        ArgumentException.ThrowIfNullOrWhiteSpace(lpn);
        ArgumentException.ThrowIfNullOrWhiteSpace(fromPos);
        ArgumentException.ThrowIfNullOrWhiteSpace(toPos);
        if (orderNo is null != orderLineNo is null)
        {
            throw new ArgumentException("오더 번호와 행 번호는 함께 지정해야 합니다.", nameof(orderLineNo));
        }

        TaskNo = taskNo;
        TaskType = taskType;
        OrderNo = orderNo;
        OrderLineNo = orderLineNo;
        Lpn = lpn;
        FromPos = fromPos;
        ToPos = toPos;
        CraneNo = craneNo;
        CreatedAt = createdAt;
        ChangePriority(priority);
    }

    public string TaskNo { get; private set; }
    public WorkTaskType TaskType { get; private set; }

    /// <summary>재배치 작업이면 null.</summary>
    public string? OrderNo { get; private set; }

    public int? OrderLineNo { get; private set; }
    public string Lpn { get; private set; }
    public string FromPos { get; private set; }
    public string ToPos { get; private set; }
    public int CraneNo { get; private set; }
    public int Priority { get; private set; }
    public WorkTaskStatus Status { get; private set; } = WorkTaskStatus.Created;
    public DateTime CreatedAt { get; private set; }
    public DateTime? StartedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }

    /// <summary>복합 동작(6.3)으로 한 사이클에 묶여 실행된 상대 작업. 단독으로 실행했으면 null.</summary>
    public string? PairTaskNo { get; private set; }

    public void PairWith(string taskNo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskNo);
        PairTaskNo = taskNo;
    }

    public void MarkSent() => MoveTo(WorkTaskStatus.Sent);

    /// <summary>WCS 접수, 또는 오류 작업의 재실행.</summary>
    public void Enqueue() => MoveTo(WorkTaskStatus.Queued);

    /// <summary>실행 시작, 또는 오류 작업의 재개.</summary>
    public void Start(DateTime now)
    {
        MoveTo(WorkTaskStatus.Executing);
        StartedAt ??= now;
    }

    public void Complete(DateTime now)
    {
        MoveTo(WorkTaskStatus.Completed);
        CompletedAt = now;
    }

    /// <summary>이상이 난 작업이나 아직 시작하지 않은 작업의 재고, 셀, 크레인을 바꾼다.</summary>
    public void Reassign(string lpn, string fromPos, string toPos, int craneNo)
    {
        if (Status is not (WorkTaskStatus.Sent or WorkTaskStatus.Queued or WorkTaskStatus.Error))
        {
            throw new InvalidOperationException($"작업 {TaskNo}은(는) {Status} 상태라 재할당할 수 없습니다.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(lpn);
        ArgumentException.ThrowIfNullOrWhiteSpace(fromPos);
        ArgumentException.ThrowIfNullOrWhiteSpace(toPos);
        (Lpn, FromPos, ToPos, CraneNo) = (lpn, fromPos, toPos, craneNo);
    }

    public void Fail() => MoveTo(WorkTaskStatus.Error);

    public void Cancel() => MoveTo(WorkTaskStatus.Cancelled);

    public void ChangePriority(int priority)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(priority, WorkOrder.MinPriority);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(priority, WorkOrder.MaxPriority);
        Priority = priority;
    }

    private void MoveTo(WorkTaskStatus next) => Status = Transitions.Move($"작업 {TaskNo}", Status, next);
}
