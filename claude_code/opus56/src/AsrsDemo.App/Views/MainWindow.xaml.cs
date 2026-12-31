using AsrsDemo.App.ViewModels;
using Wpf.Ui.Controls;

namespace AsrsDemo.App.Views;

public partial class MainWindow : FluentWindow
{
    public MainWindow(MainViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}
