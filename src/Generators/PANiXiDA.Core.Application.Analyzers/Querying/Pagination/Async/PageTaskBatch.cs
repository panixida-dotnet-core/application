using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Async;

internal static class PageTaskBatch
{
    private static readonly object Marker = new();

    internal static Origins Mark(Origins tasks) => tasks.Add(Marker);

    internal static bool IsBatch(Origins? origin) => origin?.Contains(Marker) == true;
}
