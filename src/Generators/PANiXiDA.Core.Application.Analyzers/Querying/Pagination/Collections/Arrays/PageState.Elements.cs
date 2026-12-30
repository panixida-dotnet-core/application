using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Storage;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Entry = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, int Position, object? Key, bool Optional);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using Stored = (System.Collections.Immutable.ImmutableHashSet<object>? Value, bool Optional);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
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
}
