using System.Windows;
using System.Windows.Threading;

namespace AsrsDemo.App.Controls;

/// <summary>열려 있는 동안 스스로 최신 상태를 따라가는 화면.</summary>
public interface IAutoRefresh
{
    Task RefreshAsync();
}

public static class AutoRefresh
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    /// <summary>화면이 보이는 동안만 ViewModel을 주기적으로 갱신한다.</summary>
    public static void Attach(FrameworkElement view)
    {
        var timer = new DispatcherTimer { Interval = Interval };
        // 실패는 ViewModel이 화면에 표시하므로 기다리지 않는다.
        timer.Tick += (_, _) => _ = (view.DataContext as IAutoRefresh)?.RefreshAsync();
        view.Loaded += (_, _) => timer.Start();
        view.Unloaded += (_, _) => timer.Stop();
    }
}
