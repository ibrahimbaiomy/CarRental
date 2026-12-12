using System.Globalization;
using CarRental.Web.Components.Shared;

namespace CarRental.Web.Tests.Ui;

/// <summary>UI guidelines §10: display prices drop ".00" when whole; everything else keeps two decimals.</summary>
public class MoneyFormatTests
{
    [Theory]
    [InlineData(4000, true, "4,000")]
    [InlineData(4000.5, true, "4,000.50")]
    [InlineData(1250.25, true, "1,250.25")]
    [InlineData(0, true, "0")]
    [InlineData(4000, false, "4,000.00")]
    [InlineData(4000.5, false, "4,000.50")]
    public void Compact_drops_the_cents_only_on_whole_amounts(double amount, bool compact, string expected)
    {
        Assert.Equal(expected, MoneyFormat.Number((decimal)amount, compact, CultureInfo.InvariantCulture));
    }
}
