using System.Windows.Controls;
using AsrsDemo.App.Controls;

namespace AsrsDemo.App.Views;

public partial class ManualControlView : UserControl
{
    public ManualControlView()
    {
        InitializeComponent();
        AutoRefresh.Attach(this);
        StatusRefresh.Attach(this);
    }
}
