using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using Positions = System.Collections.Generic.Dictionary<(Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Key), int>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    internal Positions CursorCounts(PageIteration step)
    {
        var counts = new Positions();
        var positions = frames[(step.Cursor, step.Method)];
        foreach (var (site, block, offset, count) in positions.OfType<((IInvocationOperation, object?), int, int, int)>())
        {
            if (block == step.Block && offset == step.Offset)
            {
                counts[site] = count;
            }
        }

        return counts;
    }

    internal void SaveCounts(PageIteration step, int block, int offset, Positions counts)
    {
        var key = (step.Cursor, step.Method);
        foreach (var pair in counts)
        {
            frames[key] = frames[key].Add((pair.Key, block, offset, pair.Value));
        }
    }

    internal void Buffer(PageIteration step, IReadOnlyList<Element> elements)
    {
        frames[(step.Cursor, step.Cursor.TargetMethod)] = tuples.Create(elements.Select(element => element.Value));
        var items = elements.Select((element, index) => (object)(index, element.Item));
        frames[(step.Cursor, step.Method)] = Origins.Empty.Union(items).Add((PageIteration.Buffered, 0)).Add(elements.Count);
    }

    internal bool ReadBuffer(PageIteration step, int offset, out Element element)
    {
        var key = (step.Cursor, step.Method);
        var frame = frames[key];
        var count = frame.OfType<int>().Min();
        var items = frame.OfType<(int Index, IOperation? Item)>().ToArray();
        var next = Origins.Empty.Union(items.Cast<object>()).Add(count);
        element = default;
        if (offset >= count || step.Consumption == PageConsumption.Dispose)
        {
            frames[key] = next.Add((PageIteration.Buffered, count));
            return false;
        }

        element = (items.First(pair => pair.Index == offset).Item, tuples.Get(frames[(step.Cursor, step.Cursor.TargetMethod)], offset));
        frames[key] = next.Add((PageIteration.Buffered, offset + 1));
        return true;
    }
}
