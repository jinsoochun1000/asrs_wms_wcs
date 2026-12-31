namespace AsrsDemo.Domain.Interfacing;

public enum InterfaceMessageType
{
    // WMS → WCS
    TaskCreate,
    TaskCancel,

    /// <summary>이상이 난 작업에 다른 셀, 재고, 크레인을 배정함.</summary>
    TaskReassign,

    // WCS → WMS
    TaskAccepted,
    TaskStarted,
    PickedUp,
    TaskCompleted,
    TaskFailed,
    TaskCancelled,
    TaskCancelRejected,

    /// <summary>입고할 파렛트가 입고대에 도착함.</summary>
    PalletArrived,

    /// <summary>출고대에서 파렛트가 반출됨.</summary>
    PalletShipped,

    /// <summary>수동 조작으로 셀에서 파렛트를 꺼냄.</summary>
    ManualPickedUp,

    /// <summary>수동 조작으로 셀에 파렛트를 넣음.</summary>
    ManualStored,

    /// <summary>실은 화물을 넣을 셀을 다시 정해 달라는 요청.</summary>
    ReassignRequested,
}

public enum InterfaceMessageStatus
{
    New,
    Processed,
    Error,
}

/// <summary>인터페이스 테이블 한 행(9장).</summary>
public abstract class InterfaceMessage(
    Guid messageId, InterfaceMessageType messageType, string taskNo, string payload, DateTime createdAt)
{
    /// <summary>처음 시도가 실패한 뒤 자동으로 다시 시도하는 횟수.</summary>
    public const int MaxRetryCount = 3;

    /// <summary>처리 순서.</summary>
    public long Seq { get; private set; }

    public Guid MessageId { get; private set; } = messageId;
    public InterfaceMessageType MessageType { get; private set; } = messageType;
    public string TaskNo { get; private set; } = taskNo;

    /// <summary>JSON 본문.</summary>
    public string Payload { get; private set; } = payload;

    public InterfaceMessageStatus Status { get; private set; } = InterfaceMessageStatus.New;
    public int RetryCount { get; private set; }
    public string? ErrorMessage { get; private set; }
    public DateTime CreatedAt { get; private set; } = createdAt;
    public DateTime? ProcessedAt { get; private set; }

    public void MarkProcessed(DateTime now)
    {
        EnsureStatus(InterfaceMessageStatus.New);
        Status = InterfaceMessageStatus.Processed;
        ProcessedAt = now;
        ErrorMessage = null;
    }

    public void RecordFailure(string error)
    {
        EnsureStatus(InterfaceMessageStatus.New);
        ErrorMessage = error;
        if (RetryCount >= MaxRetryCount)
        {
            Status = InterfaceMessageStatus.Error;
        }
        else
        {
            RetryCount++;
        }
    }

    /// <summary>작업자의 수동 재처리.</summary>
    public void Requeue()
    {
        EnsureStatus(InterfaceMessageStatus.Error);
        Status = InterfaceMessageStatus.New;
        RetryCount = 0;
    }

    private void EnsureStatus(InterfaceMessageStatus expected)
    {
        if (Status != expected)
        {
            throw new InvalidOperationException($"메시지 {MessageId}은(는) {Status} 상태라 처리할 수 없습니다.");
        }
    }
}

/// <summary>IF_WMS_TO_WCS</summary>
public sealed class WmsToWcsMessage(
    Guid messageId, InterfaceMessageType messageType, string taskNo, string payload, DateTime createdAt)
    : InterfaceMessage(messageId, messageType, taskNo, payload, createdAt);

/// <summary>IF_WCS_TO_WMS</summary>
public sealed class WcsToWmsMessage(
    Guid messageId, InterfaceMessageType messageType, string taskNo, string payload, DateTime createdAt)
    : InterfaceMessage(messageId, messageType, taskNo, payload, createdAt);
