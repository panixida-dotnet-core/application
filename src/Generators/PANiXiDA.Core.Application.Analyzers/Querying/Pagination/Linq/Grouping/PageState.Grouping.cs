using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private HashSet<ISymbol>? groupingWrites;

    internal HashSet<ISymbol> WatchGroupingKeys() => groupingWrites = new HashSet<ISymbol>(SymbolEqualityComparer.Default);

    private void TrackGroupingWrite(IOperation target)
    {
        if (groupingWrites is not null && Slot(target) is { } symbol)
        {
            groupingWrites.Add(symbol);
        }
    }

    internal Origins Group(IInvocationOperation call, int index, Origins? key, List<(Origins? Value, bool Optional)> values)
    {
        Allocation site = (call, (allocationContext, index));
        arrays[site] = SequenceValues(values);
        return tuples.Create([key]).Add(site);
    }
}
