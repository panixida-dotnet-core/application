using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private readonly Dictionary<Allocation, Origins> arrays = [];
    private object? allocationContext;
    private Origins changedSlots = Origins.Empty;

    private const int MaximumTrackedLength = 4096;

    private IEnumerable<Origins?> InitialValues(IArrayCreationOperation array)
    {
        if (array.Initializer is { } initializer)
        {
            return initializer.ElementValues.Select(StoreValue);
        }

        var length = 1;
        foreach (var size in array.DimensionSizes)
        {
            if (size.ConstantValue.Value is not int count)
            {
                return [];
            }

            length = (int)Math.Min(MaximumTrackedLength, (long)length * count);
        }

        return Enumerable.Repeat<Origins?>(null, length);
    }

    private void Expand(ISpreadOperation spread, PageCalls calls)
    {
        arrays[(spread, allocationContext)] = tuples.Create(Items(spread.Operand, calls));
    }

    private IEnumerable<Origins?> Items(IOperation source, PageCalls calls)
    {
        var value = Origin(source);
        var items = ArrayContents(value);
        var steps = Iterators(source).OrderBy(iterator => iterator.Order).Select(iterator =>
            new PageIteration(iterator.Method, iterator.Factory, iterator.Factory, (0, 0), PageConsumption.First,
                (iterator.Order, false, null), iterator.Pipeline)).ToArray();
        return calls.ExpandSpread(steps, this, items);
    }

    private IEnumerable<Origins?> CollectionItems(IOperation element)
    {
        return element is ISpreadOperation ? tuples.Elements(arrays[(element, allocationContext)]) : [StoreValue(element)];
    }

    private Origins? ReadIndex(IPropertyReferenceOperation indexer, Origins? source)
    {
        return Index(indexer) is int index ? tuples.Get(ArrayContents(source), index) : null;
    }

    private static int? Index(IPropertyReferenceOperation indexer)
    {
        return indexer.Arguments[0].Value.ConstantValue.Value as int?;
    }

    private Origins Allocate(IOperation site, IEnumerable<Origins?> elements)
    {
        var allocation = (site, allocationContext);
        arrays[allocation] = tuples.Create(elements);
        return Origins.Empty.Add(allocation);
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

    private IEnumerable<Allocation> Allocations(Origins? source)
    {
        return (source ?? Origins.Empty).OfType<Allocation>().Where(arrays.ContainsKey);
    }

    private Origins ArrayContents(Origins? source)
    {
        return Origins.Empty.Union(Allocations(source).SelectMany(site => arrays[site]));
    }

    internal IEnumerable<(IOperation? Item, Origins? Value)> ArrayItems(Allocation site)
    {
        var items = site.Site switch
        {
            IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
            ICollectionExpressionOperation collection => [.. collection.Elements.SelectMany(element => Expressions(element, site.Context))],
            _ => []
        };

        return PageTuple.Indices(arrays[site]).Select(index =>
            (CurrentItem(site, index, index < items.Length ? items[index] : site.Site), tuples.Get(arrays[site], index)));
    }

    private IEnumerable<IOperation> Expressions(IOperation element, object? context)
    {
        if (element is not ISpreadOperation spread)
        {
            return [element];
        }

        var count = PageTuple.Indices(arrays[(spread, context)]).Count();
        if (spread.Operand is IArrayCreationOperation { Initializer: { } initializer })
        {
            return initializer.ElementValues;
        }

        return Enumerable.Repeat(element, count);
    }

    private IOperation? CurrentItem(Allocation site, int index, IOperation? original)
    {
        return changedSlots.Contains((site, (int?)index)) || changedSlots.Contains((site, (int?)null)) ? site.Site : original;
    }

    private Origins ArraySlots(IArrayElementReferenceOperation element)
    {
        int? index = element.Indices.Length == 1 ? element.Indices[0].ConstantValue.Value as int? : null;
        return Slots(Origin(element.ArrayReference), index);
    }

    private Origins Slots(Origins? source, int? index)
    {
        return Origins.Empty.Union(Allocations(source).Select(site => (object)(site, index)));
    }

    private Origins? ReadArraySlot((Allocation Site, int? Index) slot)
    {
        return slot.Index is int index ? tuples.Get(arrays[slot.Site], index) : null;
    }

    private void WriteArray(Origins targets, Origins? value)
    {
        foreach (var (site, index) in targets.OfType<(Allocation, int?)>())
        {
            changedSlots = changedSlots.Add((site, index));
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
