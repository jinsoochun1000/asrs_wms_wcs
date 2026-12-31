using System.Windows.Controls;
using AsrsDemo.App.Controls;

namespace AsrsDemo.App.Views;

public partial class InterfaceMonitorView : UserControl
{
    public InterfaceMonitorView()
    {
        InitializeComponent();
        AutoRefresh.Attach(this);
    }
}
