using System.Globalization;
using System.Windows.Data;
using AsrsDemo.Domain.Alarms;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Wms.Orders;

namespace AsrsDemo.App.Converters;

/// <summary>UTC 시각을 PC의 현지 시간으로 표시한다.</summary>
public sealed class UtcToLocalConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTime utc ? utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>열거형 값을 화면 표시 이름으로 바꾼다.</summary>
public sealed class DisplayNameConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            LocationStatus status => DisplayNames.Of(status),
            OrderStatus status => DisplayNames.Of(status),
            OrderRow order => DisplayNames.Of(order),
            WorkTaskStatus status => DisplayNames.Of(status),
            WorkTaskType type => DisplayNames.Of(type),
            AlarmSeverity severity => DisplayNames.Of(severity),
            AlarmStatus status => DisplayNames.Of(status),
            PutawayPolicyType type => DisplayNames.Of(type),
            RetrievalPolicyType type => DisplayNames.Of(type),
            IdlePositionType type => DisplayNames.Of(type),
            StockTransactionType type => DisplayNames.Of(type),
            InterfaceMessageStatus status => DisplayNames.Of(status),
            InterfaceDirection direction => DisplayNames.Of(direction),
            TimeSpan duration => DisplayNames.Of(duration),
            _ => null,
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class YesMarkConverter : IValueConverter
{
    /// <summary>true면 parameter의 글자를, false면 빈 칸을 표시한다.</summary>
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
