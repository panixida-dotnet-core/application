using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq.Sets;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Predicate, int? Count, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private IEnumerable<Element> MatchSources(Stage stage, PageState state, List<IEnumerable<Element>> sources)
    {
        var call = stage.Call;
        using var outer = sources[0].GetEnumerator();
        if (!outer.MoveNext())
        {
            yield break;
        }

        var inner = InnerKeys(call, state, sources[1]);
        if (inner.Count == 0 && call.TargetMethod.Name == nameof(Enumerable.Join))
        {
            yield break;
        }

        var outerSelector = GroupSelector(call, state, ParameterNames.OuterKeySelector)!;
        var resultSelector = GroupSelector(call, state, ParameterNames.ResultSelector)!;
        var index = 0;
        do
        {
            var current = outer.Current;
            var key = JoinKey(call, state, outerSelector, current);
            var matches = MatchingItems(inner, key);
            if (call.TargetMethod.Name == nameof(Enumerable.GroupJoin))
            {
                var group = state.Group(call, index++, null, [.. matches.Select(match => (match.Item.Value, match.Optional))]);
                yield return Combine(stage, resultSelector, state, current, (call, group));
                continue;
            }

            foreach (var match in matches.SelectMany(pair => Replay(state, pair.Item, pair.Optional)))
            {
                yield return Combine(stage, resultSelector, state, current, match);
            }
        }
        while (outer.MoveNext());
    }

    private List<(object Key, Element Item, bool Optional)> InnerKeys(IInvocationOperation call, PageState state, IEnumerable<Element> elements)
    {
        var innerSelector = GroupSelector(call, state, ParameterNames.InnerKeySelector)!;
        var inner = new List<(object Key, Element Item, bool Optional)>();
        foreach (var item in elements)
        {
            if (JoinKey(call, state, innerSelector, item) is { } key)
            {
                inner.Add((key, item, state.MaySkip));
            }
        }

        return inner;
    }

    private object? JoinKey(IInvocationOperation call, PageState state, object selector, Element input)
    {
        var expression = Callback(selector, call, state, Restore(state, input));
        var key = SelectorKey(selector, expression, input.Item);
        return key?.ConstantValue is { HasValue: true } literal ? SequenceKeys.ComparisonKey(call, literal.Value) : SequenceKeys.Unknown;
    }

    private static IEnumerable<(Element Item, bool Optional)> MatchingItems(List<(object Key, Element Item, bool Optional)> inner, object? key)
    {
        foreach (var (innerKey, item, optional) in inner)
        {
            if (key == SequenceKeys.Unknown || innerKey == SequenceKeys.Unknown)
            {
                yield return (item, true);
            }
            else if (Equals(key, innerKey))
            {
                yield return (item, optional);
            }
        }
    }
}
