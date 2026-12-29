using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private void Extremum(PageIteration[] steps, PageState state)
    {
        var step = steps[0];
        var call = step.Cursor;
        var minimum = call.TargetMethod.Name is nameof(Enumerable.Min) or PageIteration.MinBy;
        var byKey = call.TargetMethod.Name is PageIteration.MinBy or PageIteration.MaxBy;
        var comparer = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == "comparer")?.Value;
        Element? selected = null;
        Element key = default;
        foreach (var element in Compose(steps, state))
        {
            var candidate = ExtremumKey(step, state, element);
            if (candidate.Item?.ConstantValue is { HasValue: true, Value: null })
            {
                continue;
            }

            var comparison = selected is null ? null : CompareKeys(call, state, comparer, candidate, key);
            var value = byKey ? element : candidate;
            if (selected is null || IsBetter(comparison, minimum))
            {
                selected = value;
                key = candidate;
            }
            else if (comparison is null)
            {
                selected = (call, PageState.MergeValues([selected.Value.Value, value.Value]));
                key = default;
            }
        }

        state.Select(call, selected?.Value);
    }

    private static bool IsBetter(int? comparison, bool minimum)
    {
        return minimum ? comparison < 0 : comparison > 0;
    }

    private Element ExtremumKey(PageIteration step, PageState state, Element element)
    {
        if (step.Predicate is null)
        {
            return element;
        }

        var projected = Callback(step.Predicate, step.Cursor, state, Restore(state, element));
        return (projected, state.Element(step.Cursor));
    }

    private int? CompareKeys(IInvocationOperation call, PageState state, IOperation? comparer, Element candidate, Element key)
    {
        if (comparer is not null)
        {
            var callback = PageDelegates.Callback(state.Element(comparer), comparer);
            var expression = Callback(callback, call, state, Restore(state, candidate), key);
            return expression?.ConstantValue.Value as int?;
        }

        var right = key.Item?.ConstantValue.Value;
        if (candidate.Item?.ConstantValue.Value is IComparable left && left.GetType() == right?.GetType())
        {
            return left.CompareTo(right);
        }

        return null;
    }
}
