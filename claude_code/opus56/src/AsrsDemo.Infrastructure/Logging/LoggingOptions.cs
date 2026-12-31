using Serilog.Events;

namespace AsrsDemo.Infrastructure.Logging;

public sealed class LoggingOptions
{
    public LogEventLevel MinimumLevel { get; set; } = LogEventLevel.Information;

    public int RetainedDays { get; set; } = 30;
}
