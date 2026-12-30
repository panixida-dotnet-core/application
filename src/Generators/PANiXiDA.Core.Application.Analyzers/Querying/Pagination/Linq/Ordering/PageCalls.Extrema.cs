using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private void Extremum(PageIteration[] steps, PageState state)
    {
        var step = steps[0];
        var call = step.Cursor;
        var minimum = call.TargetMethod.Name is nameof(Enumerable.Min) or LinqMethods.MinBy;
        var byKey = call.TargetMethod.Name is LinqMethods.MinBy or LinqMethods.MaxBy;
        var comparer = CustomComparer(call);
        Element? selected = null;
        Element? first = null;
        Element key = default;
        var mayBeEmpty = true;
        var seekingFirst = true;
        foreach (var element in Compose(steps, state))
        {
            if (seekingFirst)
            {
                first = MergeFirst(first, element);
                seekingFirst = state.MaySkip;
            }

            var candidate = ExtremumKey(step, state, element);
            if (candidate.Item?.ConstantValue is { HasValue: true, Value: null })
            {
                continue;
            }

            var value = byKey ? element : candidate;
            if (selected is null)
            {
                selected = value;
                key = candidate;
            }
            else
            {
                var comparison = CompareKeys(call, state, comparer, candidate, key, mayBeEmpty);
                var better = IsBetter(comparison, minimum);
                (selected, key) = ChooseExtremum((selected.Value, key), (value, candidate), better, state.MaySkip, mayBeEmpty || comparison is null);
            }

            mayBeEmpty &= state.MaySkip;
        }

        if (byKey)
        {
            selected ??= first;
        }

        state.Select(call, selected?.Value);
    }

    private static Element MergeFirst(Element? first, Element element)
    {
        return first is null ? element : (null, PageState.MergeValues([first.Value.Value, element.Value]));
    }

    private static (Element Value, Element Key) ChooseExtremum((Element Value, Element Key) current, (Element Value, Element Key) candidate,
        bool better, bool optional, bool uncertain)
    {
        if (better && !optional)
        {
            return candidate;
        }

        if (better || uncertain)
        {
            return ((null, PageState.MergeValues([current.Value.Value, candidate.Value.Value])), default);
        }

        return current;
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

    private int? CompareKeys(IInvocationOperation call, PageState state, IOperation? comparer, Element candidate, Element key, bool mayBeEmpty)
    {
        if (comparer is not null)
        {
            var skipped = mayBeEmpty ? state.Copy() : null;
            var callback = PageDelegates.Callback(state.Element(comparer), comparer);
            var expression = Callback(callback, call, state, Restore(state, candidate), key);
            if (skipped is not null)
            {
                state.Merge(skipped);
            }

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
