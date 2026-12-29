using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Iterator = (Microsoft.CodeAnalysis.IMethodSymbol Method, Microsoft.CodeAnalysis.Operations.IInvocationOperation Call);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private static readonly HashSet<string> Materializers =
        [nameof(Enumerable.ToArray), nameof(Enumerable.ToList), nameof(Enumerable.Count), nameof(Enumerable.ToDictionary), nameof(Enumerable.Last)];

    internal void Defer(IMethodSymbol method, IInvocationOperation call)
    {
        symbols[call.TargetMethod] = Origins.Empty.Add(new Iterator(method, call));
    }

    internal IEnumerable<Iterator> Enumerated(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        if (method.Name is nameof(System.Collections.IEnumerator.MoveNext) or "MoveNextAsync")
        {
            return Iterators(call.Instance);
        }

        return Materializers.Contains(method.Name) && method.ContainingType.ToDisplayString() == typeof(Enumerable).FullName
            ? Iterators(call.Arguments[0].Value)
            : [];
    }

    private IEnumerable<Iterator> Iterators(IOperation? source) => (Origin(source) ?? Origins.Empty).OfType<Iterator>();
}
