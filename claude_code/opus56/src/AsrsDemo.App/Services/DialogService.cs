using System.Windows;
using Microsoft.Win32;

namespace AsrsDemo.App.Services;

public sealed class DialogService : IDialogService
{
    public bool Confirm(string message) =>
        MessageBox.Show(message, "확인", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public string? ShowSaveCsv(string defaultFileName)
    {
        var dialog = new SaveFileDialog { FileName = defaultFileName, DefaultExt = ".csv", Filter = "CSV 파일 (*.csv)|*.csv" };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
