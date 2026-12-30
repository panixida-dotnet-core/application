using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Collections;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Group = (int[] Indices, bool Uncertain);
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Predicate, int? Count, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private IEnumerable<(Element Item, bool Optional)> Order(Stage stage, IEnumerable<Stage> secondary, PageState state,
        List<(Element Item, bool Optional)> buffer)
    {
        if (stage.Call.TargetMethod.Name == nameof(Enumerable.Reverse))
        {
            buffer.Reverse();
            return buffer;
        }

        Group[] groups = [([.. Enumerable.Range(0, buffer.Count)], false)];
        foreach (var level in secondary.Prepend(stage))
        {
            var projected = Keys(level, state, buffer);
            var keys = projected.Select(element => element.Item.Item?.ConstantValue ?? default).ToArray();
            var descending = level.Call.TargetMethod.Name is LinqMethods.OrderDescending or nameof(Enumerable.OrderByDescending)
                or nameof(Enumerable.ThenByDescending);
            var reverse = ReverseComparison(level.Call, state, projected, groups);
            groups = [.. groups.SelectMany(group => Partition(group, descending ^ reverse, keys))];
        }

        return groups.SelectMany(group => Results(group, buffer, stage));
    }

    private static IOperation? CustomComparer(IInvocationOperation call)
    {
        var comparer = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == ParameterNames.Comparer)?.Value;
        if (comparer is null || comparer.ConstantValue is { HasValue: true, Value: null })
        {
            return null;
        }

        while (comparer is IConversionOperation conversion)
        {
            comparer = conversion.Operand;
        }

        if (comparer is IPropertyReferenceOperation { Property.Name: nameof(Comparer<>.Default) } property
            && property.Property.ContainingType.MetadataName == typeof(Comparer<>).Name)
        {
            return null;
        }

        return comparer;
    }

    private bool? ReverseComparison(IInvocationOperation call, PageState state, List<(Element Item, bool Optional)> elements, Group[] groups)
    {
        var comparer = CustomComparer(call);
        if (comparer is null)
        {
            return false;
        }

        var origin = state.Element(comparer);
        foreach (var (indices, uncertain) in groups.Where(group => group.Indices.Length > 1))
        {
            var skipped = uncertain || indices.Count(index => !elements[index].Optional) < SequenceStorage.ComparisonSize ? state.Copy() : null;
            CompareItems(call, state, comparer, [.. indices.Select(index => elements[index].Item)]);
            if (skipped is not null)
            {
                state.Merge(skipped);
            }
        }

        var targets = PageDelegates.Targets(origin).SelectMany(list => list).ToArray();
        return targets.Length == 1 ? ReverseComparison(targets[0].Method) : null;
    }

    private bool? ReverseComparison(IMethodSymbol method)
    {
        EnsureIndex();
        if (!functions.TryGetValue(method, out var body))
        {
            return null;
        }

        var calls = body.Blocks.Select(block => block.BranchValue).OfType<IInvocationOperation>().ToArray();
        if (calls.Length != 1 || calls[0].TargetMethod.Name != nameof(IComparable.CompareTo))
        {
            return null;
        }

        var comparison = calls[0];
        var instance = comparison.Instance as IParameterReferenceOperation;
        var argument = comparison.Arguments.Select(value => value.Value).FirstOrDefault() as IParameterReferenceOperation;
        var parameters = method.Parameters;
        var symbols = SymbolEqualityComparer.Default;
        if (symbols.Equals(instance?.Parameter, parameters[0]) && symbols.Equals(argument?.Parameter, parameters[1]))
        {
            return false;
        }

        if (symbols.Equals(instance?.Parameter, parameters[1]) && symbols.Equals(argument?.Parameter, parameters[0]))
        {
            return true;
        }

        return null;
    }

    private static IEnumerable<Group> Partition(Group group, bool? descending, Optional<object?>[] keys)
    {
        if (descending is null || group.Uncertain || group.Indices.Any(index => !keys[index].HasValue))
        {
            return [(group.Indices, true)];
        }

        var buckets = group.Indices.GroupBy(index => keys[index].Value);
        var ordered = descending.Value ? buckets.OrderByDescending(bucket => bucket.Key) : buckets.OrderBy(bucket => bucket.Key);
        return ordered.Select(bucket => (bucket.ToArray(), false));
    }

    private static IEnumerable<(Element Item, bool Optional)> Results(Group group, List<(Element Item, bool Optional)> elements, Stage stage)
    {
        var items = group.Indices.Select(index => elements[index]);
        if (!group.Uncertain)
        {
            return items;
        }

        var value = PageState.MergeValues(items.Select(element => element.Item.Value));
        var optional = items.Any(element => element.Optional);
        return Enumerable.Repeat<(Element, bool)>(((stage.Call, value), optional), group.Indices.Length);
    }

    private static IOperation? SelectorKey(object selector, IOperation? expression, IOperation? element)
    {
        return expression is IParameterReferenceOperation parameter && PageDelegates.InvocationList(selector).Any(target =>
            SymbolEqualityComparer.Default.Equals(target.Method.OriginalDefinition, parameter.Parameter.ContainingSymbol))
            ? element : expression;
    }

    private List<(Element Item, bool Optional)> Keys(Stage stage, PageState state, List<(Element Item, bool Optional)> elements)
    {
        if (stage.Predicate is null)
        {
            return elements;
        }

        var keys = new List<(Element Item, bool Optional)>();
        foreach (var element in elements.SelectMany(item => Replay(state, item.Item, item.Optional)))
        {
            var expression = Callback(stage.Predicate, stage.Call, state, Restore(state, element));
            var key = SelectorKey(stage.Predicate, expression, element.Item);
            keys.Add(((key, state.Element(stage.Call)), state.MaySkip));
        }

        return keys;
    }
}
