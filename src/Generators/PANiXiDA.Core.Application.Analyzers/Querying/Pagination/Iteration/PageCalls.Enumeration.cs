using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private void Enumerate(IInvocationOperation call, PageState state)
    {
        if (call.TargetMethod.Name == nameof(Enumerable.SequenceEqual) && call.TargetMethod.ContainingType.ToDisplayString() == typeof(Enumerable).FullName)
        {
            CompareSequences(call, state);
            return;
        }

        var steps = state.Enumerated(call).OrderBy(step => step.Order).ToArray();
        if (steps.Length == 0)
        {
            return;
        }

        if (steps[0].Consumption == PageConsumption.First)
        {
            Consume(steps, state);
            return;
        }

        foreach (var group in steps.GroupBy(step => step.Order))
        {
            PageState? advanced = null;
            var elements = new List<(PageIteration Step, IOperation? Item, ImmutableHashSet<object>? Value)>();
            foreach (var step in group)
            {
                Collect(ref advanced, MoveCursor(call, step, state, steps, elements));
            }

            state.Complete(call, advanced!);
            state.SetCurrent(elements);

            if (elements.Count > 0)
            {
                break;
            }
        }
    }
}
