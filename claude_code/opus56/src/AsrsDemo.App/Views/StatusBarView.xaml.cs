using System.Windows.Controls;
using System.Windows.Threading;
using AsrsDemo.App.ViewModels;

namespace AsrsDemo.App.Views;

public partial class StatusBarView : UserControl
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan AlarmRefreshInterval = TimeSpan.FromSeconds(1);

    public StatusBarView()
    {
        InitializeComponent();
        var timer = new DispatcherTimer { Interval = RefreshInterval };
        timer.Tick += (_, _) => (DataContext as StatusBarViewModel)?.Refresh();
        var alarmTimer = new DispatcherTimer { Interval = AlarmRefreshInterval };
        // 실패는 ViewModel이 표시하므로 기다리지 않는다.
        alarmTimer.Tick += (_, _) => _ = (DataContext as StatusBarViewModel)?.RefreshAlarmsAsync();
        Loaded += (_, _) =>
        {
            timer.Start();
            alarmTimer.Start();
        };
        Unloaded += (_, _) =>
        {
            timer.Stop();
            alarmTimer.Stop();
        };
    }
}
