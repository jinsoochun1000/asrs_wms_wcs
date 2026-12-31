using AsrsDemo.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace AsrsDemo.Infrastructure.Persistence;

internal static class SystemSettingsConfigurationExtensions
{
    /// <summary>
    /// DB의 SystemSetting을 appsettings.json보다 우선하는 구성으로 추가한다.
    /// 이미 만들어진 셀과 창고 크기 설정이 서로 어긋나지 않게 하기 위함이다.
    /// </summary>
    public static IConfigurationBuilder AddSystemSettings(this IConfigurationBuilder configuration, AppPaths paths)
    {
        using var db = AsrsDatabase.CreateContext(paths);
        var settings = db.SystemSettings.AsNoTracking().ToDictionary(s => s.Key, s => (string?)s.Value);
        return configuration.AddInMemoryCollection(settings);
    }
}
