using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Positions = System.Collections.Generic.Dictionary<(Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Key), int>;
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Predicate, int? Count, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private PageState MoveCursor(IInvocationOperation call, PageIteration step, PageState state, PageIteration[] steps,
        List<(PageIteration Step, IOperation? Item, ImmutableHashSet<object>? Value)> elements)
    {
        var flatten = step.Stages.Reverse().TakeWhile(stage => !PageIteration.Buffers(stage.Call))
            .FirstOrDefault(stage => stage.Call.TargetMethod.Name == nameof(Enumerable.SelectMany));
        if (flatten.Call is not null)
        {
            return Flatten(call, step, flatten, state.Copy(), elements);
        }

        if (step.Block == 0 && Limited(step.Stages, state.CursorCounts(step)))
        {
            return state.Copy();
        }

        if (step.Block == CursorSlots.Buffered)
        {
            return ReadBuffer(step, state.Copy(), elements);
        }

        if (step.Consumption == PageConsumption.Dispose)
        {
            return step.ArraySource is null ? Run(step.Method, call, state, step) : state.Copy();
        }

        if (step.Buffer is not null)
        {
            return Buffer(step, state.Copy(), steps, elements);
        }

        return step.ArraySource is null ? Advance(call, step, state, elements) : AdvanceArray(step, state.Copy(), elements);
    }

    private static bool Limited(IEnumerable<Stage> stages, Positions counts)
    {
        return stages.Any(stage => stage.Call.TargetMethod.Name == nameof(Enumerable.Take)
            && counts.TryGetValue((stage.Call, null), out var previous) && previous >= stage.Count);
    }

    private PageState AdvanceArray(PageIteration step, PageState state, List<(PageIteration Step, IOperation? Item, ImmutableHashSet<object>? Value)> elements)
    {
        EnsureIndex();
        state.Buffer(step, [.. state.BufferedItems(step.ArraySource!.Value)], []);
        return ReadBuffer(step, state, elements);
    }

    private PageState ReadBuffer(PageIteration step, PageState state, List<(PageIteration Step, IOperation? Item, ImmutableHashSet<object>? Value)> elements)
    {
        var stages = step.Stages.Reverse().TakeWhile(stage => !PageIteration.Buffers(stage.Call)).Reverse().ToArray();
        var counts = state.CursorCounts(step);
        var offset = step.Offset;
        while (state.ReadBuffer(step, offset, out var element))
        {
            offset++;
            var skipped = state.MaySkip ? state.Copy() : null;
            var item = Restore(state, element);
            var accepted = Filter(stages, state, ref item, counts, out var exhausted);
            if (skipped is not null)
            {
                state.Merge(skipped);
            }

            if (exhausted)
            {
                state.ReadBuffer(step, int.MaxValue, out _);
            }

            if (accepted != false)
            {
                elements.Add((step, item, state.Element(item)));
                break;
            }

            if (exhausted)
            {
                break;
            }
        }

        state.SaveCounts(step, counts);
        return state;
    }

    private static IOperation? Restore(PageState state, Element element)
    {
        if (element.Item is { } item)
        {
            state.RecordValue(item, element.Value);
        }

        return element.Item;
    }

    private PageState Advance(IInvocationOperation call, PageIteration step, PageState state, List<(PageIteration Step, IOperation? Item, ImmutableHashSet<object>? Value)> elements)
    {
        var visited = new HashSet<(int Block, int Offset)>();
        var current = step;
        var counts = state.CursorCounts(step);
        while (true)
        {
            if (Limited(step.Stages, counts))
            {
                var disposal = new PageIteration(step.Method, step.Factory, step.Cursor, (current.Block, current.Offset), PageConsumption.Dispose, (step.Order, true, null));
                return Run(step.Method, step.Factory, state, disposal);
            }

            state = Run(current.Method, call, state, current);
            if (state.Yielded is not { } yielded)
            {
                return state;
            }

            var item = yielded.Value;
            var accepted = Filter(step.Stages, state, ref item, counts, out var exhausted);
            state.SaveCounts(step, counts);
            if (accepted != false || !visited.Add((yielded.Block.Ordinal, yielded.Offset)))
            {
                elements.Add((step, item, state.Element(item)));
                return state;
            }

            if (exhausted)
            {
                return DisposeIterator(functions[step.Method], state, step, yielded.Block);
            }

            current = new PageIteration(step.Method, step.Factory, step.Cursor, (yielded.Block.Ordinal, yielded.Offset), PageConsumption.Advance, (step.Order, true, null));
        }
    }
}
