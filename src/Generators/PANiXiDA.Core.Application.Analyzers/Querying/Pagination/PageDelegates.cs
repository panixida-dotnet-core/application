using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Entry = (Microsoft.CodeAnalysis.IMethodSymbol Method, Microsoft.CodeAnalysis.IOperation? Addition, object? Previous);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal static class PageDelegates
{
    internal static Origins Create(IMethodSymbol method) => Origins.Empty.Add(new Entry(method, null, null));

    internal static IEnumerable<IEnumerable<IMethodSymbol>> Targets(Origins? origins)
    {
        return (origins ?? Origins.Empty).OfType<Entry>().Select(entry => List(entry).Select(item => item.Method));
    }

    internal static Origins? Compose(IOperation site, BinaryOperatorKind kind, Origins? left, Origins? right)
    {
        if (right is null)
        {
            return left;
        }

        if (left is null)
        {
            return kind == BinaryOperatorKind.Add ? right : null;
        }

        var combined = Origins.Empty;
        foreach (var first in left.OfType<Entry>())
        {
            foreach (var second in right.OfType<Entry>())
            {
                var items = List(first);
                var change = List(second);
                if (kind == BinaryOperatorKind.Subtract)
                {
                    Remove(items, change);
                }
                else if (items.All(item => item.Addition != site))
                {
                    items.AddRange(change.Select(item => new Entry(item.Method, site, null)));
                }

                if (items.Count > 0)
                {
                    combined = combined.Add(items.Aggregate((previous, next) => new Entry(next.Method, next.Addition, previous)));
                }
            }
        }

        return combined.IsEmpty ? null : combined;
    }

    private static List<Entry> List(Entry last)
    {
        var items = new List<Entry> { last };
        while (last.Previous is Entry previous)
        {
            items.Add(previous);
            last = previous;
        }

        items.Reverse();
        return items;
    }

    private static void Remove(List<Entry> items, List<Entry> change)
    {
        for (var start = items.Count - change.Count; start >= 0; start--)
        {
            var slice = items.GetRange(start, change.Count);
            if (slice.Select(item => item.Method).SequenceEqual(change.Select(item => item.Method), SymbolEqualityComparer.Default))
            {
                items.RemoveRange(start, change.Count);
                return;
            }
        }
    }
}
