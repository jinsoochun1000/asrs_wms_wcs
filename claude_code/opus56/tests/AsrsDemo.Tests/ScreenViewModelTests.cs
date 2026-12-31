using AsrsDemo.App.Controls;
using AsrsDemo.App.Services;
using AsrsDemo.App.ViewModels;
using AsrsDemo.Wms.Items;
using AsrsDemo.Wms.Racks;
using AsrsDemo.Wms.Stock;
using Microsoft.Extensions.Logging.Abstractions;
using Wpf.Ui.Controls;

namespace AsrsDemo.Tests;

public sealed class ScreenViewModelTests : IAsyncLifetime
{
    private readonly FakeDialogs _dialogs = new();
    private TestDatabase _database = null!;

    public async ValueTask InitializeAsync() => _database = await TestDatabase.CreateSeededAsync();

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Items_new_item_is_saved_selected_and_deleted()
    {
        var vm = CreateItems();
        await vm.ActivateAsync();
        vm.SearchText = "생수";
        vm.NewCommand.Execute(null);
        Assert.False(vm.DeleteCommand.CanExecute(null));
        (vm.Editor.ItemCode, vm.Editor.Name, vm.Editor.UnitWeight, vm.Editor.QtyPerPallet) = ("NEW-1", "시험", "2", "50");

        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal((InfoBarSeverity.Success, "NEW-1"), (vm.NoticeSeverity, vm.SelectedItem?.ItemCode));
        Assert.Equal(31, vm.Items.Count);
        Assert.False(vm.Editor.IsNew);

        _dialogs.Answer = false;
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(31, vm.Items.Count);
        _dialogs.Answer = true;
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(30, vm.Items.Count);
        Assert.True(vm.Editor.IsNew);
    }

    [Theory]
    [InlineData("abc", "10")]
    [InlineData("1", "1.5")]
    [InlineData("0", "10")]
    [InlineData("1", "")]
    public async Task Items_invalid_numbers_are_reported_and_not_saved(string weight, string qty)
    {
        var vm = CreateItems();
        await vm.ActivateAsync();
        vm.SelectedItem = vm.Items[0];
        (vm.Editor.Name, vm.Editor.UnitWeight, vm.Editor.QtyPerPallet) = ("바뀌면 안 됨", weight, qty);

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(InfoBarSeverity.Warning, vm.NoticeSeverity);
        Assert.True(vm.HasNotice);
        // 고쳐서 다시 저장할 수 있도록 입력한 내용은 남아 있어야 한다.
        Assert.Equal(weight, vm.Editor.UnitWeight);
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.DoesNotContain(vm.Items, i => i.Name == "바뀌면 안 됨");
    }

    [Fact]
    public async Task Stock_hold_needs_a_selection_and_updates_the_list()
    {
        var vm = CreateStock();
        await vm.ActivateAsync();
        await vm.HoldCommand.ExecuteAsync(Array.Empty<object>());
        Assert.Equal(InfoBarSeverity.Warning, vm.NoticeSeverity);

        await vm.HoldCommand.ExecuteAsync(vm.Rows.Take(2).ToList());

        Assert.Equal(InfoBarSeverity.Success, vm.NoticeSeverity);
        Assert.Equal(2, vm.Rows.Count(r => r.HoldFlag));
    }

    [Fact]
    public async Task Stock_exports_the_displayed_rows()
    {
        var vm = CreateStock();
        vm.LpnText = "P0000000";
        await vm.SearchCommand.ExecuteAsync(null);
        _dialogs.SavePath = Path.Combine(_database.Paths.DataDirectory, "out.csv");

        await vm.ExportCommand.ExecuteAsync(null);

        Assert.Equal(9, vm.Rows.Count);
        Assert.Equal(10, File.ReadAllLines(_dialogs.SavePath).Length);
    }

    [Fact]
    public async Task Failure_is_shown_and_the_screen_stays_usable()
    {
        var vm = CreateStock();
        await vm.ActivateAsync();
        _dialogs.SavePath = Path.Combine(_database.Paths.DataDirectory, "missing", "out.csv");

        await vm.ExportCommand.ExecuteAsync(null);

        Assert.Equal(InfoBarSeverity.Error, vm.NoticeSeverity);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Rack_map_keeps_the_selection_and_toggles_blocking()
    {
        var vm = new RackMapViewModel(
            new RackService(_database.ContextFactory, FixedClock.AtDemoStart, NullLogger<RackService>.Instance), NullLogger<RackMapViewModel>.Instance);
        await vm.ActivateAsync();
        Assert.Equal(3, vm.Racks.Count);
        Assert.False(vm.BlockCommand.CanExecute(null));

        vm.SelectedCell = vm.Racks[1].Cells[5];
        var code = vm.SelectedCell.LocationCode;
        vm.BlockReason = "점검";
        await vm.BlockCommand.ExecuteAsync(null);

        Assert.Equal((code, true), (vm.SelectedCell!.LocationCode, vm.SelectedCell.IsBlocked));
        Assert.False(vm.BlockCommand.CanExecute(null));
        await vm.UnblockCommand.ExecuteAsync(null);
        Assert.False(vm.SelectedCell!.IsBlocked);
    }

    [Fact]
    public async Task Rack_control_maps_points_back_to_the_drawn_cells()
    {
        var cells = (await new RackService(_database.ContextFactory, FixedClock.AtDemoStart, NullLogger<RackService>.Instance)
            .GetCellsAsync(TestContext.Current.CancellationToken)).Where(c => c.Aisle == 1).ToList();

        RunOnStaThread(() =>
        {
            var control = new RackGridControl { Cells = cells };

            Assert.All(cells, cell =>
            {
                var bounds = control.GetCellBounds(cell.Bay, cell.Level);
                Assert.Same(cell, control.HitTestCell(new(bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2))));
            });
            Assert.Null(control.HitTestCell(new(2, 2)));
            Assert.True(control.GetCellBounds(1, 10).Y < control.GetCellBounds(1, 1).Y);
        });
    }

    [Fact]
    public void Every_legend_explains_blocked_cells() =>
        Assert.All(Enum.GetValues<RackColorMode>(), mode =>
            Assert.Contains(RackCellStyle.GetLegend(mode), item => item.Appearance.IsBlocked));

    private static void RunOnStaThread(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => error = Record.Exception(action));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }

    private ItemsViewModel CreateItems() => new(
        new ItemService(_database.ContextFactory, NullLogger<ItemService>.Instance), _dialogs, NullLogger<ItemsViewModel>.Instance);

    private StockViewModel CreateStock() => new(
        new StockService(_database.ContextFactory, FixedClock.AtDemoStart, NullLogger<StockService>.Instance), _dialogs, NullLogger<StockViewModel>.Instance);

    private sealed class FakeDialogs : IDialogService
    {
        public bool Answer { get; set; } = true;

        public string? SavePath { get; set; }

        public bool Confirm(string message) => Answer;

        public string? ShowSaveCsv(string defaultFileName) => SavePath;
    }
}
