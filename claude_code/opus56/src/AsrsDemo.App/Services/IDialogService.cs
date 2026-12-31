namespace AsrsDemo.App.Services;

public interface IDialogService
{
    bool Confirm(string message);

    /// <returns>선택한 경로. 취소하면 null.</returns>
    string? ShowSaveCsv(string defaultFileName);
}
