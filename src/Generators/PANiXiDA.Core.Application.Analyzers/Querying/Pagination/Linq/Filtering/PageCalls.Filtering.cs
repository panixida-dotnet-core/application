using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq;

using Positions = System.Collections.Generic.Dictionary<(Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Key), int>;
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Predicate, int? Count, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private static bool? UseFallback(IInvocationOperation call, Positions counts)
    {
        if (!counts.TryGetValue((call, null), out var seen))
        {
            return true;
        }

        return seen > 0 ? false : null;
    }

    private bool? ApplyFilter(object? predicate, IInvocationOperation call, int? count, PageState state, ref IOperation? item,
        Positions counts, ref bool exhausted)
    {
        if (predicate is PageSet operand)
        {
            return Include(operand, call, item, state, counts);
        }

        if (predicate is not null)
        {
            return ApplyStage(predicate, call, state, ref item, counts);
        }

        if (count.HasValue)
        {
            return PageIteration.WithinLimit(call, count.Value, counts, state.MaySkip, ref exhausted);
        }

        return call.TargetMethod.Name == nameof(Enumerable.Take) ? true : null;
    }

    private bool? Filter(IEnumerable<Stage> stages, PageState state, ref IOperation? item, Positions counts, out bool exhausted)
    {
        PageState? rejected = null;
        var result = EvaluateStages(stages, state, ref item, counts, out exhausted, ref rejected);
        if (rejected is not null)
        {
            state.Merge(rejected);
        }

        return result;
    }

    private bool? EvaluateStages(IEnumerable<Stage> stages, PageState state, ref IOperation? item, Positions counts, out bool exhausted,
        ref PageState? rejected)
    {
        exhausted = false;
        foreach (var (call, predicate, count, _) in stages)
        {
            bool? result;
            if (call.TargetMethod.Name is nameof(Enumerable.Distinct) or LinqMethods.DistinctBy)
            {
                var key = predicate is null ? item : SelectorKey(predicate, Callback(predicate, call, state, item), item);
                result = !Duplicate(call, key, counts, state);
            }
            else
            {
                result = call.TargetMethod.Name == nameof(Enumerable.OfType)
                    ? state.MatchesType(item, call.TargetMethod.TypeArguments[0])
                    : ApplyFilter(predicate, call, count, state, ref item, counts, ref exhausted);
            }

            if (result == false)
            {
                exhausted |= call.TargetMethod.Name == nameof(Enumerable.TakeWhile);
                return false;
            }

            if (result is null)
            {
                Collect(ref rejected, state.Copy());
            }
        }

        return rejected is null ? true : null;
    }

    private PageState Buffer(PageIteration step, PageState state, PageIteration[] steps, List<(PageIteration Step, IOperation? Item, ImmutableHashSet<object>? Value)> elements)
    {
        if (state.Exhausted(step))
        {
            return state;
        }

        var inputs = steps.Where(input => input.Buffer == step.Buffer).ToArray();
        var last = step.Stages.Last(stage => PageIteration.Buffers(stage.Call));
        PageState? result = null;
        foreach (var branch in SequenceBranches(inputs, state))
        {
            branch.Buffer(step, [.. Compose(inputs, branch, last.Call).Select(item => (item, branch.MaySkip))], inputs);
            Collect(ref result, ReadBuffer(step, branch, elements));
        }

        return result!;
    }
}
