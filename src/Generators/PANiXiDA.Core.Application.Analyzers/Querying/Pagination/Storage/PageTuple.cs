using Microsoft.CodeAnalysis;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Storage;

internal sealed class PageTuple
{
    private const int MaximumTupleDepth = 8;
    private readonly Dictionary<(Origins? Value, int Index), Origins?> elements = [];

    internal static int Index(IFieldSymbol field)
    {
        return field.ContainingType.TupleElements.TakeWhile(element =>
            !SymbolEqualityComparer.Default.Equals(element.CorrespondingTupleField, field.CorrespondingTupleField)).Count();
    }

    internal Origins Create(IEnumerable<Origins?> elements, long? sourceLength = null)
    {
        var values = elements.Select(Bounded).ToArray();
        var tuple = Origins.Empty.Union(values.SelectMany((element, index) => Tags(index, element)));
        if (sourceLength.HasValue)
        {
            tuple = tuple.Add(sourceLength.Value);
        }

        for (var index = 0; index < values.Length; index++)
        {
            this.elements[(tuple, index)] = values[index];
        }

        return tuple;
    }

    internal Origins Set(Origins? tuple, int index, Origins? value)
    {
        value = Bounded(value);
        var kept = Items(tuple).Where(element => element.Index != index).Cast<object>();
        var updated = Origins.Empty.Union(kept).Union(Tags(index, value));
        foreach (var slot in Items(tuple).Select(item => item.Index).Distinct())
        {
            elements[(updated, slot)] = Get(tuple, slot);
        }

        elements[(updated, index)] = value;
        return updated;
    }

    internal static Origins Invalidate(Origins tuple)
    {
        return Origins.Empty.Union(Items(tuple).Select(item => (object)(item.Index, (object?)null)));
    }

    internal IEnumerable<Origins?> Elements(Origins? tuple)
    {
        return Indices(tuple).Select(index => Get(tuple, index));
    }

    internal static IEnumerable<int> Indices(Origins? tuple)
    {
        return Items(tuple).Select(item => item.Index).Distinct().OrderBy(index => index);
    }

    internal static bool IsTuple(Origins? value) => Items(value).Any();

    internal Origins? Get(Origins? tuple, int index)
    {
        if (!elements.TryGetValue((tuple, index), out var value))
        {
            value = Read(tuple, index);
            elements[(tuple, index)] = value;
        }

        return value;
    }

    private static Origins? Read(Origins? tuple, int index)
    {
        var elements = Items(tuple).Where(element => element.Index == index).Select(item => item.Value).ToArray();
        if (elements.Length == 0 || elements.Any(item => item is null))
        {
            return null;
        }

        return elements.Contains(Origins.Empty) ? Origins.Empty : Origins.Empty.Union(elements!);
    }

    private static IEnumerable<(int Index, object? Value)> Items(Origins? tuple)
    {
        return (tuple ?? Origins.Empty).OfType<(int, object?)>();
    }

    private static Origins? Bounded(Origins? value)
    {
        return value is not null && value.Any(ReachesLimit) ? null : value;
    }

    private static bool ReachesLimit(object? source)
    {
        var depth = 0;
        while (source is ValueTuple<int, object?> tag)
        {
            if (++depth >= MaximumTupleDepth)
            {
                return true;
            }

            source = tag.Item2;
        }

        return false;
    }

    private static IEnumerable<object> Tags(int index, Origins? item)
    {
        if (item is null || item.IsEmpty)
        {
            yield return (index, (object?)item);
        }
        else
        {
            foreach (var source in item)
            {
                yield return (index, source);
            }
        }
    }
}
