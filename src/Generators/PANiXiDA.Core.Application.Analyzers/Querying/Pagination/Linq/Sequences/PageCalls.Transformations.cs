using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Positions = System.Collections.Generic.Dictionary<(Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Key), int>;
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Predicate, int? Count, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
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

        if (stage.Call.TargetMethod.Name is LinqMethods.SkipLast or LinqMethods.TakeLast)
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
            if (accepted is null && stage.Call.TargetMethod.Name == nameof(Enumerable.TakeWhile))
            {
                accepted = state.SequencePaths!.Include();
                if (accepted == false)
                {
                    yield break;
                }
            }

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

        var include = state.SequencePaths?.PairElement();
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
