using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace AsrsDemo.App.Services;

public sealed class WpfUiThemeService : IThemeService
{
    public bool IsDark => ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;

    public void Toggle() =>
        ApplicationThemeManager.Apply(
            IsDark ? ApplicationTheme.Light : ApplicationTheme.Dark,
            WindowBackdropType.None);
}
