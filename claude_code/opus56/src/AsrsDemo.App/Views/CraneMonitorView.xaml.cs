using System.Windows.Controls;
using AsrsDemo.App.Controls;

namespace AsrsDemo.App.Views;

public partial class CraneMonitorView : UserControl
{
    public CraneMonitorView()
    {
        InitializeComponent();
        AutoRefresh.Attach(this);
        StatusRefresh.Attach(this);
    }
}
