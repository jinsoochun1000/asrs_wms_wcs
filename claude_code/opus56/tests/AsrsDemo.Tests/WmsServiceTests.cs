using System.Text;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Wms.Items;
using AsrsDemo.Wms.Racks;
using AsrsDemo.Wms.Stock;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AsrsDemo.Tests;

public sealed class WmsServiceTests : IAsyncLifetime
{
    private static readonly ItemInput NewItem = new("NEW-1", "시험_품목", AbcClass.B, 1.5, 100, HeightClass.Low, null, 2);
    private TestDatabase _database = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private ItemService Items => new(_database.ContextFactory, NullLogger<ItemService>.Instance);
    private StockService Stock => new(_database.ContextFactory, FixedClock.AtDemoStart, NullLogger<StockService>.Instance);
    private RackService Racks => new(_database.ContextFactory, FixedClock.AtDemoStart, NullLogger<RackService>.Instance);

    public async ValueTask InitializeAsync() => _database = await TestDatabase.CreateSeededAsync();

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Item_can_be_created_updated_and_deleted()
    {
        await Items.CreateAsync(NewItem, Ct);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Items.CreateAsync(NewItem, Ct));
        await Items.UpdateAsync(NewItem with { Name = "바뀐 품명", ShelfLifeDays = 30 }, Ct);

        var row = Assert.Single(await Items.SearchAsync("new-1", Ct));
        Assert.Equal(("바뀐 품명", 30, 0, true), (row.Name, row.ShelfLifeDays, row.StockPallets, row.IsBelowSafetyStock));

        await Items.DeleteAsync("NEW-1", Ct);
        Assert.Empty(await Items.SearchAsync("NEW-1", Ct));
    }

    [Fact]
    public async Task Item_with_stock_cannot_be_deleted()
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() => Items.DeleteAsync("ITM-A01", Ct));
        Assert.Equal(30, (await Items.SearchAsync(null, Ct)).Count);
    }

    [Fact]
    public async Task Search_treats_wildcards_as_plain_text()
    {
        await Items.CreateAsync(NewItem, Ct);

        Assert.Equal("NEW-1", Assert.Single(await Items.SearchAsync("_", Ct)).ItemCode);
        Assert.Empty(await Items.SearchAsync("%", Ct));
    }

    [Fact]
    public async Task Stock_search_combines_every_condition()
    {
        var all = await Stock.SearchAsync(new(), Ct);
        Assert.Equal(360, all.Count);
        Assert.Equal(all.Select(r => r.InboundAt).Order(), all.Select(r => r.InboundAt));
        Assert.Equal((await Items.SearchAsync(null, Ct)).Sum(i => i.StockPallets), all.Count);

        var target = all[100];
        Assert.Equal(target, Assert.Single(await Stock.SearchAsync(
            new(target.ItemName, target.LotNo.ToLowerInvariant(), target.Lpn, target.LocationCode), Ct)));
        Assert.Empty(await Stock.SearchAsync(new(Item: "없는 품목", Lpn: target.Lpn), Ct));
        Assert.All(await Stock.SearchAsync(new(LocationCode: "02-L"), Ct), r => Assert.StartsWith("02-L", r.LocationCode));
    }

    [Fact]
    public async Task Hold_can_be_set_and_released()
    {
        string[] lpns = ["P00000001", "P00000002"];

        await Stock.SetHoldAsync(lpns, true, Ct);
        Assert.Equal(lpns, (await Stock.SearchAsync(new(HoldOnly: true), Ct)).Select(r => r.Lpn).Order());

        await Stock.SetHoldAsync(lpns, false, Ct);
        Assert.Empty(await Stock.SearchAsync(new(HoldOnly: true), Ct));
    }

    [Fact]
    public async Task Hold_on_reserved_stock_is_rejected_and_changes_nothing()
    {
        await using (var db = _database.Open())
        {
            var pallet = await db.Pallets.SingleAsync(p => p.Lpn == "P00000002", Ct);
            (await db.Locations.SingleAsync(l => l.LocationCode == pallet.LocationCode, Ct)).ReserveOutbound();
            await db.SaveChangesAsync(Ct);
        }

        await Assert.ThrowsAsync<BusinessRuleException>(() => Stock.SetHoldAsync(["P00000001", "P00000002"], true, Ct));

        Assert.Empty(await Stock.SearchAsync(new(HoldOnly: true), Ct));
    }

    [Fact]
    public async Task Csv_has_bom_header_and_escaped_values()
    {
        var row = (await Stock.SearchAsync(new(Lpn: "P00000001"), Ct)).Single() with { ItemName = "콤마, \"따옴표\"" };
        var path = Path.Combine(_database.Paths.DataDirectory, "stock.csv");

        await StockCsvWriter.WriteAsync(path, [row], Ct);

        Assert.Equal(Encoding.UTF8.GetPreamble(), (await File.ReadAllBytesAsync(path, Ct))[..3]);
        var lines = await File.ReadAllLinesAsync(path, Ct);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("LPN,품목코드,품명", lines[0]);
        Assert.Contains("\"콤마, \"\"따옴표\"\"\"", lines[1]);
    }

    [Fact]
    public async Task Rack_map_shows_every_cell_with_its_pallet()
    {
        var cells = await Racks.GetCellsAsync(Ct);

        Assert.Equal(600, cells.Count);
        Assert.All(cells, c => Assert.Equal(c.Status == LocationStatus.Occupied, c.Pallet is not null));
        // 경과일은 PC 시각이 아니라 시뮬레이션 시각 기준이라 항상 90일 안쪽이다.
        Assert.All(cells.Where(c => c.Pallet is not null), c => Assert.InRange(c.Pallet!.AgeDays, 0, 90));
    }

    [Fact]
    public async Task Cell_can_be_blocked_with_a_reason_and_unblocked()
    {
        const string code = "01-L-01-01-1";
        await Assert.ThrowsAsync<BusinessRuleException>(() => Racks.BlockAsync(code, " ", Ct));

        await Racks.BlockAsync(code, "선반 파손", Ct);
        var blocked = (await Racks.GetCellsAsync(Ct)).Single(c => c.LocationCode == code);
        Assert.Equal((true, "선반 파손"), (blocked.IsBlocked, blocked.BlockReason));

        await Racks.UnblockAsync(code, Ct);
        Assert.DoesNotContain(await Racks.GetCellsAsync(Ct), c => c.IsBlocked);
    }
}
