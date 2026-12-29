using Microsoft.CodeAnalysis;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal static class PageTuple
{
    internal static int Index(IFieldSymbol field)
    {
        return field.ContainingType.TupleElements.TakeWhile(element =>
            !SymbolEqualityComparer.Default.Equals(element.CorrespondingTupleField, field.CorrespondingTupleField)).Count();
    }

    internal static Origins Create(IEnumerable<Origins?> elements)
    {
        return Origins.Empty.Union(elements.SelectMany((element, index) => Tags(index, element)));
    }

    internal static Origins Set(Origins? tuple, int index, Origins? value)
    {
        var kept = Items(tuple).Where(element => element.Index != index).Cast<object>();
        return Origins.Empty.Union(kept).Union(Tags(index, value));
    }

    internal static bool IsTuple(Origins? value) => Items(value).Any();

    internal static Origins? Get(Origins? tuple, int index)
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
