using AsrsDemo.App.Controls;
using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Stations;
using AsrsDemo.Wcs.Operations;
using AsrsDemo.Wms.Racks;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

public sealed class CraneMonitorViewModel(
    IReadOnlyList<ICraneDriver> drivers,
    IStationDriver stations,
    ICraneOperations operations,
    RackService rackService,
    ILogger<CraneMonitorViewModel> logger) : ScreenViewModel(logger), IAutoRefresh, IStatusRefresh
{
    public IReadOnlyList<CraneMonitor> Cranes { get; } = [.. drivers.Select(d => new CraneMonitor(d, stations, operations))];

    public static IReadOnlyList<RackLegendItem> Legend { get; } = RackCellStyle.GetLegend(RackColorMode.Status);

    public override Task ActivateAsync()
    {
        RefreshStatus();
        return RunAsync(ReloadAsync);
    }

    public Task RefreshAsync() => RefreshQuietlyAsync(ReloadAsync);

    public void RefreshStatus()
    {
        foreach (var crane in Cranes)
        {
            crane.Refresh();
        }
    }

    private async Task ReloadAsync()
    {
        var cells = await InBackground(() => rackService.GetCellsAsync());
        foreach (var crane in Cranes)
        {
            crane.UpdateCells(cells);
        }
    }
}
