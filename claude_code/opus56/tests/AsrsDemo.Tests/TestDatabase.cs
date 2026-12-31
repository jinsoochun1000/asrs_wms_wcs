using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Infrastructure.Seeding;
using AsrsDemo.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Serilog;

namespace AsrsDemo.Tests;

/// <summary>실제 마이그레이션으로 만든 임시 폴더의 SQLite DB.</summary>
public sealed class TestDatabase : IDisposable
{
    /// <summary>서비스 구성은 전역 Log.Logger를 바꾸므로, BuildServices를 쓰는 테스트는 이 컬렉션에서 차례로 실행한다.</summary>
    public const string SequentialCollection = "GlobalLogger";

    private static readonly Lazy<Task<byte[]>> SeededTemplate = new(CreateTemplateAsync);

    private readonly List<Serilog.ILogger> _loggers = [];
    private PooledDbContextFactory<AsrsDbContext>? _factory;

    public TestDatabase() => Paths = new AppPaths(Path.Combine(Path.GetTempPath(), $"asrs-test-{Guid.NewGuid():N}"));

    public AppPaths Paths { get; }

    /// <summary>프로그램과 같은 방식으로 서비스를 구성한다. 이 과정에서 DB가 만들어진다.</summary>
    public ServiceProvider BuildServices(Dictionary<string, string?>? settings = null)
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>(settings ?? [])
        {
            ["Storage:DataDirectory"] = Paths.DataDirectory,
        });
        var services = new ServiceCollection().AddLogging().AddAsrsInfrastructure(configuration);
        _loggers.Add(Log.Logger);
        return services.BuildServiceProvider();
    }

    /// <summary>전역 로거를 건드리지 않고 기본 데모 데이터를 넣는다. 한 번 만든 DB 파일을 복사해 쓰므로 테스트끼리는 섞이지 않는다.</summary>
    public static async Task<TestDatabase> CreateSeededAsync()
    {
        var template = await SeededTemplate.Value;
        var database = new TestDatabase();
        Directory.CreateDirectory(Path.GetDirectoryName(database.Paths.DatabaseFile)!);
        await File.WriteAllBytesAsync(database.Paths.DatabaseFile, template, TestContext.Current.CancellationToken);
        return database;
    }

    private static async Task<byte[]> CreateTemplateAsync()
    {
        using var database = new TestDatabase();
        AsrsDatabase.Migrate(database.Paths);
        var seeder = new DatabaseSeeder(
            database.ContextFactory, Options.Create(new WarehouseLayout()), Options.Create(new CraneSpec()),
            Options.Create(new DemoDataOptions()), NullLogger<DatabaseSeeder>.Instance);
        await seeder.SeedIfEmptyAsync(CancellationToken.None);

        // WAL에 남은 내용까지 파일 하나에 모은 뒤 읽는다.
        await using var connection = new SqliteConnection($"Data Source={database.Paths.DatabaseFile};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        var copy = Path.Combine(database.Paths.DataDirectory, "template.db");
        command.CommandText = "VACUUM INTO $path";
        command.Parameters.AddWithValue("$path", copy);
        await command.ExecuteNonQueryAsync();
        return await File.ReadAllBytesAsync(copy);
    }

    public async Task SeedAsync(Dictionary<string, string?>? settings = null)
    {
        await using var services = BuildServices(settings);
        await services.GetRequiredService<DatabaseSeeder>().SeedIfEmptyAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>프로그램과 같이 컨텍스트를 재사용하는 팩터리.</summary>
    public IDbContextFactory<AsrsDbContext> ContextFactory => _factory ??= CreateFactory();

    public AsrsDbContext Open() => AsrsDatabase.CreateContext(Paths);

    public void Dispose()
    {
        foreach (var logger in _loggers.OfType<IDisposable>())
        {
            logger.Dispose();
        }

        using (var db = Open())
        {
            SqliteConnection.ClearPool((SqliteConnection)db.Database.GetDbConnection());
        }

        if (Directory.Exists(Paths.DataDirectory))
        {
            Directory.Delete(Paths.DataDirectory, recursive: true);
        }
    }

    private PooledDbContextFactory<AsrsDbContext> CreateFactory()
    {
        var builder = new DbContextOptionsBuilder<AsrsDbContext>();
        AsrsDatabase.Configure(builder, Paths);
        builder.AddInterceptors(new SkipDiskSync());
        return new PooledDbContextFactory<AsrsDbContext>(builder.Options);
    }

    /// <summary>곧 지울 DB이므로 커밋마다 디스크에 기록되기를 기다리지 않는다. 정전 때의 보존만 달라지고 트랜잭션 동작은 같다.</summary>
    private sealed class SkipDiskSync : DbConnectionInterceptor
    {
        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA synchronous = OFF";
            command.ExecuteNonQuery();
        }

        public override Task ConnectionOpenedAsync(
            DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            ConnectionOpened(connection, eventData);
            return Task.CompletedTask;
        }
    }
}
