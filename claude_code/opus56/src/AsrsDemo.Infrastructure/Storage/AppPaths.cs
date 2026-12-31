namespace AsrsDemo.Infrastructure.Storage;

/// <summary>실행 중 생성되는 파일(로그, DB)의 위치.</summary>
public sealed class AppPaths
{
    public AppPaths(string? configuredDirectory)
    {
        DataDirectory = string.IsNullOrWhiteSpace(configuredDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AsrsDemo")
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(configuredDirectory), AppContext.BaseDirectory);
        LogDirectory = Path.Combine(DataDirectory, "logs");
        DatabaseFile = Path.Combine(DataDirectory, "asrs.db");
    }

    public string DataDirectory { get; }

    public string LogDirectory { get; }

    public string DatabaseFile { get; }
}
