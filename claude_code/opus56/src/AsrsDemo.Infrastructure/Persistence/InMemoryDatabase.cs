using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace AsrsDemo.Infrastructure.Persistence;

/// <summary>파일을 만들지 않는 임시 DB. 운영 DB와 스키마가 같고, 해제하면 내용이 사라진다.</summary>
public sealed class InMemoryDatabase : IDisposable
{
    // 열린 연결이 하나도 없으면 메모리의 내용이 지워지므로 해제할 때까지 하나를 열어 둔다.
    private readonly SqliteConnection _keepAlive;

    public InMemoryDatabase()
    {
        // 공유 캐시와 달리 memdb는 파일 DB처럼 잠금을 기다려 주므로 운영 코드를 그대로 쓸 수 있다.
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"file:/asrs-{Guid.NewGuid():N}?vfs=memdb", ForeignKeys = true,
        }.ConnectionString;
        _keepAlive = new SqliteConnection(connectionString);
        _keepAlive.Open();
        ContextFactory = new PooledDbContextFactory<AsrsDbContext>(
            new DbContextOptionsBuilder<AsrsDbContext>().UseSqlite(connectionString).Options);
        using var db = ContextFactory.CreateDbContext();
        db.Database.EnsureCreated();
    }

    public IDbContextFactory<AsrsDbContext> ContextFactory { get; }

    public void Dispose()
    {
        SqliteConnection.ClearPool(_keepAlive);
        _keepAlive.Dispose();
    }
}
