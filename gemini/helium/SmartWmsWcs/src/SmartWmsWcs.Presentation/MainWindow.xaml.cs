using System.Windows;
using SmartWmsWcs.Application.Models;
using SmartWmsWcs.Presentation.ViewModels;

namespace SmartWmsWcs.Presentation;

public partial class MainWindow : Window
{
    private MainViewModel? _vm;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;

        RackAisle1.CellClicked += OnCellClicked;
        RackAisle2.CellClicked += OnCellClicked;
        RackAisle3.CellClicked += OnCellClicked;
        RackSingle.CellClicked += OnCellClicked;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
            _vm.SnapshotUpdated -= OnSnapshotUpdated;

        _vm = DataContext as MainViewModel;
        if (_vm is not null)
            _vm.SnapshotUpdated += OnSnapshotUpdated;
    }

    private void OnCellClicked(CellRenderInfo cell)
    {
        _vm?.SelectCell(cell);
        RackAisle1.SelectedLocationId = cell.LocationId;
        RackAisle2.SelectedLocationId = cell.LocationId;
        RackAisle3.SelectedLocationId = cell.LocationId;
        RackSingle.SelectedLocationId = cell.LocationId;
    }

    private void OnSnapshotUpdated(SimulationSnapshot snap)
    {
        if (_vm is null) return;

        var byAisle = snap.Cells.GroupBy(c => c.Aisle).ToDictionary(g => g.Key, g => (IReadOnlyList<CellRenderInfo>)g.ToList());
        var craneByAisle = snap.Cranes.ToDictionary(c => c.Aisle);

        RackAisle1.UpdateData(byAisle.GetValueOrDefault(1, []), craneByAisle.GetValueOrDefault(1));
        RackAisle2.UpdateData(byAisle.GetValueOrDefault(2, []), craneByAisle.GetValueOrDefault(2));
        RackAisle3.UpdateData(byAisle.GetValueOrDefault(3, []), craneByAisle.GetValueOrDefault(3));

        int focused = _vm.FocusedAisle;
        RackSingle.Aisle = focused;
        RackSingle.UpdateData(byAisle.GetValueOrDefault(focused, []), craneByAisle.GetValueOrDefault(focused));

        StatsChart.UpdateStats(snap.Comparison);
    }
}
