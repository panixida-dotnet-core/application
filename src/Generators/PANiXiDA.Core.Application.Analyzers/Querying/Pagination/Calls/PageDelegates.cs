using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Entry = (Microsoft.CodeAnalysis.IMethodSymbol Method, object? Factory,
    System.Collections.Immutable.ImmutableHashSet<object>? Receiver, Microsoft.CodeAnalysis.IOperation? Addition, bool Repeated, object? Previous);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal static class PageDelegates
{
    internal static Origins Create(IMethodSymbol method, Origins? receiver = null) => Origins.Empty.Add(new Entry(method, null, receiver, null, false, null));

    internal static IEnumerable<IEnumerable<(IMethodSymbol Method, object? Factory, Origins? Receiver)>> Targets(Origins? origins)
    {
        return (origins ?? Origins.Empty).OfType<Entry>().Select(entry => InvocationTargets(entry));
    }

    internal static IEnumerable<(IMethodSymbol Method, object Callback)> Scheduled(Origins? origins)
    {
        return (origins ?? Origins.Empty).OfType<Entry>().Select(entry => (entry.Method, (object)entry));
    }

    internal static IEnumerable<(IMethodSymbol Method, object? Factory, Origins? Receiver)> InvocationTargets(object callback)
    {
        return List((Entry)callback).Select(item => (item.Method, item.Factory, item.Receiver));
    }

    internal static object Callback(Origins? value, IOperation argument)
    {
        return value is { Count: > 1 } ? value : (value ?? Origins.Empty).OfType<Entry>().Cast<object>().FirstOrDefault() ?? argument;
    }

    internal static IEnumerable<(IMethodSymbol Method, object? Factory)> InvocationList(object callback)
    {
        return callback is Entry entry ? List(entry).Select(item => (item.Method, item.Factory)) : [];
    }

    internal static Origins? Bind(Origins? value, IMethodSymbol function, object factory)
    {
        var bound = Origins.Empty;
        foreach (var entry in (value ?? Origins.Empty).OfType<Entry>())
        {
            var items = List(entry).Select(item => SymbolEqualityComparer.Default.Equals(item.Method.ContainingSymbol, function)
                ? item with { Factory = factory } : item);
            bound = bound.Add(Chain(items));
        }

        return bound.IsEmpty ? null : bound;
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
                combined = combined.Union(Combine(site, kind, first, second));
            }
        }

        return combined.IsEmpty ? null : combined;
    }

    private static IEnumerable<object> Combine(IOperation site, BinaryOperatorKind kind, Entry first, Entry second)
    {
        var items = List(first);
        var change = List(second);
        if (kind == BinaryOperatorKind.Subtract)
        {
            if (Remove(items, change))
            {
                yield return first;
            }
        }
        else
        {
            Append(items, site, change);
        }

        if (items.Count > 0)
        {
            yield return Chain(items);
        }
    }

    private static Entry Chain(IEnumerable<Entry> items)
    {
        Entry? previous = null;
        foreach (var item in items)
        {
            previous = item with { Previous = previous };
        }

        return previous!.Value;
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

    private static void Append(List<Entry> items, IOperation site, List<Entry> change)
    {
        var index = items.FindIndex(item => item.Addition == site);
        if (index < 0)
        {
            items.AddRange(change.Select(item => item with { Addition = site, Previous = null }));
        }
        else
        {
            items[index] = items[index] with { Repeated = true };
        }
    }

    private static bool Remove(List<Entry> items, List<Entry> change)
    {
        for (var start = items.Count - change.Count; start >= 0; start--)
        {
            var slice = items.GetRange(start, change.Count);
            if (slice.Select(item => (item.Method, item.Factory, item.Receiver)).SequenceEqual(change.Select(item => (item.Method, item.Factory, item.Receiver))))
            {
                items.RemoveRange(start, change.Count);
                return slice.Any(item => item.Repeated);
            }
        }

        return false;
    }
}
