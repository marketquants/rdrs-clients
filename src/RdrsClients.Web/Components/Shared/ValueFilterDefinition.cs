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
}
