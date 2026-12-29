using Microsoft.CodeAnalysis.Operations;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    internal Dictionary<IInvocationOperation, int> CursorCounts(PageIteration step)
    {
        var counts = new Dictionary<IInvocationOperation, int>();
        var positions = frames[(step.Cursor, step.Method)];
        foreach (var (site, block, offset, count) in positions.OfType<(IInvocationOperation, int, int, int)>())
        {
            if (block == step.Block && offset == step.Offset)
            {
                counts[site] = count;
            }
        }

        return counts;
    }

    internal void SaveCounts(PageIteration step, int block, int offset, Dictionary<IInvocationOperation, int> counts)
    {
        var key = (step.Cursor, step.Method);
        foreach (var pair in counts)
        {
            frames[key] = frames[key].Add((pair.Key, block, offset, pair.Value));
        }
    }

    internal void Buffer(PageIteration step, IReadOnlyList<Origins?> values)
    {
        frames[(step.Cursor, step.Cursor.TargetMethod)] = tuples.Create(values);
        frames[(step.Cursor, step.Method)] = Origins.Empty.Add((PageIteration.Buffered, 0)).Add(values.Count);
    }

    internal bool ReadBuffer(PageIteration step, out Origins? value)
    {
        var key = (step.Cursor, step.Method);
        var count = frames[key].OfType<int>().Min();
        value = null;
        if (step.Offset >= count || step.Consumption == PageConsumption.Dispose)
        {
            frames[key] = Origins.Empty.Add((PageIteration.Buffered, count)).Add(count);
            return false;
        }

        value = tuples.Get(frames[(step.Cursor, step.Cursor.TargetMethod)], step.Offset);
        frames[key] = Origins.Empty.Add((PageIteration.Buffered, step.Offset + 1)).Add(count);
        return true;
    }
}
