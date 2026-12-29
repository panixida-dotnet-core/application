using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using Positions = System.Collections.Generic.Dictionary<(Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Key), int>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private const int StageCounters = -1;
    private readonly Dictionary<(IInvocationOperation Cursor, int Order), Origins> cursors = [];

    internal Positions CursorCounts(PageIteration step)
    {
        var counts = new Positions();
        var counters = cursors[(step.Cursor, StageCounters)];
        foreach (var pair in counters.OfType<KeyValuePair<(IInvocationOperation, object?), int>>())
        {
            counts[pair.Key] = pair.Value;
        }

        return counts;
    }

    internal void SaveCounts(PageIteration step, Positions counts)
    {
        cursors[(step.Cursor, StageCounters)] = Origins.Empty.Union(counts.Cast<object>());
    }

    internal void Buffer(PageIteration step, IReadOnlyList<Element> elements, IEnumerable<PageIteration> consumed)
    {
        if (step.Buffer is not null)
        {
            arrays[(step.Cursor, allocationContext)] = tuples.Create(elements.Select(element => element.Value));
        }

        foreach (var input in consumed)
        {
            cursors[(input.Cursor, input.Order)] = Origins.Empty;
        }

        var items = elements.Select((element, index) => (object)(index, element.Item));
        cursors[(step.Cursor, step.Order)] = Origins.Empty.Union(items).Add((PageIteration.Buffered, 0)).Add(elements.Count);
    }

    internal bool Exhausted(PageIteration step) => cursors[(step.Cursor, step.Order)].IsEmpty;

    internal bool ReadBuffer(PageIteration step, int offset, out Element element)
    {
        var key = (step.Cursor, step.Order);
        var frame = cursors[key];
        var count = frame.OfType<int>().Min();
        var items = frame.OfType<(int Index, IOperation? Item)>().ToArray();
        var next = Origins.Empty.Union(items.Cast<object>()).Add(count);
        element = default;
        if (offset >= count || step.Consumption == PageConsumption.Dispose)
        {
            cursors[key] = next.Add((PageIteration.Buffered, count));
            return false;
        }

        var allocation = step.Buffer is null ? step.ArraySource!.Value : ((IOperation)step.Cursor, allocationContext);
        var original = items.First(pair => pair.Index == offset).Item;
        element = (CurrentItem(allocation, offset, original), tuples.Get(arrays[allocation], offset));
        cursors[key] = next.Add((PageIteration.Buffered, offset + 1));
        return true;
    }
}
