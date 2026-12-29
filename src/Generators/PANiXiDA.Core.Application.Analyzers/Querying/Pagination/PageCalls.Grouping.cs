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
            var (key, values) = groups[index];
            var group = state.Group(call, index, key.Value, values);
            if (result is null)
            {
                yield return (call, group);
            }
            else
            {
                var projection = Callback(result, call, state, Restore(state, key), (call, group));
                yield return (projection, state.Element(call));
            }
        }
    }

    private List<(Element Key, List<Origins?> Values)> CollectGroups(Stage stage, PageState state, IEnumerable<Element> source)
    {
        var groups = new List<(Element Key, List<Origins?> Values)>();
        var indices = new Dictionary<object, int>();
        var call = stage.Call;
        var selector = GroupSelector(call, state, "elementSelector");
        foreach (var element in source)
        {
            var item = Restore(state, element);
            var expression = Callback(stage.Predicate!, call, state, item);
            var key = SelectorKey(stage.Predicate!, expression, item);
            var identity = key?.ConstantValue is { HasValue: true } literal
                ? DistinctKey(call, literal.Value, state) ?? call : new object();
            if (!indices.TryGetValue(identity, out var index))
            {
                index = groups.Count;
                indices.Add(identity, index);
                groups.Add(((key, state.Element(call)), []));
            }

            if (selector is not null)
            {
                Callback(selector, call, state, Restore(state, element));
            }

            groups[index].Values.Add(selector is null ? element.Value : state.Element(call));
        }

        return groups;
    }

    private static object? GroupSelector(IInvocationOperation call, PageState state, string name)
    {
        var selector = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == name)?.Value;
        return selector is null ? null : PageDelegates.Callback(state.Element(selector), selector);
    }
}
