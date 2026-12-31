using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Tests;

/// <summary>7.2의 검증값.</summary>
public class TravelTimeCalculatorTests
{
    private const double Tolerance = 0.05;
    private readonly TravelTimeCalculator _calculator = new(new CraneSpec(), new WarehouseLayout());

    [Theory]
    [InlineData(20, 10, 15.31, 15.50, 15.50)]
    [InlineData(2, 1, 3.35, 0, 3.35)]
    public void Matches_the_reference_values(int bay, int level, double horizontal, double vertical, double total)
    {
        Assert.Equal(horizontal, _calculator.GetHorizontalSeconds(1, bay), Tolerance);
        Assert.Equal(vertical, _calculator.GetVerticalSeconds(1, level), Tolerance);
        Assert.Equal(total, _calculator.GetTravelSeconds(new(1, 1), new(bay, level)), Tolerance);
        Assert.Equal(total, _calculator.GetTravelSeconds(new(bay, level), new(1, 1)), Tolerance);
    }

    [Fact]
    public void Station_is_one_bay_in_front_of_the_first_bay() =>
        Assert.Equal(3.35, _calculator.GetTravelSeconds(CranePosition.Station, new(1, 1)), Tolerance);
}
