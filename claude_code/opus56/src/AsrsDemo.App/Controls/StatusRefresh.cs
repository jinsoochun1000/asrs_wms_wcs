using System.Windows;
using System.Windows.Threading;

namespace AsrsDemo.App.Controls;

/// <summary>크레인 상태처럼 메모리에서 바로 읽는 값을 자주 갱신하는 화면.</summary>
public interface IStatusRefresh
{
    void RefreshStatus();
}

public static class StatusRefresh
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(200);

    /// <summary>화면이 보이는 동안만 ViewModel의 상태 표시를 갱신한다.</summary>
    public static void Attach(FrameworkElement view)
    {
        var timer = new DispatcherTimer { Interval = Interval };
        timer.Tick += (_, _) => (view.DataContext as IStatusRefresh)?.RefreshStatus();
        view.Loaded += (_, _) => timer.Start();
        view.Unloaded += (_, _) => timer.Stop();
    }
}
