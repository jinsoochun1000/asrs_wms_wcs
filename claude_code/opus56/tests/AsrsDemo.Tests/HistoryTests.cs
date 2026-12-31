using AsrsDemo.App.ViewModels;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Wms.History;
using Microsoft.Extensions.Logging.Abstractions;
using Wpf.Ui.Controls;

namespace AsrsDemo.Tests;

public sealed class HistoryTests : IAsyncLifetime
{
    private TestDatabase _database = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await TestDatabase.CreateSeededAsync();
        await using var db = _database.Open();
        var pallet = db.Pallets.First(p => p.ItemCode == "ITM-A01");
        var start = FixedClock.AtDemoStart.UtcNow;
        db.Add(new StockTransaction(StockTransactionType.Outbound, pallet.Lpn, pallet.ItemCode, 1, "01-L-01-01-1", "01-OUT", "T-1", start.AddHours(1)));
        // 한국 시간으로 전날 23:59와 당일 00:00
        db.Add(new StockTransaction(StockTransactionType.Inbound, pallet.Lpn, pallet.ItemCode, 1, "01-IN", "01-L-01-01-1", "T-0", start.AddHours(-9).AddMinutes(-1)));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Default_period_shows_recent_history_newest_first()
    {
        var vm = Create();
        await vm.ActivateAsync();

        Assert.Equal((362, "T-1", "T-0"), (vm.Rows.Count, vm.Rows[0].TaskNo, vm.Rows[^1].TaskNo));
        Assert.StartsWith("362건 · 입고 1 · 출고 1", vm.Summary);
    }

    [Fact]
    public async Task Period_type_and_item_narrow_the_result()
    {
        var vm = Create();
        await vm.ActivateAsync();
        var today = FixedClock.AtDemoStart.UtcNow.ToLocalTime().Date;
        (vm.FromDate, vm.ToDate) = (today, today);
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.DoesNotContain(vm.Rows, r => r.TaskNo == "T-0");

        vm.SelectedType = HistoryViewModel.TypeOptions.Single(o => o.Type == StockTransactionType.Outbound);
        vm.ItemText = "itm-a01";
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.Equal("T-1", Assert.Single(vm.Rows).TaskNo);
        vm.ItemText = "ITM-C01";
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public async Task Reversed_period_is_rejected()
    {
        var vm = Create();
        await vm.ActivateAsync();
        vm.FromDate = vm.ToDate!.Value.AddDays(1);

        await vm.SearchCommand.ExecuteAsync(null);

        Assert.Equal(InfoBarSeverity.Warning, vm.NoticeSeverity);
        Assert.Equal(362, vm.Rows.Count);
    }

    private HistoryViewModel Create() =>
        new(new HistoryService(_database.ContextFactory), FixedClock.AtDemoStart, NullLogger<HistoryViewModel>.Instance);
}
