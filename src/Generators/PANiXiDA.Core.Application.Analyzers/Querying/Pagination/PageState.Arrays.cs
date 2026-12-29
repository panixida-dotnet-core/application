using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private readonly Dictionary<IOperation, Origins> arrays = [];

    private Origins Allocate(IOperation site, IEnumerable<Origins?> elements)
    {
        arrays[site] = tuples.Create(elements);
        return Origins.Empty.Add(site);
    }

    private static bool MergeStorage<TKey>(Dictionary<TKey, Origins> current, Dictionary<TKey, Origins> incoming) where TKey : notnull
    {
        var changed = false;
        foreach (var pair in incoming)
        {
            if (!current.TryGetValue(pair.Key, out var existing))
            {
                current.Add(pair.Key, pair.Value);
                changed = true;
            }
            else if (!pair.Value.IsSubsetOf(existing))
            {
                current[pair.Key] = existing.Union(pair.Value);
                changed = true;
            }
        }

        return changed;
    }

    private IEnumerable<IOperation> Allocations(Origins? source)
    {
        return (source ?? Origins.Empty).OfType<IOperation>().Where(arrays.ContainsKey);
    }

    private Origins ArrayContents(Origins? source)
    {
        return Origins.Empty.Union(Allocations(source).SelectMany(site => arrays[site]));
    }

    internal IEnumerable<(IOperation? Item, Origins? Value)> ArrayItems(IOperation site)
    {
        var items = site switch
        {
            IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
            ICollectionExpressionOperation collection => collection.Elements,
            _ => []
        };

        return tuples.Elements(arrays[site]).Select((value, index) => (index < items.Length ? items[index] : (IOperation?)site, value));
    }

    private Origins ArraySlots(IArrayElementReferenceOperation element)
    {
        int? index = element.Indices.Length == 1 ? element.Indices[0].ConstantValue.Value as int? : null;
        return Origins.Empty.Union(Allocations(Origin(element.ArrayReference)).Select(site => (object)(site, index)));
    }

    private Origins? ReadArraySlot((IOperation Site, int? Index) slot)
    {
        return slot.Index is int index ? tuples.Get(arrays[slot.Site], index) : null;
    }

    private void WriteArray(Origins targets, Origins? value)
    {
        foreach (var (site, index) in targets.OfType<(IOperation, int?)>())
        {
            var previous = arrays[site];
            if (index is int position)
            {
                var updated = tuples.Set(previous, position, value);
                arrays[site] = targets.Count == 1 ? updated : previous.Union(updated);
            }
            else if (value != Input)
            {
                arrays[site] = PageTuple.Invalidate(previous);
            }
        }
    }
}
