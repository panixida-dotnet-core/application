using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Async;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    internal void Await(IOperation operation, IOperation? task, PageState state)
    {
        var origin = state.Element(task);
        if (PageTaskBatch.IsBatch(origin))
        {
            var values = state.Elements(origin).Select(value => CompleteTask(value, state)).ToArray();
            state.AggregateResult(operation, values);
        }
        else
        {
            state.RecordValue(operation, CompleteTask(origin, state));
        }
    }

    private ImmutableHashSet<object>? CompleteTask(ImmutableHashSet<object>? task, PageState state)
    {
        PageState? completed = null;
        var outcomes = new List<(PageIteration Step, ImmutableHashSet<object>? Value)>();
        foreach (var step in state.Pending(task))
        {
            var result = step.Consumption == PageConsumption.Cached
                ? state.Copy()
                : ResumeTask(step, state);
            if (step.Consumption == PageConsumption.Resume)
            {
                result.SetCurrent([(step, result.Yielded?.Value, result.Element(result.Yielded?.Value))]);
            }
            else if (step.Consumption != PageConsumption.ResumeDispose)
            {
                outcomes.Add((step, CompletedValue(step, result)));
            }

            Collect(ref completed, result);
        }

        return completed is null ? task : state.FinishAwait(completed, outcomes);
    }

    private PageState ResumeTask(PageIteration step, PageState state)
    {
        var closure = (step.TaskContext as (object?, IMethodSymbol, IInvocationOperation?)?)?.Item3;
        var result = Run(step.Method, step.Factory, state.OpenClosure(step.Method, closure), step);
        result.CloseClosure(step.Method, closure);
        return result;
    }

    private ImmutableHashSet<object>? CompletedValue(PageIteration step, PageState result)
    {
        var value = result.AwaitResult(step);
        if (!result.UnwrapsTask(step))
        {
            return value;
        }

        if (!completing.Add(step.TaskFrame))
        {
            return null;
        }

        try
        {
            return CompleteTask(value, result);
        }
        finally
        {
            completing.Remove(step.TaskFrame);
        }
    }
}
