using System.Windows.Controls;
using AsrsDemo.App.Controls;

namespace AsrsDemo.App.Views;

public partial class TaskQueueView : UserControl
{
    public TaskQueueView()
    {
        InitializeComponent();
        AutoRefresh.Attach(this);
    }
}
