using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.JSInterop;
using MudBlazor;

namespace RdrsClients.Web.Components.Shared;

/// <summary>What is saved for one list: the search text, the column filters and the sorting.</summary>
public record SavedListState(string? Search, List<SavedFilter> Filters, List<SavedSort> Sorts)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Search) && Filters.Count == 0 && Sorts.Count == 0;
}

/// <summary>
/// A column filter. Type-and-tick filters keep <see cref="Values"/> and <see cref="Search"/>;
/// the built-in date and number filters keep <see cref="Operator"/> and a typed <see cref="Value"/>.
/// </summary>
public record SavedFilter(string Column, List<string>? Values = null, string? Search = null,
    string? Operator = null, string? ValueType = null, string? Value = null);

public record SavedSort(string Key, bool Descending);

public static class ListStateCodec
{
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public static string? Serialize(SavedListState s) => s.IsEmpty ? null : JsonSerializer.Serialize(s, Json);

    public static SavedListState? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<SavedListState>(json, Json); }
        catch (JsonException) { return null; }
    }

    public static SavedListState Capture<T>(MudDataGrid<T> grid, string? search)
    {
        var filters = new List<SavedFilter>();
        foreach (var d in grid.FilterDefinitions.Where(FilterBar<T>.IsActive))
        {
            if (d is ValueFilterDefinition<T> v)
                filters.Add(new SavedFilter(v.ColumnKey, v.Values.ToList(), v.Search));
            else if ((d.Column?.Title ?? d.Title) is { } title && d.Operator is { } op)
            {
                var (type, value) = d.Value switch
                {
                    null => (null, null),
                    DateTime dt => ("date", dt.ToString("o", CultureInfo.InvariantCulture)),
                    double n => ("double", n.ToString("R", CultureInfo.InvariantCulture)),
                    decimal n => ("decimal", n.ToString(CultureInfo.InvariantCulture)),
                    int n => ("int", n.ToString(CultureInfo.InvariantCulture)),
                    bool b => ("bool", b ? "true" : "false"),
                    string s => ("string", s),
                    _ => ("skip", null),
                };
                if (type != "skip") filters.Add(new SavedFilter(title, Operator: op, ValueType: type, Value: value));
            }
        }
        var sorts = grid.SortDefinitions.Values.OrderBy(s => s.Index).Select(s => new SavedSort(s.SortBy, s.Descending)).ToList();
        return new SavedListState(string.IsNullOrWhiteSpace(search) ? null : search, filters, sorts);
    }

    /// <summary>Replaces the grid's filters and sorting with the saved ones. Unknown columns are skipped.</summary>
    public static async Task ApplyAsync<T>(MudDataGrid<T> grid, SavedListState state, IReadOnlyDictionary<string, Func<T, string?>> valueFilters)
    {
        await grid.ClearFiltersAsync();
        foreach (var key in grid.SortDefinitions.Keys.ToList()) await grid.RemoveSortAsync(key);

        foreach (var f in state.Filters)
        {
            if (f.Operator is null)
            {
                if (valueFilters.TryGetValue(f.Column, out var value)
                    && ValueFilterDefinition<T>.Create(f.Column, value, f.Values ?? [], f.Search) is { } def)
                    await grid.AddFilterAsync(def);
                continue;
            }
            var col = grid.RenderedColumns.FirstOrDefault(c => c.Title == f.Column);
            if (col is null) continue;
            object? v = f.ValueType switch
            {
                "date" => DateTime.Parse(f.Value!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                "double" => double.Parse(f.Value!, CultureInfo.InvariantCulture),
                "decimal" => decimal.Parse(f.Value!, CultureInfo.InvariantCulture),
                "int" => int.Parse(f.Value!, CultureInfo.InvariantCulture),
                "bool" => f.Value == "true",
                "string" => f.Value,
                _ => null,
            };
            await grid.AddFilterAsync(new FilterDefinition<T> { Column = col, Title = col.Title, Operator = f.Operator, Value = v });
        }

        var first = true;
        foreach (var s in state.Sorts)
        {
            var col = grid.RenderedColumns.FirstOrDefault(c => c.PropertyName == s.Key);
            if (col is null || SortFunc(col) is not { } func) continue;
            var dir = s.Descending ? SortDirection.Descending : SortDirection.Ascending;
            if (first) await grid.SetSortAsync(s.Key, dir, func);
            else await grid.ExtendSortAsync(s.Key, dir, func);
            first = false;
        }
    }

    /// <summary>The column's own sort function, or its Property expression compiled.</summary>
    private static Func<T, object>? SortFunc<T>(Column<T> col)
    {
        if (col.SortBy is { } sortBy) return sortBy;
        if (col.GetType().GetProperty("Property")?.GetValue(col) is not LambdaExpression lambda) return null;
        var body = Expression.Convert(lambda.Body, typeof(object));
        return Expression.Lambda<Func<T, object>>(body, lambda.Parameters).Compile();
    }
}

/// <summary>Sends a file built on the server to the browser: PDFs open in a new tab, everything else downloads.</summary>
public static class FileDownload
{
    public static async Task SendAsync(IJSRuntime js, string fileName, string contentType, byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var streamRef = new DotNetStreamReference(stream);
        await js.InvokeVoidAsync("rdrsDownload", fileName, contentType, streamRef, contentType == "application/pdf");
    }

    /// <summary>Rows to export: the ticked rows if any (in the order shown), otherwise every row the filters let through.</summary>
    public static List<T> ExportRows<T>(MudDataGrid<T>? grid, IReadOnlyCollection<T>? selected, IEnumerable<T> all)
    {
        var shown = grid is null ? all.ToList() : Sorted(grid, grid.FilteredItems);
        if (selected is not { Count: > 0 }) return shown;
        var set = selected.ToHashSet();
        var rows = shown.Where(set.Contains).ToList();
        rows.AddRange(selected.Where(s => !rows.Contains(s)));
        return rows;
    }

    /// <summary>Puts rows in the grid's current sort order.</summary>
    public static List<T> Sorted<T>(MudDataGrid<T> grid, IEnumerable<T> rows)
    {
        IOrderedEnumerable<T>? ordered = null;
        foreach (var s in grid.SortDefinitions.Values.OrderBy(s => s.Index))
        {
            if (s.SortFunc is not { } f) continue;
            var cmp = s.Comparer ?? Comparer<object>.Default;
            ordered = ordered is null
                ? (s.Descending ? rows.OrderByDescending(f, cmp) : rows.OrderBy(f, cmp))
                : (s.Descending ? ordered.ThenByDescending(f, cmp) : ordered.ThenBy(f, cmp));
        }
        return (ordered ?? rows).ToList();
    }

    public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}
