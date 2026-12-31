using System.Diagnostics;
using System.Windows;

namespace AsrsDemo.App.Services;

/// <param name="args">처음 실행할 때 받은 명령줄 인수. 다시 시작할 때도 그대로 쓴다.</param>
public sealed class ApplicationRestarter(string[] args) : IApplicationRestarter
{
    private bool _isRequested;

    public void Restart()
    {
        _isRequested = true;
        Application.Current.Shutdown();
    }

    /// <summary>종료 처리가 끝난 뒤 호출한다.</summary>
    public void StartIfRequested()
    {
        if (_isRequested && Environment.ProcessPath is { } path)
        {
            using var process = Process.Start(new ProcessStartInfo(path, args) { UseShellExecute = false });
        }
    }
}
