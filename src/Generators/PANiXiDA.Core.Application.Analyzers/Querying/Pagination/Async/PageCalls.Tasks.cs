using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Async;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

using Scheduled = (object? Context, object Callback);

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

        if (completed is null)
        {
            return task;
        }

        if (PageState.HasCompletedInput(task!))
        {
            completed.Merge(state);
        }

        return state.FinishAwait(completed, outcomes);
    }

    private PageState ResumeTask(PageIteration step, PageState state)
    {
        if (step.TaskContext is not Scheduled scheduled)
        {
            return Run(step.Method, step.Factory, state, step);
        }

        var result = state;
        foreach (var (method, factory, receiver) in PageDelegates.InvocationTargets(scheduled.Callback))
        {
            var invocation = new PageIteration((method, step.Factory, step.TaskContext), (0, 0), PageConsumption.Complete);
            result = Run(method, step.Factory, result.OpenClosure(method, factory), invocation, receiver);
            result.CloseClosure(method, factory);
        }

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
