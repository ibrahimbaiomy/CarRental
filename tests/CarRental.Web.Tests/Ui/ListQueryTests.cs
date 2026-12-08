using BlazorKit.Tables;
using CarRental.Core.Common;
using CarRental.Web.Infrastructure.Lists;

namespace CarRental.Web.Tests.Ui;

/// <summary>D69: page, size and sort in the address; header clicks.</summary>
public class ListQueryTests
{
    [Fact]
    public void Reading_falls_back_for_unknown_values()
    {
        Assert.Equal(new PageRequest(3, 25, "name", true), ListQuery.Read(3, 25, " Name ", "DESC", 10));
        Assert.Equal(new PageRequest(1, 50, null, false), ListQuery.Read(-2, 30, "", "desc", 50)); // size 30 is not offered: the setting
        Assert.Equal(new PageRequest(1, 10, null, false), ListQuery.Read(null, null, new string('x', 31), null, 7)); // bad setting: 10
        Assert.False(ListQuery.Read(1, 10, "name", "sideways", 10).Descending);
    }

    [Fact]
    public void Defaults_are_left_out_of_the_address()
    {
        var plain = ListQuery.Parameters(new PageRequest(1, 10), 10);
        Assert.All(plain.Values, Assert.Null);

        var full = ListQuery.Parameters(new PageRequest(2, 25, "total", true), 10);
        Assert.Equal(2, full["page"]);
        Assert.Equal(25, full["size"]);
        Assert.Equal("total", full["sort"]);
        Assert.Equal("desc", full["dir"]);
    }

    [Theory]
    [InlineData(null, false, "name", false, "name", false)]
    [InlineData("name", false, "name", false, "name", true)]
    [InlineData("name", true, "name", false, "name", false)]
    [InlineData("name", true, "pickup", true, "pickup", true)]
    [InlineData("pickup", false, "total", false, "total", false)]
    public void A_header_click_flips_the_same_column_and_starts_another(string? current, bool currentDesc, string clicked, bool startDesc, string key, bool desc) =>
        Assert.Equal((key, desc), TableSort.Next(current, currentDesc, clicked, startDesc));

    [Fact]
    public void Aria_sort_names_the_state()
    {
        Assert.Equal("ascending", TableSort.AriaSort("name", false, "name"));
        Assert.Equal("descending", TableSort.AriaSort("NAME", true, "name"));
        Assert.Equal("none", TableSort.AriaSort("phone", true, "name"));
        Assert.Equal("none", TableSort.AriaSort(null, false, "name"));
    }
}
