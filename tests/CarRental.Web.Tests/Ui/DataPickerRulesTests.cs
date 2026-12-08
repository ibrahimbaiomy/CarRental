using BlazorKit.Pickers;

namespace CarRental.Web.Tests.Ui;

/// <summary>BlazorKit's DataPicker keyboard rules: arrows move through the results and wrap.</summary>
public class DataPickerRulesTests
{
    [Theory]
    [InlineData(-1, 3, 1, 0)]
    [InlineData(-1, 3, -1, 2)]
    [InlineData(0, 3, 1, 1)]
    [InlineData(2, 3, 1, 0)]
    [InlineData(0, 3, -1, 2)]
    [InlineData(0, 0, 1, -1)]
    public void Arrows_move_and_wrap(int active, int count, int delta, int expected) =>
        Assert.Equal(expected, DataPickerRules.Move(active, count, delta));
}
