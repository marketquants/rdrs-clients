using MudBlazor;

namespace RdrsClients.Web.Components.Shared;

public static class ListLayout
{
    /// <summary>
    /// List grids fill the window below the page header, so the rows scroll inside the grid and the
    /// horizontal scroll bar and pager stay on screen (they used to sit at the very bottom of the page).
    /// </summary>
    public static string GridHeight<T>(MudDataGrid<T>? grid) =>
        grid?.FilterDefinitions.Any(FilterBar<T>.IsActive) == true ? "calc(100vh - 318px)" : "calc(100vh - 272px)";

    /// <summary>"1,245 items", or "37 of 1,245 items" while a filter or search is on.</summary>
    public static string Count<T>(int? total, MudDataGrid<T>? grid)
    {
        if (total is null) return "0 items";
        var shown = grid?.GetFilteredItemsCount() ?? total.Value;
        return shown == total ? $"{total:N0} items" : $"{shown:N0} of {total:N0} items";
    }
}
