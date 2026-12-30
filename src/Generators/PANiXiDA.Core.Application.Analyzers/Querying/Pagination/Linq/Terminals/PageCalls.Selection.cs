using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq.Sets;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private const string ValueParameter = "value";

    private PageState SelectResult(PageIteration[] steps, PageState caller, PageState state)
    {
        var step = steps[0];
        var call = step.Cursor;
        var fallback = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == ParameterNames.DefaultValue);
        var selected = caller.Element(fallback?.Value);
        if (call.TargetMethod.Name is nameof(Enumerable.Last) or nameof(Enumerable.LastOrDefault)
            && step.Predicate is null && ProjectAt(steps, state, 0, true, selected))
        {
            return state;
        }

        var hasSelection = call.TargetMethod.Name is nameof(Enumerable.FirstOrDefault) or nameof(Enumerable.LastOrDefault)
            or nameof(Enumerable.SingleOrDefault) or nameof(List<>.Find) or nameof(List<>.FindLast);
        var remaining = step.MatchLimit;
        var values = new List<(ImmutableHashSet<object>? Value, bool Optional)>();
        var bounded = HasVariableLimit(steps);
        PageState? possible = bounded ? state.Copy() : null;
        foreach (var element in TerminalItems(steps, state))
        {
            var match = TestTerminal(step, state, Restore(state, element));
            if (match != false)
            {
                selected = Choose(hasSelection, match is null || state.MaySkip, selected, element.Value);
                hasSelection = true;
                values.Add((element.Value, state.MaySkip || match is null));
            }

            if (match == true && !state.MaySkip && --remaining == 0)
            {
                break;
            }

            if (MayStop(step, bounded, match, state))
            {
                state.Select(call, selected);
                Collect(ref possible, state.Copy());
            }
        }

        StoreResult(state, call, values, selected);
        Collect(ref possible, state);
        return possible!;
    }

    private static bool HasVariableLimit(PageIteration[] steps)
    {
        return steps.Any(source => source.Stages.Any(stage =>
            stage.Count is null && stage.Call.TargetMethod.Name == nameof(Enumerable.Take) && !PageIteration.Slices(stage.Call)));
    }

    private static void StoreResult(PageState state, IInvocationOperation call, List<(ImmutableHashSet<object>? Value, bool Optional)> values,
        ImmutableHashSet<object>? selected)
    {
        if (call.TargetMethod.Name is nameof(Enumerable.ToArray) or nameof(Enumerable.ToList) or nameof(List<>.FindAll))
        {
            state.Materialize(call, values);
        }
        else
        {
            state.Select(call, selected);
        }
    }

    private static ImmutableHashSet<object>? Choose(bool hasSelection, bool uncertain, ImmutableHashSet<object>? previous, ImmutableHashSet<object>? current)
    {
        return hasSelection && uncertain ? PageState.MergeValues([previous, current]) : current;
    }

    private static bool MayStop(PageIteration step, bool bounded, bool? match, PageState state)
    {
        return bounded || step.ShortCircuit && (match is null || state.MaySkip);
    }

    private bool? TestTerminal(PageIteration step, PageState state, IOperation? item)
    {
        if (step.Cursor.TargetMethod.Name == nameof(Enumerable.Contains))
        {
            return Contains(step.Cursor, state, item);
        }

        var matched = step.Predicate is null ? true : Matches(step.Predicate, step.Cursor, state, item);
        return step.Cursor.TargetMethod.Name is nameof(Enumerable.All) or nameof(List<>.TrueForAll) ? !matched : matched;
    }

    private static bool? Contains(IInvocationOperation call, PageState state, IOperation? item)
    {
        var value = call.Arguments.First(argument => argument.Parameter!.Name == ValueParameter).Value;
        if (item?.ConstantValue is not { HasValue: true } element || !value.ConstantValue.HasValue)
        {
            return null;
        }

        return Equals(SequenceKeys.DistinctKey(call, element.Value, state), SequenceKeys.DistinctKey(call, value.ConstantValue.Value, state));
    }
}
