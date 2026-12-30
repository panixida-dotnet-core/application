using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Storage;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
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
