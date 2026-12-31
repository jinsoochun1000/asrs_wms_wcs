using System.Windows.Controls;
using AsrsDemo.App.Controls;

namespace AsrsDemo.App.Views;

public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
        AutoRefresh.Attach(this);
    }
}
