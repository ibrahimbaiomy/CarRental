using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Users;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Common;

/// <summary>D69: server-side sorting and paging of the lists; unknown sort keys fall back to the default order.</summary>
public class ListSortingTests : IClassFixture<BookingFixture>
{
    private readonly BookingFixture _fixture;
    private readonly BookingTestData _data;

    public ListSortingTests(BookingFixture fixture)
    {
        _fixture = fixture;
        _data = fixture.Data;
        _data.ActAsStaff(AppRoles.Admin);
    }

    [Fact]
    public async Task Customers_sort_by_a_column_in_both_directions_and_page_through()
    {
        var tag = "Sortcheck" + Guid.NewGuid().ToString("N")[..6];
        foreach (var name in new[] { "Beta", "Alpha", "Gamma" })
        {
            await _data.CustomerAsync($"{tag} {name}");
        }

        await using var scope = _fixture.Core.CreateScope();
        var customers = scope.ServiceProvider.GetRequiredService<CustomerService>();
        async Task<PagedResult<CustomerListDto>> List(PageRequest page) =>
            (await customers.ListAsync(new CustomerFilterDto { Search = tag, Page = page })).Value;

        var descending = await List(new PageRequest(1, 10, "name", Descending: true));
        Assert.Equal(["Gamma", "Beta", "Alpha"], descending.Items.Select(c => c.FullName[(tag.Length + 1)..]));
        Assert.Equal("name", descending.Sort);
        Assert.True(descending.Descending);

        var second = await List(new PageRequest(2, 2, "NAME"));
        Assert.Equal(3, second.TotalCount);
        Assert.Equal(2, second.TotalPages);
        Assert.Equal("Gamma", second.Items.Single().FullName[(tag.Length + 1)..]);
        Assert.Equal("name", second.Sort); // canonical key

        var unknown = await List(new PageRequest(1, 10, "salary", Descending: true));
        Assert.Equal(["Gamma", "Alpha", "Beta"], unknown.Items.Select(c => c.FullName[(tag.Length + 1)..])); // the default order: newest first
        Assert.Null(unknown.Sort);
        Assert.False(unknown.Descending);
    }

    [Fact]
    public async Task Bookings_sort_by_total_and_the_renter_pages_their_own()
    {
        var (customer, userId) = await _data.RenterAsync(licensed: true);
        var car = await _data.CarAsync();
        var amounts = new[] { 300m, 100m, 200m };
        for (var i = 0; i < amounts.Length; i++)
        {
            var total = amounts[i];
            await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(40 + (i * 3), 10)), _data.Utc(_data.LocalAt(41 + (i * 3), 10)),
                BookingStatus.Confirmed, change: b => b.TotalAmount = total);
        }

        var phone = (await (await _data.DbAsync()).Customers.FindAsync(customer))!.Phone;
        var staff = await _data.Bookings().ListAsync(new BookingFilterDto { Search = phone, Page = new PageRequest(1, 10, "total") });
        Assert.Equal([100m, 200m, 300m], staff.Value.Items.Select(b => b.TotalAmount));

        _data.ActAsRenter(userId);
        try
        {
            var first = (await _data.Bookings().MyBookingsAsync(new PageRequest(1, 2))).Value;
            Assert.Equal(3, first.TotalCount);
            Assert.Equal(2, first.Items.Count);
            Assert.True(first.Items[0].PickupDate > first.Items[1].PickupDate); // newest pickup first by default

            var oldest = (await _data.Bookings().MyBookingsAsync(new PageRequest(1, 10, "pickup"))).Value;
            Assert.Equal(oldest.Items.OrderBy(b => b.PickupDate).Select(b => b.Id), oldest.Items.Select(b => b.Id));
        }
        finally
        {
            _data.ActAsStaff(AppRoles.Admin);
        }
    }

    [Fact]
    public void Page_sizes_and_default()
    {
        Assert.Equal([10, 25, 50, 100], PageRequest.PageSizes);
        Assert.Equal(10, new PageRequest().SafePageSize);
        Assert.Equal(PageRequest.MaxPageSize, new PageRequest(1, 5000).SafePageSize);
    }
}
