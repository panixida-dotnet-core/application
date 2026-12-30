using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using Positions = System.Collections.Generic.Dictionary<(Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Key), int>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private const int UnknownStageIndex = -1;

    private readonly Dictionary<(object Cursor, int Order), Origins> cursors = [];
    private readonly Dictionary<IInvocationOperation, object> owners = [];

    private object Identity(IInvocationOperation cursor)
    {
        return owners.TryGetValue(cursor, out var key) ? key : cursor;
    }

    internal void OwnInnerCursor(IInvocationOperation cursor, IInvocationOperation stage)
    {
        var owner = (Identity(cursor), stage);
        owners[stage] = owner;
        allocationContext = (allocationContext, owner);
    }

    internal Positions CursorCounts(PageIteration step)
    {
        var counts = new Positions();
        var counters = cursors[(Identity(step.Cursor), CursorSlots.StageCounters)];
        foreach (var pair in counters.OfType<KeyValuePair<(IInvocationOperation, object?), int>>())
        {
            counts[pair.Key] = pair.Key.Item2 is not null && counts.ContainsKey(pair.Key) ? UnknownStageIndex : pair.Value;
        }

        return counts;
    }

    internal void SaveCounts(PageIteration step, Positions counts)
    {
        cursors[(Identity(step.Cursor), CursorSlots.StageCounters)] = Origins.Empty.Union(counts.Cast<object>());
    }

    internal void Buffer(PageIteration step, IReadOnlyList<(Element Item, bool Optional)> elements, IEnumerable<PageIteration> consumed)
    {
        Allocation allocation = step.Buffer is null ? step.ArraySource!.Value : (step.Cursor, allocationContext);
        if (step.Buffer is not null)
        {
            arrays[allocation] = tuples.Create(elements.Select(element => element.Item.Value));
        }

        foreach (var input in consumed)
        {
            cursors[(Identity(input.Cursor), input.Order)] = Origins.Empty;
        }

        var items = elements.Select((element, index) => (object)(index, element.Item.Item, element.Optional));
        cursors[(Identity(step.Cursor), step.Order)] = Origins.Empty.Union(items).Add(allocation).Add((CursorSlots.Buffered, 0)).Add(elements.Count);
    }

    internal bool Exhausted(PageIteration step) => cursors[(Identity(step.Cursor), step.Order)].IsEmpty;

    internal bool ReadBuffer(PageIteration step, int offset, out Element element)
    {
        var key = (Identity(step.Cursor), step.Order);
        var frame = cursors[key];
        var count = frame.OfType<int>().Min();
        var items = frame.OfType<(int Index, IOperation? Item, bool Optional)>().ToArray();
        var next = frame.Except(frame.OfType<(int, int)>().Cast<object>());
        element = default;
        if (offset >= count || step.Consumption == PageConsumption.Dispose)
        {
            cursors[key] = next.Add((CursorSlots.Buffered, count));
            return false;
        }

        var allocations = frame.OfType<Allocation>().ToArray();
        var original = items.First(pair => pair.Index == offset);
        MaySkip = original.Optional;
        var value = MergeValues(allocations.Select(allocation => tuples.Get(arrays[allocation], offset)));
        element = (CurrentItem(allocations[0], offset, original.Item), value);
        cursors[key] = next.Add((CursorSlots.Buffered, offset + 1));
        return true;
    }
}
