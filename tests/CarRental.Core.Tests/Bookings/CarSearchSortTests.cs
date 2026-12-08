using CarRental.Core.Bookings;
using CarRental.Core.Fleet;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Bookings;

/// <summary>D1: the public car list follows the renter's "Sort by"; cheapest first by default.</summary>
public class CarSearchSortTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;

    public CarSearchSortTests(BookingFixture fixture)
    {
        _data = fixture.Data;
        _data.ActAsStaff(AppRoles.Admin);
    }

    [Fact]
    public async Task Price_low_to_high_by_default_high_to_low_and_newest_on_request()
    {
        var make = "Sort" + Guid.NewGuid().ToString("N")[..8];
        var mid = await _data.CarAsync(1000m);
        var cheap = await _data.CarAsync(500m);
        var dear = await _data.CarAsync(1500m);
        var cheapTwin = await _data.CarAsync(500m); // same price as cheap, added later
        await using (var db = await _data.DbAsync())
        {
            await db.Cars.Where(c => c.Id == mid || c.Id == cheap || c.Id == dear || c.Id == cheapTwin)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Make, make));
        }

        async Task<int[]> Ids(CarSearchSort? sort)
        {
            var filter = new CarSearchDto { Makes = [make] };
            if (sort is { } chosen)
            {
                filter.Sort = chosen;
            }

            return (await _data.Bookings().SearchAsync(filter)).Value.Items.Select(o => o.Car.Id).ToArray();
        }

        Assert.Equal([cheapTwin, cheap, mid, dear], await Ids(null)); // equal prices: the newest car first
        Assert.Equal([dear, mid, cheapTwin, cheap], await Ids(CarSearchSort.PriceHighToLow));
        Assert.Equal([cheapTwin, dear, cheap, mid], await Ids(CarSearchSort.Newest));
    }
}
