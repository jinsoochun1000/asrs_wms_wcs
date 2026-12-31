using System.Globalization;
using AsrsDemo.Infrastructure.Storage;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace AsrsDemo.Infrastructure.Logging;

public static class AsrsLogger
{
    private const string OutputTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext} {Message:lj}{NewLine}{Exception}";

    /// <summary>일 단위로 파일을 나누는 로거를 만든다. 파일명: asrs-yyyyMMdd.log</summary>
    public static Logger Create(AppPaths paths, LoggingOptions options) =>
        new LoggerConfiguration()
            .MinimumLevel.Is(options.MinimumLevel)
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.File(
                Path.Combine(paths.LogDirectory, "asrs-.log"),
                outputTemplate: OutputTemplate,
                formatProvider: CultureInfo.InvariantCulture,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: options.RetainedDays)
            .CreateLogger();
}
