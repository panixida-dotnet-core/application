using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private void ElementAt(PageIteration[] steps, PageState state)
    {
        var call = steps[0].Cursor;
        var argument = call.Arguments.First(item => item.Parameter!.Name == ParameterNames.Index).Value;
        var target = argument.ConstantValue.Value as int?;
        var elements = Compose(steps, state).Select(item => (item.Value, Optional: state.MaySkip));
        var reverse = false;
        if (argument is IUnaryOperation { Operand.ConstantValue.Value: int offset } && !argument.ConstantValue.HasValue)
        {
            reverse = true;
            target = offset - 1;
            elements = elements.Reverse();
        }

        if (target < 0)
        {
            state.Select(call, null);
            return;
        }

        if (target is not int index || !ProjectAt(steps, state, index, reverse))
        {
            SelectIndex(call, state, elements, target);
        }
    }

    private bool ProjectAt(PageIteration[] steps, PageState state, int index, bool reverse, Origins? fallback = null)
    {
        var step = steps[0];
        if (steps.Length != 1 || !HasCheapCount(step))
        {
            return false;
        }

        var site = step.ArraySource!.Value;
        var items = state.BufferedItems(site).ToArray();
        if (items.Any(item => item.Optional))
        {
            return false;
        }

        if (index >= items.Length && index < state.GeneratorLength(site))
        {
            index = items.Length - 1;
        }

        var source = items.Select(item => item.Item);
        var selected = (reverse ? source.Reverse() : source).Skip(index).Take(1);
        foreach (var stage in step.Pipeline)
        {
            selected = Transform(step, stage, state, selected);
        }

        state.Select(step.Cursor, items.Length > index ? selected.First().Value : fallback);
        return true;
    }

    private static void SelectIndex(IInvocationOperation call, PageState state, IEnumerable<(Origins? Value, bool Optional)> elements, int? target)
    {
        var candidates = new List<Origins?>();
        var earliest = 0;
        var latest = 0;
        PageState? stopped = null;
        foreach (var (value, optional) in elements)
        {
            if (latest >= target.GetValueOrDefault())
            {
                candidates.Add(value);
                if (optional || earliest != target)
                {
                    Collect(ref stopped, state.Copy());
                }
            }

            latest++;
            if (!optional && ++earliest > target)
            {
                break;
            }
        }

        if (stopped is not null)
        {
            state.Merge(stopped);
        }

        var mayMiss = call.TargetMethod.Name == nameof(Enumerable.ElementAtOrDefault) && earliest <= target.GetValueOrDefault(int.MaxValue);
        state.Select(call, candidates.Count == 0 || mayMiss ? null : PageState.MergeValues(candidates));
    }
}
