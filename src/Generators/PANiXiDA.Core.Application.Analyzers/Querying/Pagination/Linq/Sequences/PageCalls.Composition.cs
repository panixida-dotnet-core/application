using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using Positions = System.Collections.Generic.Dictionary<(Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Key), int>;
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Predicate, int? Count, object? Previous);
using Stored = (System.Collections.Immutable.ImmutableHashSet<object>? Value, bool Optional);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private readonly HashSet<IInvocationOperation> expanding = [];

    internal IEnumerable<Stored> ExpandSpread(PageIteration[] steps, PageState state, Origins existing)
    {
        if (steps.Length == 0)
        {
            return state.StoredValues(existing);
        }

        PageState? result = existing.IsEmpty ? null : state.Copy();
        var contents = existing;
        foreach (var (alternative, branch) in Branches(steps, state))
        {
            var values = Compose(alternative, branch).Select(element => (element.Value, branch.MaySkip)).ToList();
            contents = result is null ? state.SequenceValues(values) : state.MergeContents(contents, values);
            Collect(ref result, branch);
        }

        state.Resume(result!);
        return state.StoredValues(contents);
    }

    private IEnumerable<Element> Compose(PageIteration[] steps, PageState state, IInvocationOperation? until = null)
    {
        var pending = new Dictionary<IInvocationOperation, List<IEnumerable<Element>>>();
        var sets = new Positions();
        foreach (var step in steps)
        {
            var stream = Source(step, state);
            foreach (var stage in step.Pipeline)
            {
                if (PageIteration.Combines(stage.Call))
                {
                    var operand = SetOperand(stage, state, stream, sets);
                    stream = Join(steps, step, stage, pending, operand, state);
                }
                else
                {
                    stream = Transform(step, stage, state, stream);
                }

                if (stage.Call == until)
                {
                    break;
                }
            }

            foreach (var item in stream)
            {
                yield return item;
            }
        }
    }

    private IEnumerable<Element> SetOperand(Stage stage, PageState state, IEnumerable<Element> stream, Positions sets)
    {
        return stage.Predicate is PageSet ? Stream(stage, state, stream, sets) : stream;
    }

    private IEnumerable<Element> Join(PageIteration[] steps, PageIteration step, Stage stage,
        Dictionary<IInvocationOperation, List<IEnumerable<Element>>> pending, IEnumerable<Element> stream, PageState state)
    {
        if (!pending.TryGetValue(stage.Call, out var sources))
        {
            sources = [];
            pending.Add(stage.Call, sources);
        }

        var operand = stage.Predicate as (int Index, object? Selector)?;
        var slot = operand?.Index ?? 0;
        while (sources.Count <= slot)
        {
            sources.Add([]);
        }

        sources[slot] = sources[slot].Concat(stream);
        if (steps.Any(next => next.Order > step.Order && next.Pipeline.Any(part => part.Call == stage.Call)))
        {
            return [];
        }

        if (operand is null)
        {
            return sources[0];
        }

        return stage.Call.TargetMethod.Name == nameof(Enumerable.Zip)
            ? Zip(stage.Call, operand.Value.Selector, state, sources)
            : MatchSources(stage, state, sources);
    }

    private IEnumerable<Element> Source(PageIteration step, PageState state)
    {
        var source = step.ArraySource is { } site
            ? state.BufferedItems(site).SelectMany(element => Replay(state, element.Item, element.Optional))
            : Yield(step, state);
        return step.MayBeAbsent ? OptionalOperand(source, state) : source;
    }

    private static IEnumerable<Element> OptionalOperand(IEnumerable<Element> source, PageState state)
    {
        var skipped = state.Copy();
        try
        {
            foreach (var item in source.SelectMany(element => Replay(state, element, true)))
            {
                yield return item;
            }
        }
        finally
        {
            state.Merge(skipped);
        }
    }

    private IEnumerable<Element> Yield(PageIteration step, PageState state)
    {
        var visited = new HashSet<(int Block, int Offset)>();
        var current = step;
        while (true)
        {
            var advanced = Run(current.Method, current.Factory, state, current);
            var value = advanced.Element(advanced.Yielded?.Value);
            state.Resume(advanced);
            if (advanced.Yielded is not { } yielded)
            {
                yield break;
            }

            var position = (yielded.Block.Ordinal, yielded.Offset);
            var resumed = false;
            try
            {
                yield return (yielded.Value, value);
                resumed = visited.Add(position);
            }
            finally
            {
                if (!resumed)
                {
                    state.Resume(DisposeIterator(functions[step.Method], state, step, yielded.Block));
                }
            }

            if (!resumed)
            {
                yield break;
            }

            current = new PageIteration(step.Method, step.Factory, step.Cursor, position, PageConsumption.Advance);
        }
    }
}
