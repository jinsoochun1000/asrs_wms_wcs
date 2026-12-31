using AsrsDemo.Domain.Settings;
using AsrsDemo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace AsrsDemo.Infrastructure.Settings;

public static class SettingsStore
{
    /// <summary>DB에 저장된 섹션을 읽는다. 저장되지 않은 항목은 기본값을 쓴다.</summary>
    public static async Task<TSettings> LoadSettingsAsync<TSettings>(this AsrsDbContext db, string section, CancellationToken ct)
        where TSettings : class, new()
    {
        var prefix = section + ":";
        var values = await db.SystemSettings.AsNoTracking()
            .Where(s => s.Key.StartsWith(prefix))
            .ToDictionaryAsync(s => s.Key, s => (string?)s.Value, ct);
        var settings = new TSettings();
        new ConfigurationBuilder().AddInMemoryCollection(values).Build().GetSection(section).Bind(settings);
        return settings;
    }

    /// <summary>있으면 값을 바꾸고 없으면 추가한다. 저장은 호출한 쪽이 한다.</summary>
    public static async Task UpsertSettingsAsync(this AsrsDbContext db, IEnumerable<SystemSetting> rows, CancellationToken ct)
    {
        var existing = await db.SystemSettings.ToDictionaryAsync(s => s.Key, ct);
        foreach (var row in rows)
        {
            if (existing.TryGetValue(row.Key, out var saved))
            {
                saved.Value = row.Value;
            }
            else
            {
                db.Add(row);
            }
        }
    }
}
