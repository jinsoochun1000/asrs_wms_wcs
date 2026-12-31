using AsrsDemo.App.Services;
using AsrsDemo.App.ViewModels;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Infrastructure.Seeding;
using AsrsDemo.Wms.Kpi;
using AsrsDemo.Wms.Orders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Wpf.Ui.Controls;

namespace AsrsDemo.Tests;

/// <summary>정책 비교(13장)를 실제 구성으로 돌려 확인한다.</summary>
public sealed class PolicyComparisonTests : IAsyncLifetime
{
    private static readonly ComparisonOptions Small = new(30, 400, 0.5);
    private static readonly PolicyVariant Weighted = new("A", PutawayPolicyType.Weighted, RetrievalPolicyType.Fifo, true, false);
    private static readonly PolicyVariant Nearest = new("B", PutawayPolicyType.Nearest, RetrievalPolicyType.Nearest, true, false);

    private TestDatabase _database = null!;
    private PolicyComparison _comparison = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await TestDatabase.CreateSeededAsync();
        _comparison = Create(_database);
    }

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        return ValueTask.CompletedTask;
    }

    internal static PolicyComparison Create(TestDatabase database) => new(
        database.ContextFactory, Options.Create(new WarehouseLayout()), Options.Create(new CraneSpec()), Options.Create(new DemoDataOptions()));

    [Fact]
    public async Task Same_policy_gives_the_same_result_and_another_policy_differs()
    {
        var progress = new List<double>();
        var results = await _comparison.RunAsync(
            Small, [Weighted, Weighted with { Name = "A2" }, Nearest], new SynchronousProgress(progress), Ct);

        Assert.Equal(["A", "A2", "B"], results.Select(r => r.Variant.Name));
        Assert.Equal((results[0].Kpi, results[0].Utilization, results[0].Duration), (results[1].Kpi, results[1].Utilization, results[1].Duration));
        Assert.All(results, r =>
        {
            Assert.Equal((30, 0), (r.Kpi.Completed, r.Unallocated));
            Assert.Equal(30 / r.Duration.TotalHours, r.Kpi.PalletsPerHour, 6);
            Assert.InRange(r.Utilization, 0.3, 1);
            Assert.True(r.Kpi.Percentile95LeadTime >= r.Kpi.AverageLeadTime);
            Assert.All(r.Integrity, c => Assert.True(c.IsPassed, $"{c.Name}: {c.Detail}"));
        });
        Assert.True(results[2].Kpi.TravelDistanceMeters < results[0].Kpi.TravelDistanceMeters);
        Assert.Equal(1, progress.Max());
    }

    [Fact]
    public async Task Every_retrieval_policy_and_option_can_be_compared()
    {
        var results = await _comparison.RunAsync(
            Small,
            [
                Weighted with { Retrieval = RetrievalPolicyType.LotSpecified },
                Weighted with { Name = "B", DualCommand = false },
                Weighted with { Name = "C", Relocation = true, Retrieval = RetrievalPolicyType.Fefo },
                Weighted with { Name = "D", Retrieval = RetrievalPolicyType.Lifo, Putaway = PutawayPolicyType.AisleBalance },
            ],
            ct: Ct);

        Assert.All(results, r => Assert.Equal((30, 0), (r.Kpi.Completed, r.Unallocated)));
        Assert.Equal(0, results[1].Kpi.DualCommandRatio);
        Assert.True(results[0].Kpi.DualCommandRatio > 0);
        Assert.All(results.SelectMany(r => r.Integrity), c => Assert.True(c.IsPassed, c.Detail));
    }

    [Fact]
    public async Task Operating_database_is_not_changed_even_with_work_in_progress()
    {
        await using var plant = await SimulatedPlant.StartAsync(_database);
        await plant.Orders.RegisterAsync(OrderType.Inbound, 5, [new OrderLineInput("ITM-A01", null, 9)], Ct);
        await plant.Orders.RegisterAsync(OrderType.Outbound, 5, [new OrderLineInput("ITM-A02", null, 9)], Ct);
        await plant.RunAsync(TimeSpan.FromSeconds(45));
        var before = await DumpAsync();

        var results = await _comparison.RunAsync(Small, [Weighted, Nearest], ct: Ct);

        Assert.Equal(before, await DumpAsync());
        Assert.All(results, r => Assert.Equal(30, r.Kpi.Completed + r.Unallocated));
        Assert.All(results.SelectMany(r => r.Integrity), c => Assert.True(c.IsPassed, c.Detail));
    }

    [Fact]
    public async Task Invalid_conditions_are_rejected_and_a_run_can_be_cancelled()
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() => _comparison.RunAsync(Small, [Weighted], ct: Ct));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _comparison.RunAsync(Small with { OrderCount = 0 }, [Weighted, Nearest], ct: Ct));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _comparison.RunAsync(Small with { InboundRatio = 2 }, [Weighted, Nearest], ct: Ct));

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _comparison.RunAsync(
            Small, [Weighted, Nearest], new CallbackProgress(cancellation.Cancel), cancellation.Token));
    }

    [Fact]
    public async Task Screen_shows_a_table_and_charts_and_keeps_them_after_a_mistake()
    {
        var vm = new PolicyComparisonViewModel(_comparison, NullLogger<PolicyComparisonViewModel>.Instance);
        await vm.ActivateAsync();
        (vm.OrderCountText, vm.Variants[2].IsIncluded, vm.Variants[3].IsIncluded) = ("20", false, false);
        await vm.RunComparisonCommand.ExecuteAsync(null);

        Assert.Equal((InfoBarSeverity.Success, false), (vm.NoticeSeverity, vm.IsRunning));
        Assert.Equal(["A", "B"], vm.Rows.Select(r => r.Name));
        Assert.Contains("★", vm.Rows[0].Distance + vm.Rows[1].Distance);
        Assert.All(vm.Rows, r => Assert.Equal(("20", "✓ 통과"), (r.Processed, r.Integrity)));
        Assert.Equal(7, vm.Charts.Count);
        Assert.All(vm.Charts, c => Assert.Equal(["A", "B"], c.Bars.Select(b => b.Name)));

        vm.Variants[1].IsIncluded = false;
        await vm.RunComparisonCommand.ExecuteAsync(null);
        Assert.Contains("2~4개", vm.Notice);
        vm.OrderCountText = "많이";
        await vm.RunComparisonCommand.ExecuteAsync(null);
        Assert.Contains("오더 수", vm.Notice);
        Assert.Equal(2, vm.Rows.Count);
    }

    [Fact]
    public void Percentile_uses_the_nearest_rank()
    {
        Assert.Equal(TimeSpan.Zero, KpiCalculator.GetPercentile([]));
        Assert.Equal(TimeSpan.FromSeconds(1), KpiCalculator.GetPercentile([TimeSpan.FromSeconds(1)]));
        Assert.Equal(TimeSpan.FromSeconds(95), KpiCalculator.GetPercentile([.. Enumerable.Range(1, 100).Select(i => TimeSpan.FromSeconds(i))]));
        Assert.Equal(TimeSpan.FromSeconds(19), KpiCalculator.GetPercentile([.. Enumerable.Range(1, 20).Select(i => TimeSpan.FromSeconds(i))]));
    }

    /// <summary>모든 테이블의 모든 값.</summary>
    private async Task<List<string>> DumpAsync()
    {
        await using var db = _database.Open();
        var rows = new List<string>();
        foreach (var table in db.Model.GetEntityTypes().Select(t => t.GetTableName()!).Order())
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            await db.Database.OpenConnectionAsync(Ct);
            command.CommandText = $"SELECT * FROM \"{table}\"";
            await using var reader = await command.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
            {
                rows.Add($"{table}: {string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i => reader.GetValue(i)))}");
            }
        }

        return rows;
    }

    private sealed class SynchronousProgress(List<double> values) : IProgress<double>
    {
        public void Report(double value)
        {
            lock (values)
            {
                values.Add(value);
            }
        }
    }

    private sealed class CallbackProgress(Action callback) : IProgress<double>
    {
        public void Report(double value) => callback();
    }
}
