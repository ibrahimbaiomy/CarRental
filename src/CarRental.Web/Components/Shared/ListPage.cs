using BlazorKit.Tables;
using CarRental.Core.Common;
using CarRental.Core.Settings;
using CarRental.Web.Infrastructure.Lists;
using Microsoft.AspNetCore.Components;

namespace CarRental.Web.Components.Shared;

/// <summary>
/// Base of a paged list page (D69): page, size and sort come from the address and every change goes back into it,
/// so back/forward and shared links keep them; filters stay in the page. The page loads in <see cref="LoadAsync"/>
/// with <see cref="Paging"/>.
/// </summary>
public abstract class ListPage : ComponentBase
{
    [Inject]
    protected NavigationManager Navigation { get; set; } = default!;

    [Inject]
    protected IRuntimeSettings RuntimeSettings { get; set; } = default!;

    [SupplyParameterFromQuery(Name = ListQuery.PageName)]
    public int? QueryPage { get; set; }

    [SupplyParameterFromQuery(Name = ListQuery.SizeName)]
    public int? QuerySize { get; set; }

    [SupplyParameterFromQuery(Name = ListQuery.SortName)]
    public string? QuerySort { get; set; }

    [SupplyParameterFromQuery(Name = ListQuery.DirectionName)]
    public string? QueryDirection { get; set; }

    /// <summary>Page, size and sort asked for in the address.</summary>
    protected PageRequest Paging { get; private set; } = new();

    protected override Task OnParametersSetAsync()
    {
        Paging = ListQuery.Read(QueryPage, QuerySize, QuerySort, QueryDirection, RuntimeSettings.DefaultPageSize);
        return LoadAsync();
    }

    protected abstract Task LoadAsync();

    protected void GoToPage(int page) => Navigate(Paging with { Page = page });

    protected void ChangePageSize(int size) => Navigate(Paging with { Page = 1, PageSize = size });

    /// <summary>A header click: the same column flips, another starts ascending (dates and amounts descending).</summary>
    protected void SortBy(string key, bool startDescending = false)
    {
        var (sort, descending) = TableSort.Next(Paging.Sort, Paging.Descending, key, startDescending);
        Navigate(Paging with { Page = 1, Sort = sort, Descending = descending });
    }

    /// <summary>A sort chosen from a list (card lists without headers); null key: the default order.</summary>
    protected void ApplySort(string? key, bool descending) =>
        Navigate(Paging with { Page = 1, Sort = key, Descending = key is not null && descending });

    /// <summary>Search or a filter changed: back to the first page.</summary>
    protected Task FiltersChangedAsync()
    {
        if (Paging.SafePage == 1)
        {
            return LoadAsync();
        }

        Navigate(Paging with { Page = 1 });
        return Task.CompletedTask;
    }

    private void Navigate(PageRequest request) =>
        Navigation.NavigateTo(Navigation.GetUriWithQueryParameters(ListQuery.Parameters(request, RuntimeSettings.DefaultPageSize)));
}
