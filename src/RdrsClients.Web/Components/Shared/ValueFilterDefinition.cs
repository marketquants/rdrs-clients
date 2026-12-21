using MudBlazor;

namespace RdrsClients.Web.Components.Shared;

/// <summary>
/// A column filter made by <see cref="ValueFilter{T}"/>: either a set of ticked values or "contains" text,
/// both ignoring upper and lower case. <see cref="Label"/> is what the filter bar shows.
/// </summary>
public class ValueFilterDefinition<T> : FilterDefinition<T>
{
    /// <summary>The column this filter belongs to (its title).</summary>
    public string ColumnKey { get; set; } = "";
    public string Label { get; set; } = "";
    public HashSet<string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string? Search { get; set; }

    /// <summary>
    /// Builds the filter: ticked values match exactly, otherwise "contains" the search text, both ignoring case.
    /// Returns null when there is nothing to filter on.
    /// </summary>
    public static ValueFilterDefinition<T>? Create(string title, Func<T, string?> value, IEnumerable<string> ticked, string? search)
    {
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var values = ticked.ToList();
        if (values.Count == 0 && search is null) return null;

        var def = new ValueFilterDefinition<T> { Search = search, Title = title, ColumnKey = title };
        if (values.Count > 0)
        {
            foreach (var v in values) def.Values.Add(v);
            var set = def.Values;
            def.FilterFunction = x => set.Contains((value(x) ?? "").Trim());
            var shown = values.OrderBy(v => v, StringComparer.OrdinalIgnoreCase).Select(v => v.Length == 0 ? "(Blank)" : v).ToList();
            def.Label = shown.Count <= 2
                ? $"{title} is {string.Join(" or ", shown)}"
                : $"{title} is {shown[0]}, {shown[1]} or {shown.Count - 2} more";
        }
        else
        {
            def.FilterFunction = x => value(x)?.Contains(search!, StringComparison.OrdinalIgnoreCase) == true;
            def.Label = $"{title} contains \"{search}\"";
        }
        return def;
    }
}
