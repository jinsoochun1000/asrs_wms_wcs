using System.Windows.Controls;
using AsrsDemo.App.Controls;

namespace AsrsDemo.App.Views;

public partial class AlarmView : UserControl
{
    public AlarmView()
    {
        InitializeComponent();
        AutoRefresh.Attach(this);
    }
}
