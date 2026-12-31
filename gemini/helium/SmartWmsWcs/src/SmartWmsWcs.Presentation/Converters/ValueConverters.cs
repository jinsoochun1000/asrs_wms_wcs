using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using SmartWmsWcs.Domain.Enums;

namespace SmartWmsWcs.Presentation.Converters;

public class CraneStateColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not CraneState state) return Brushes.Gray;
        return state switch
        {
            CraneState.Idle => new SolidColorBrush(Color.FromRgb(16, 185, 129)),
            CraneState.MovingToPick => new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            CraneState.Picking => new SolidColorBrush(Color.FromRgb(245, 158, 11)),
            CraneState.MovingToPlace => new SolidColorBrush(Color.FromRgb(59, 130, 246)),
            CraneState.Placing => new SolidColorBrush(Color.FromRgb(168, 85, 247)),
            CraneState.MovingToHome => new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            CraneState.Fault => new SolidColorBrush(Color.FromRgb(239, 68, 68)),
            _ => Brushes.Gray
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class LogLevelColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not EventLogLevel level) return Brushes.LightGray;
        return level switch
        {
            EventLogLevel.Alarm or EventLogLevel.Error => new SolidColorBrush(Color.FromRgb(248, 113, 113)),
            EventLogLevel.Warning => new SolidColorBrush(Color.FromRgb(251, 191, 36)),
            EventLogLevel.Policy => new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            _ => new SolidColorBrush(Color.FromRgb(203, 213, 225))
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class TaskStatusColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not WcsTaskStatus status) return Brushes.LightGray;
        return status switch
        {
            WcsTaskStatus.Error => new SolidColorBrush(Color.FromRgb(248, 113, 113)),
            WcsTaskStatus.Active => new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            WcsTaskStatus.Queued => new SolidColorBrush(Color.FromRgb(251, 191, 36)),
            WcsTaskStatus.Completed => new SolidColorBrush(Color.FromRgb(52, 211, 153)),
            _ => new SolidColorBrush(Color.FromRgb(148, 163, 184))
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
