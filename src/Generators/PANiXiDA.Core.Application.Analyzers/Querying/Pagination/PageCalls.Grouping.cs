using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Predicate, int? Count, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private IEnumerable<Element> GroupBy(Stage stage, PageState state, IEnumerable<Element> source)
    {
        var call = stage.Call;
        var result = GroupSelector(call, state, "resultSelector");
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
        var call = stage.Call;
        var selector = GroupSelector(call, state, "elementSelector");
        var writes = state.WatchGroupingKeys();
        foreach (var element in source)
        {
            var item = Restore(state, element);
            var expression = Callback(stage.Predicate!, call, state, item);
            var key = SelectorKey(stage.Predicate!, expression, item);
            var identity = GroupIdentity(key, call, state, writes);
            var optional = state.MaySkip || identity is null && groups.Count > 0;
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

            groups[index].Values.Add((selector is null ? element.Value : state.Element(call), state.MaySkip));
        }

        return groups;
    }

    private static object? GroupIdentity(IOperation? key, IInvocationOperation call, PageState state, HashSet<ISymbol> writes)
    {
        if (key?.ConstantValue is { HasValue: true } literal)
        {
            return DistinctKey(call, literal.Value, state) ?? call;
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
