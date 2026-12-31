using AsrsDemo.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Infrastructure.Persistence;

public static class AsrsDatabase
{
    public static void Configure(DbContextOptionsBuilder builder, AppPaths paths) =>
        builder.UseSqlite(new SqliteConnectionStringBuilder { DataSource = paths.DatabaseFile, ForeignKeys = true }.ConnectionString);

    public static AsrsDbContext CreateContext(AppPaths paths)
    {
        var builder = new DbContextOptionsBuilder<AsrsDbContext>();
        Configure(builder, paths);
        return new AsrsDbContext(builder.Options);
    }

    /// <summary>DB 파일이 없으면 만들고 최신 스키마로 올린다. WAL 설정은 DB 파일에 저장된다.</summary>
    public static void Migrate(AppPaths paths)
    {
        Directory.CreateDirectory(paths.DataDirectory);
        using var db = CreateContext(paths);
        db.Database.Migrate();
        db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
    }
}
