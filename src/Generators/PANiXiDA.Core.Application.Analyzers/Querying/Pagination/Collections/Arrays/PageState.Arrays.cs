using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Collections;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Storage;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using Stored = (System.Collections.Immutable.ImmutableHashSet<object>? Value, bool Optional);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private readonly Dictionary<Allocation, Origins> arrays = [];
    private readonly HashSet<(Allocation Batch, int Index)> completedSlots = [];
    private object? allocationContext;
    private Origins changedSlots = Origins.Empty;

    internal Origins SequenceValues(List<Stored> values)
    {
        var optional = Enumerable.Range(0, values.Count).Where(index => values[index].Optional).Cast<object>();
        return tuples.Create(values.Select(item => item.Value)).Union(optional);
    }

    internal IEnumerable<((IOperation? Item, Origins? Value) Item, bool Optional)> BufferedItems(Allocation site)
    {
        return ArrayItems(site).Select((item, index) => (item, arrays[site].Contains(index)));
    }

    private IEnumerable<Origins?> InitialValues(IArrayInitializerOperation initializer)
    {
        foreach (var item in initializer.ElementValues)
        {
            if (item is IArrayInitializerOperation nested)
            {
                foreach (var value in InitialValues(nested))
                {
                    yield return value;
                }
            }
            else
            {
                yield return StoreValue(item);
            }
        }
    }

    private Origins AllocateArray(IArrayCreationOperation array)
    {
        if (array.Initializer is { } initializer)
        {
            return Allocate(array, InitialValues(initializer));
        }

        var length = 1;
        foreach (var size in array.DimensionSizes)
        {
            if (size.ConstantValue.Value is not int count)
            {
                var empty = Allocate(size, []);
                return empty.Union(AllocateUnknown(array, null));
            }

            length = (int)Math.Min(SequenceStorage.MaximumTrackedLength, (long)length * count);
        }

        return Allocate(array, Enumerable.Repeat<Origins?>(null, length));
    }

    internal IEnumerable<Stored> StoredValues(Origins contents)
    {
        return PageTuple.Indices(contents).Select(index => (tuples.Get(contents, index), contents.Contains(index)));
    }

    private void Expand(ISpreadOperation spread, PageCalls calls)
    {
        arrays[(spread, allocationContext)] = SequenceValues([.. Items(spread.Operand, calls)]);
    }

    private Origins Allocate(IOperation site, IEnumerable<Origins?> elements) => AllocateStorage(site, tuples.Create(elements));

    private Origins AllocateStorage(IOperation site, Origins contents)
    {
        var allocation = (site, allocationContext);
        arrays[allocation] = SummarizeAllocation(allocation, contents);
        if (site is IArrayCreationOperation or ICollectionExpressionOperation)
        {
            completedSlots.RemoveWhere(item => item.Batch.Equals(allocation));
            var index = 0;
            foreach (var item in InitialItems(allocation))
            {
                if (Completed(item))
                {
                    completedSlots.Add((allocation, index));
                }

                index++;
            }
        }

        return Origins.Empty.Add(allocation);
    }

    private Origins SummarizeAllocation(Allocation site, Origins contents)
    {
        if (!arrays.TryGetValue(site, out var previous))
        {
            return contents;
        }

        var length = PageTuple.Indices(previous).Count();
        var items = StoredValues(contents).ToList();
        if (items.Count <= length)
        {
            return contents;
        }

        SummarizeGrowth(items, length);
        return SequenceValues(items);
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
            else
            {
                var values = pair.Key is Allocation site && IsList(site.Site.Type)
                    ? IncludeOptionalSlots(existing, pair.Value)
                    : pair.Value;
                if (!values.IsSubsetOf(existing))
                {
                    current[pair.Key] = existing.Union(values);
                    changed = true;
                }
            }
        }

        return changed;
    }

    private static Origins IncludeOptionalSlots(Origins previous, Origins incoming)
    {
        var before = PageTuple.Indices(previous).Count();
        var after = PageTuple.Indices(incoming).Count();
        var optional = Enumerable.Range(Math.Min(before, after), Math.Abs(after - before));
        return incoming.Union(optional.Cast<object>());
    }
}
