using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq.Sets;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Predicate, int? Count, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private const string ElementSelectorParameter = "elementSelector";

    private void LookupResult(PageIteration[] steps, PageState state)
    {
        var step = steps[0];
        var call = step.Cursor;
        var groups = CollectGroups((call, step.Predicate, null, null), state, Compose(steps, state));
        var entries = new List<(Origins? Value, bool Optional)>();
        var keys = new List<object>();
        foreach (var (key, values, optional) in groups)
        {
            var index = entries.Count;
            var group = state.Group(call, index, key.Value, values);
            var identity = key.Item?.ConstantValue is { HasValue: true } literal ? SequenceKeys.StorageKey(call, literal.Value) : null;
            keys.Add((call, index, identity, optional));
            entries.Add((group, optional));
        }

        state.StoreDictionary(call, entries, keys);
    }

    private IEnumerable<Element> GroupBy(Stage stage, PageState state, IEnumerable<Element> source)
    {
        var call = stage.Call;
        var result = GroupSelector(call, state, ParameterNames.ResultSelector);
        var groups = CollectGroups(stage, state, source);
        for (var index = 0; index < groups.Count; index++)
        {
            var (key, values, optional) = groups[index];
            var group = state.Group(call, index, key.Value, values);
            foreach (var item in Replay(state, (call, group), optional))
            {
                if (result is null)
                {
                    yield return item;
                }
                else
                {
                    var projection = Callback(result, call, state, Restore(state, key), item);
                    yield return (projection, state.Element(call));
                }
            }
        }
    }

    private List<(Element Key, List<(Origins? Value, bool Optional)> Values, bool Optional)> CollectGroups(Stage stage, PageState state, IEnumerable<Element> source)
    {
        var groups = new List<(Element Key, List<(Origins? Value, bool Optional)> Values, bool Optional)>();
        var indices = new Dictionary<object, int>();
        var unresolved = new HashSet<int>();
        var call = stage.Call;
        var selector = GroupSelector(call, state, ElementSelectorParameter);
        var writes = state.WatchGroupingKeys();
        foreach (var element in source)
        {
            var item = Restore(state, element);
            var expression = Callback(stage.Predicate!, call, state, item);
            var key = SelectorKey(stage.Predicate!, expression, item);
            var identity = GroupIdentity(key, call, writes);
            var matches = identity is null ? Enumerable.Range(0, groups.Count) : unresolved;
            if (identity is null)
            {
                unresolved.Add(groups.Count);
            }

            var optional = state.MaySkip || matches.Any();
            identity ??= new object();
            if (!indices.TryGetValue(identity, out var index))
            {
                index = groups.Count;
                indices.Add(identity, index);
                groups.Add(((key, state.Element(call)), [], optional));
            }
            else if (!optional)
            {
                groups[index] = (groups[index].Key, groups[index].Values, false);
            }

            if (selector is not null)
            {
                Callback(selector, call, state, Restore(state, element));
            }

            var value = selector is null ? element.Value : state.Element(call);
            foreach (var candidate in matches)
            {
                groups[candidate].Values.Add((value, true));
            }

            groups[index].Values.Add((value, state.MaySkip));
        }

        return groups;
    }

    private static object? GroupIdentity(IOperation? key, IInvocationOperation call, HashSet<ISymbol> writes)
    {
        if (key?.ConstantValue is { HasValue: true } literal)
        {
            return SequenceKeys.StorageKey(call, literal.Value);
        }

        return key switch
        {
            IParameterReferenceOperation parameter when !writes.Contains(parameter.Parameter) => parameter.Parameter,
            ILocalReferenceOperation local when !writes.Contains(local.Local) => local.Local,
            _ => null
        };
    }

    private static object? GroupSelector(IInvocationOperation call, PageState state, string name)
    {
        var selector = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == name)?.Value;
        return selector is null ? null : PageDelegates.Callback(state.Element(selector), selector);
    }
}
