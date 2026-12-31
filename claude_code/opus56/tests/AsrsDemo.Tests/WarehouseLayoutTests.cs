using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Tests;

public class WarehouseLayoutTests
{
    [Fact]
    public void Default_layout_is_valid_and_has_600_cells()
    {
        var layout = new WarehouseLayout();

        Assert.Empty(layout.Validate());
        Assert.Equal(600, layout.TotalCells);
    }

    [Fact]
    public void Two_sided_layout_has_1200_cells() =>
        Assert.Equal(1200, new WarehouseLayout { Sides = 2 }.TotalCells);

    public static TheoryData<WarehouseLayout> InvalidLayouts =>
    [
        new WarehouseLayout { Aisles = 0 },
        new WarehouseLayout { Sides = 3 },
        new WarehouseLayout { Bays = 100 },
        new WarehouseLayout { Levels = 0 },
        new WarehouseLayout { Depths = 2 },
        new WarehouseLayout { BayPitchMeters = 0 },
        new WarehouseLayout { LevelPitchMeters = double.NaN },
        new WarehouseLayout { StationBufferCapacity = 0 },
    ];

    [Theory]
    [MemberData(nameof(InvalidLayouts), DisableDiscoveryEnumeration = true)]
    public void Invalid_layout_reports_one_error(WarehouseLayout layout) =>
        Assert.Single(layout.Validate());
}
