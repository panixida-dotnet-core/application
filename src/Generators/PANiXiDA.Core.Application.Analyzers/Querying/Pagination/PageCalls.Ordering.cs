using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Group = (int[] Indices, bool Uncertain);
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Predicate, int? Count, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private IEnumerable<Element> Order(Stage stage, IEnumerable<Stage> secondary, PageState state, List<Element> elements)
    {
        if (stage.Predicate is null)
        {
            elements.Reverse();
            return elements;
        }

        Group[] groups = [([.. Enumerable.Range(0, elements.Count)], false)];
        foreach (var level in secondary.Prepend(stage))
        {
            var keys = Keys(level, state, elements);
            var descending = level.Call.TargetMethod.Name is nameof(Enumerable.OrderByDescending) or nameof(Enumerable.ThenByDescending);
            groups = [.. groups.SelectMany(group => Partition(group, descending, keys))];
        }

        return groups.SelectMany(group => Results(group, elements, stage));
    }

    private static IEnumerable<Group> Partition(Group group, bool descending, Optional<object?>[] keys)
    {
        if (group.Uncertain || group.Indices.Any(index => !keys[index].HasValue))
        {
            return [(group.Indices, true)];
        }

        var buckets = group.Indices.GroupBy(index => keys[index].Value);
        var ordered = descending ? buckets.OrderByDescending(bucket => bucket.Key) : buckets.OrderBy(bucket => bucket.Key);
        return ordered.Select(bucket => (bucket.ToArray(), false));
    }

    private static IEnumerable<Element> Results(Group group, List<Element> elements, Stage stage)
    {
        var items = group.Indices.Select(index => elements[index]);
        if (!group.Uncertain)
        {
            return items;
        }

        var value = PageState.MergeValues(items.Select(element => element.Value));
        return Enumerable.Repeat<Element>((stage.Call, value), group.Indices.Length);
    }

    private Optional<object?>[] Keys(Stage stage, PageState state, List<Element> elements)
    {
        var keys = new List<Optional<object?>>();
        foreach (var element in elements)
        {
            var expression = Callback(stage.Predicate!, stage.Call, state, Restore(state, element));
            var key = expression is IParameterReferenceOperation ? element.Item : expression;
            keys.Add(key?.ConstantValue ?? default);
        }

        return [.. keys];
    }
}
