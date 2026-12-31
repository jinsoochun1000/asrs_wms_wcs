using SmartWmsWcs.Domain.Entities;
using SmartWmsWcs.Domain.Enums;
using SmartWmsWcs.Domain.Interfaces;

namespace SmartWmsWcs.Infrastructure.Persistence;

public class SqliteLogWriter : ILogWriter
{
    private readonly IWmsRepository _repository;
    private readonly string _logDirectory;
    private readonly object _fileLock = new();

    public SqliteLogWriter(IWmsRepository repository, string? logDirectory = null)
    {
        _repository = repository;
        _logDirectory = logDirectory ?? Path.Combine(AppContext.BaseDirectory, "logs");
        Directory.CreateDirectory(_logDirectory);
    }

    public event Action<EventLog>? LogAppended;

    public void Write(EventLogLevel level, string source, string message, int? aisle = null)
    {
        var log = new EventLog
        {
            Timestamp = DateTime.Now,
            Level = level,
            Aisle = aisle,
            Source = source,
            Message = message
        };

        LogAppended?.Invoke(log);

        // 파일 기록
        try
        {
            string filePath = Path.Combine(_logDirectory, $"wms_wcs_{log.Timestamp:yyyyMMdd}.log");
            string aisleTag = aisle.HasValue ? $"A{aisle:00}" : "ALL";
            string line = $"{log.Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{level,-7}] [{aisleTag}] [{source}] {message}{Environment.NewLine}";
            lock (_fileLock)
            {
                File.AppendAllText(filePath, line);
            }
        }
        catch
        {
            // 로그 파일 쓰기 실패가 시뮬레이션을 중단시키지 않도록 방어
        }

        // DB 비동기 기록 (fire-and-forget safe)
        _ = Task.Run(async () =>
        {
            try
            {
                await _repository.AddEventLogAsync(log);
            }
            catch
            {
                // 무시
            }
        });
    }

    public Task<List<EventLog>> GetRecentAsync(int count = 200)
        => _repository.GetEventLogsAsync(count);
}
