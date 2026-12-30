using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using Positions = System.Collections.Generic.Dictionary<(Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Key), int>;
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Predicate, int? Count, object? Previous);
using Stored = (System.Collections.Immutable.ImmutableHashSet<object>? Value, bool Optional);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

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
        foreach (var alternative in PageIteration.Alternatives(steps))
        {
            var branch = state.Copy();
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
        if (step.ArraySource is { } site)
        {
            return state.BufferedItems(site).SelectMany(element => Replay(state, element.Item, element.Optional));
        }

        return Yield(step, state);
    }

    private IEnumerable<Element> Yield(PageIteration step, PageState state)
    {
        var visited = new HashSet<(int Block, int Offset)>();
        var current = step;
        while (true)
        {
            var advanced = Run(current.Method, current.Factory, state, current);
            state.Resume(advanced);
            if (advanced.Yielded is not { } yielded)
            {
                yield break;
            }

            var position = (yielded.Block.Ordinal, yielded.Offset);
            var resumed = false;
            try
            {
                yield return (yielded.Value, advanced.Element(yielded.Value));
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

    private IEnumerable<Element> Transform(PageIteration step, Stage stage, PageState state, IEnumerable<Element> source)
    {
        if (PageIteration.Secondary(stage.Call))
        {
            return source;
        }

        if (stage.Call.TargetMethod.Name == nameof(Enumerable.GroupBy))
        {
            return GroupBy(stage, state, source);
        }

        if (stage.Call.TargetMethod.Name is PageIteration.SkipLast or PageIteration.TakeLast)
        {
            return Tail(stage.Call, source, state);
        }

        if (PageIteration.Slices(stage.Call))
        {
            return Slice(stage.Call, source, state);
        }

        if (PageIteration.Buffers(stage.Call))
        {
            var secondary = step.Pipeline.SkipWhile(item => item.Call != stage.Call).Skip(1)
                .TakeWhile(item => PageIteration.Secondary(item.Call));
            return Ordered(stage, secondary, state, source);
        }

        if (stage.Call.TargetMethod.Name == nameof(Enumerable.SelectMany))
        {
            return source.SelectMany(element => Expand(stage, state, element));
        }

        return Stream(stage, state, source, []);
    }

    private IEnumerable<Element> Ordered(Stage stage, IEnumerable<Stage> secondary, PageState state, IEnumerable<Element> source)
    {
        var buffered = source.Select(item => (item, state.MaySkip)).ToList();
        foreach (var (item, optional) in Order(stage, secondary, state, buffered))
        {
            foreach (var replayed in Replay(state, item, optional))
            {
                yield return replayed;
            }
        }
    }

    private IEnumerable<Element> Stream(Stage stage, PageState state, IEnumerable<Element> source, Positions counts)
    {
        foreach (var element in source)
        {
            var item = Restore(state, element);
            var accepted = Filter([stage], state, ref item, counts, out var exhausted);
            if (accepted != false)
            {
                foreach (var value in Replay(state, (item, state.Element(item)), accepted is null))
                {
                    yield return value;
                }
            }

            if (exhausted)
            {
                yield break;
            }
        }
    }

    private static IEnumerable<Element> Replay(PageState state, Element element, bool optional)
    {
        if (!optional)
        {
            yield return element;
            yield break;
        }

        var include = state.Pairings?.Include();
        if (include.HasValue)
        {
            if (include.Value)
            {
                yield return element;
            }

            yield break;
        }

        var prior = state.MaySkip;
        var skipped = state.Copy();
        state.MaySkip = true;
        try
        {
            yield return element;
        }
        finally
        {
            state.Merge(skipped);
            state.MaySkip = prior;
        }
    }

    private IEnumerable<Element> Expand(Stage stage, PageState state, Element element)
    {
        if (!expanding.Add(stage.Call))
        {
            yield break;
        }

        try
        {
            var selector = state.Selectors(stage.Call).Skip(1).FirstOrDefault();
            Callback(stage.Predicate!, stage.Call, state, Restore(state, element));
            var nested = state.Nested(stage.Call).OrderBy(step => step.Order).ToArray();
            foreach (var item in Compose(nested, state))
            {
                yield return selector is null ? item : Combine(stage, selector, state, element, item);
            }
        }
        finally
        {
            expanding.Remove(stage.Call);
        }
    }

    private Element Combine(Stage stage, object selector, PageState state, Element outer, Element inner)
    {
        var expression = Callback(selector, stage.Call, state, Restore(state, outer), inner);
        return (expression, state.Element(expression));
    }
}
