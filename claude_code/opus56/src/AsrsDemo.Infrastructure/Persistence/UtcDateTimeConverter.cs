using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AsrsDemo.Infrastructure.Persistence;

/// <summary>시각을 UTC로만 저장하고, 읽을 때 Kind를 Utc로 되돌린다.</summary>
internal sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    value => EnsureUtc(value),
    value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
{
    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : throw new InvalidOperationException($"UTC가 아닌 시각은 저장할 수 없습니다: {value:O} ({value.Kind})");
}
