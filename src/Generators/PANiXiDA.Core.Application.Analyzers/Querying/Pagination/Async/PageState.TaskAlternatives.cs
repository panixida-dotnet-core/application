using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using PendingCall = (Microsoft.CodeAnalysis.IMethodSymbol Method, Microsoft.CodeAnalysis.Operations.IInvocationOperation Factory, object? Context);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private static readonly object CompletedInput = new();

    internal static bool HasCompletedInput(Origins sources) => sources.Contains(CompletedInput);

    private static Origins MergeOrigins(Origins first, Origins second)
    {
        var merged = first.Union(second);
        return (first.IsEmpty || second.IsEmpty) && merged.OfType<PendingCall>().Any()
            ? merged.Add(CompletedInput)
            : merged;
    }
}
