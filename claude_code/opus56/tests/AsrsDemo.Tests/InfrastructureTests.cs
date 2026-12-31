using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AsrsDemo.Tests;

[Collection(TestDatabase.SequentialCollection)]
public sealed class InfrastructureTests : IDisposable
{
    private readonly TestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public void Logger_writes_message_to_daily_file()
    {
        var before = DateTime.Now;
        using (var logger = AsrsLogger.Create(_database.Paths, new LoggingOptions()))
        {
            logger.Information("기록 확인");
        }
        var after = DateTime.Now;

        var file = Assert.Single(Directory.GetFiles(_database.Paths.LogDirectory));
        Assert.Contains(Path.GetFileName(file), new[] { $"asrs-{before:yyyyMMdd}.log", $"asrs-{after:yyyyMMdd}.log" });
        Assert.Contains("기록 확인", File.ReadAllText(file));
    }

    [Fact]
    public void Layout_is_bound_from_configuration()
    {
        using var services = _database.BuildServices(new() { ["Warehouse:Aisles"] = "5", ["Warehouse:Sides"] = "2" });

        Assert.Equal(2000, services.GetRequiredService<IOptions<WarehouseLayout>>().Value.TotalCells);
    }

    [Fact]
    public void Invalid_layout_in_configuration_is_rejected()
    {
        using var services = _database.BuildServices(new() { ["Warehouse:Depths"] = "2" });

        Assert.Throws<OptionsValidationException>(
            () => services.GetRequiredService<IOptions<WarehouseLayout>>().Value);
    }

    [Fact]
    public async Task Layout_stored_in_database_wins_over_the_config_file()
    {
        await _database.SeedAsync(new() { ["Warehouse:Aisles"] = "2" });

        using var services = _database.BuildServices(new() { ["Warehouse:Aisles"] = "4" });

        Assert.Equal(2, services.GetRequiredService<IOptions<WarehouseLayout>>().Value.Aisles);
    }
}
