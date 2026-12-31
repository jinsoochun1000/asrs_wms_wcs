using System.Windows.Controls;
using AsrsDemo.App.Controls;

namespace AsrsDemo.App.Views;

public partial class DemoControlView : UserControl
{
    public DemoControlView()
    {
        InitializeComponent();
        AutoRefresh.Attach(this);
    }
}
