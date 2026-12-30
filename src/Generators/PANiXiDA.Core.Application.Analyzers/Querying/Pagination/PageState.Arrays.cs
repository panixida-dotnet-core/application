using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Entry = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, int Position, object? Key, bool Optional);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using Stored = (System.Collections.Immutable.ImmutableHashSet<object>? Value, bool Optional);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private readonly Dictionary<Allocation, Origins> arrays = [];
    private readonly HashSet<(Allocation Batch, int Index)> completedSlots = [];
    private object? allocationContext;
    private Origins changedSlots = Origins.Empty;

    private static readonly object UnknownLength = new();
    private const int MaximumTrackedLength = 4096;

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

    internal Origins SequenceValues(List<Stored> values)
    {
        var optional = Enumerable.Range(0, values.Count).Where(index => values[index].Optional).Cast<object>();
        return tuples.Create(values.Select(item => item.Value)).Union(optional);
    }

    internal IEnumerable<((IOperation? Item, Origins? Value) Item, bool Optional)> BufferedItems(Allocation site)
    {
        return ArrayItems(site).Select((item, index) => (item, arrays[site].Contains(index)));
    }

    private static bool IsGenerator(IMethodSymbol method)
    {
        return method.Name == nameof(Array.Empty) && method.ContainingType.SpecialType == SpecialType.System_Array
            || method.Name is nameof(Enumerable.Range) or nameof(Enumerable.Repeat) or nameof(Enumerable.Empty)
                && method.ContainingType.ToDisplayString() == typeof(Enumerable).FullName;
    }

    private Origins Generator(IInvocationOperation call)
    {
        if (call.TargetMethod.Name == nameof(Enumerable.Empty))
        {
            return Allocate(call, []);
        }

        var count = call.Arguments.First(argument => argument.Parameter!.Name == "count").Value;
        var value = call.TargetMethod.Name == nameof(Enumerable.Repeat)
            ? Origin(call.Arguments.First(argument => argument.Parameter!.Ordinal == 0).Value) : null;
        if (count.ConstantValue.Value is not int length)
        {
            return Allocate(count, []).Union(AllocateUnknown(call, value));
        }

        var items = Enumerable.Repeat(value, Math.Max(0, Math.Min(MaximumTrackedLength, length)));
        return AllocateStorage(call, tuples.Create(items, length > MaximumTrackedLength ? length : null));
    }

    private Origins AllocateUnknown(IOperation site, Origins? value)
    {
        return AllocateStorage(site, SequenceValues([(value, false), (value, true)]).Add(UnknownLength));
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

            length = (int)Math.Min(MaximumTrackedLength, (long)length * count);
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

    private IEnumerable<Stored> Items(IOperation source, PageCalls calls)
    {
        var value = Origin(source);
        var alternatives = Allocations(value).Select(site => arrays[site]).ToArray();
        var steps = Iterators(source).OrderBy(iterator => iterator.Order).Select(iterator =>
            new PageIteration(iterator.Method, iterator.Factory, iterator.Factory, (0, 0), PageConsumption.First,
                (iterator.Order, false, null), iterator.Pipeline)).ToArray();
        if (steps.Length == 0 && alternatives.Length == 0)
        {
            return [(null, true), (null, true)];
        }

        var items = alternatives.FirstOrDefault() ?? Origins.Empty;
        foreach (var alternative in alternatives.Skip(1))
        {
            items = MergeContents(items, [.. StoredValues(alternative)]);
        }

        return calls.ExpandSpread(steps, this, items);
    }

    private IEnumerable<Stored> CollectionItems(IOperation element)
    {
        return element is ISpreadOperation ? StoredValues(arrays[(element, allocationContext)]) : [(StoreValue(element), false)];
    }

    private Origins? ReadIndex(IPropertyReferenceOperation indexer, Origins? source)
    {
        if (indexer.Property.ContainingType.MetadataName == typeof(ILookup<,>).Name)
        {
            return DictionaryValue(source, indexer.Arguments[0].Value, Allocate(indexer, []));
        }

        var contents = ArrayContents(source);
        if (contents.OfType<Entry>().Any())
        {
            return DictionaryValue(source, indexer.Arguments[0].Value, null);
        }

        return Index(indexer) is int index ? ReadPosition(contents, index) : null;
    }

    private Origins? ReadPosition(Origins contents, int position)
    {
        if (!contents.OfType<int>().Any())
        {
            return tuples.Get(contents, position);
        }

        var earliest = 0;
        var candidates = new List<Origins?>();
        foreach (var index in PageTuple.Indices(contents))
        {
            if (index >= position)
            {
                candidates.Add(tuples.Get(contents, index));
            }

            if (!contents.Contains(index) && ++earliest > position)
            {
                break;
            }
        }

        return MergeValues(candidates.DefaultIfEmpty());
    }

    private static int? Index(IPropertyReferenceOperation indexer)
    {
        return indexer.Arguments[0].Value.ConstantValue.Value as int?;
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
        var items = InitialItems(site);
        return PageTuple.Indices(arrays[site]).Select(index =>
            (CurrentItem(site, index, index < items.Length ? items[index] : site.Site), tuples.Get(arrays[site], index)));
    }

    private ImmutableArray<IOperation> InitialItems(Allocation site)
    {
        return site.Site switch
        {
            IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
            ICollectionExpressionOperation collection => [.. collection.Elements.SelectMany(element => Expressions(element, site.Context))],
            _ => []
        };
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

    private Origins? ReadArray(IArrayElementReferenceOperation element)
    {
        var values = Allocations(Origin(element.ArrayReference)).Select(site => ReadArraySlot((site, ArrayIndex(site, element))));
        return MergeValues(values.DefaultIfEmpty());
    }

    private Origins ArraySlots(IArrayElementReferenceOperation element)
    {
        var slots = Allocations(Origin(element.ArrayReference)).Select(site => (object)(site, ArrayIndex(site, element)));
        return Origins.Empty.Union(slots);
    }

    private static int? ArrayIndex(Allocation site, IArrayElementReferenceOperation element)
    {
        var offset = element.Indices[0].ConstantValue.Value as int?;
        for (var dimension = 1; dimension < element.Indices.Length; dimension++)
        {
            if (site.Site is not IArrayCreationOperation array || array.DimensionSizes[dimension].ConstantValue.Value is not int size)
            {
                return null;
            }

            offset = offset * size + (element.Indices[dimension].ConstantValue.Value as int?);
        }

        return offset;
    }

    private Origins Slots(Origins? source, int? index)
    {
        return Origins.Empty.Union(Allocations(source).Select(site => (object)(site, index)));
    }

    private Origins? ReadArraySlot((Allocation Site, int? Index) slot)
    {
        return slot.Index is int index ? ReadPosition(arrays[slot.Site], index) : null;
    }

    private void UpdateCompletion(Allocation site, int? index, bool ready)
    {
        if (index is null)
        {
            completedSlots.RemoveWhere(item => item.Batch.Equals(site));
        }
        else if (ready)
        {
            completedSlots.Add((site, index.Value));
        }
        else
        {
            completedSlots.Remove((site, index.Value));
        }
    }

    private Origins WritePosition(Origins contents, int position, Origins? value)
    {
        if (!contents.OfType<int>().Any())
        {
            return tuples.Set(contents, position, value);
        }

        var values = StoredValues(contents).ToList();
        NormalizePositions(contents, values);
        if ((uint)position < values.Count)
        {
            values[position] = (value, false);
            for (var index = 0; index < position; index++)
            {
                values[index] = (values[index].Value, false);
            }
        }

        return SequenceValues(values);
    }

    private void WriteArray(Origins targets, Origins? value, bool ready)
    {
        foreach (var (site, index) in targets.OfType<(Allocation, int?)>())
        {
            changedSlots = changedSlots.Add((site, index));
            UpdateCompletion(site, index, ready && targets.Count == 1);
            var previous = arrays[site];
            if (index is int position)
            {
                var updated = WritePosition(previous, position, value);
                arrays[site] = targets.Count == 1 ? updated : previous.Union(updated);
            }
            else if (value != Input)
            {
                arrays[site] = PageTuple.Invalidate(previous);
            }
        }
    }
}
