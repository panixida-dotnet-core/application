using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

using Current = (PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration.PageIteration Step, Microsoft.CodeAnalysis.IOperation? Item,
    System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Predicate, int? Count, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private PageState Flatten(IInvocationOperation call, PageIteration step, Stage stage, PageState state, List<Current> elements)
    {
        if (!expanding.Add(stage.Call))
        {
            return state;
        }

        try
        {
            state.OwnInnerCursor(step.Cursor, stage.Call);
            return AdvanceInner(call, step, stage, state, elements);
        }
        finally
        {
            expanding.Remove(stage.Call);
        }
    }

    private PageState AdvanceInner(IInvocationOperation call, PageIteration step, Stage stage, PageState state, List<Current> elements)
    {
        var visited = new HashSet<(int Block, int Offset)>();
        var remaining = step.Stages.SkipWhile(part => part.Call != stage.Call).Skip(1).ToArray();
        var counts = state.CursorCounts(step);
        var rejected = new HashSet<(int Block, int Offset)>();
        if (step.Consumption == PageConsumption.Dispose || Limited(remaining, counts))
        {
            DisposeInner(call, step, stage, state);
            return state;
        }

        var selector = state.Selectors(stage.Call).Skip(1).FirstOrDefault();
        while (true)
        {
            var inner = state.InnerSteps(stage.Call, step.Consumption, out var outer);
            var next = MoveInner(call, state, inner);
            if (next is not { } selected)
            {
                if (!AdvanceOuter(call, step, stage, state, visited))
                {
                    return state;
                }

                rejected.Clear();
                continue;
            }

            var element = ProjectInner(selector, stage, state, (stage.Call, outer), selected);
            var item = Restore(state, element);
            var accepted = Filter(remaining, state, ref item, counts, out var exhausted);
            state.SaveCounts(step, counts);
            if (accepted != false)
            {
                elements.Add((step, item, state.Element(item)));
                return state;
            }

            if (exhausted)
            {
                DisposeInner(call, step, stage, state);
                return state;
            }

            if (!rejected.Add((inner[0].Block, inner[0].Offset)))
            {
                return state;
            }
        }
    }

    private Element ProjectInner(object? selector, Stage stage, PageState state, Element outer, Element selected)
    {
        return selector is null ? selected : Combine(stage, selector, state, outer, selected);
    }

    private void DisposeInner(IInvocationOperation call, PageIteration step, Stage stage, PageState state)
    {
        var inner = state.InnerSteps(stage.Call, PageConsumption.Dispose, out _);
        MoveInner(call, state, inner);
        state.CloseInner(stage.Call);
        var source = state.OuterStep(step, stage.Previous, PageConsumption.Dispose);
        MoveInner(call, state, [source]);
    }

    private bool AdvanceOuter(IInvocationOperation call, PageIteration step, Stage stage, PageState state, HashSet<(int Block, int Offset)> visited)
    {
        state.CloseInner(stage.Call);
        var source = state.OuterStep(step, stage.Previous, step.Consumption);
        if (!visited.Add((source.Block, source.Offset)) || MoveInner(call, state, [source]) is not { } input)
        {
            return false;
        }

        Callback(stage.Predicate!, stage.Call, state, Restore(state, input));
        state.StartInner(stage.Call, input.Value);
        return true;
    }

    private Element? MoveInner(IInvocationOperation call, PageState state, PageIteration[] steps)
    {
        var elements = new List<Current>();
        foreach (var step in steps)
        {
            var next = MoveCursor(call, step, state, steps, elements);
            state.Resume(next);
            if (elements.Count > 0)
            {
                return (elements[0].Item, elements[0].Value);
            }
        }

        return null;
    }
}
