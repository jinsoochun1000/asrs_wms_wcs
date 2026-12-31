namespace AsrsDemo.Domain.Tasks;

public enum WorkTaskType
{
    Inbound,
    Outbound,
    Relocation,
}

public enum WorkTaskStatus
{
    Created,
    Sent,
    Queued,
    Executing,
    Completed,
    Error,
    Cancelled,
}
