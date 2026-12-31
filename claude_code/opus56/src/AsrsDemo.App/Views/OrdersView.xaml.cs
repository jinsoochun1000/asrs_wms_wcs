using System.Windows.Controls;
using AsrsDemo.App.Controls;

namespace AsrsDemo.App.Views;

public partial class OrdersView : UserControl
{
    public OrdersView()
    {
        InitializeComponent();
        AutoRefresh.Attach(this);
    }
}
