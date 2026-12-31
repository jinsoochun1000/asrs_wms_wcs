using SmartWmsWcs.Domain.Enums;

namespace SmartWmsWcs.Domain.Entities;

/// <summary>
/// TB_EVENT_LOG - 운영/장애/정책 변경 로그
/// </summary>
public class EventLog
{
    public long LogId { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public EventLogLevel Level { get; set; } = EventLogLevel.Info;
    public int? Aisle { get; set; }
    public string Source { get; set; } = "SYSTEM";
    public string Message { get; set; } = string.Empty;
}
