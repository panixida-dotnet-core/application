using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using PendingCall = (Microsoft.CodeAnalysis.IMethodSymbol Method, Microsoft.CodeAnalysis.Operations.IInvocationOperation Factory);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private readonly HashSet<IInvocationOperation> completedCalls = [];
    private bool pendingWork;
    internal bool ReturnsCompletedTask { get; set; }
    private readonly HashSet<ISymbol> completedTasks = new(SymbolEqualityComparer.Default);

    private void Assign(ISimpleAssignmentOperation assignment)
    {
        var ready = Completed(assignment.Value);
        Write(assignment.Target, Origin(assignment.Value), assignment.IsRef);
        if (ready && Slot(assignment.Target) is { } target)
        {
            completedTasks.Add(target);
        }
    }

    internal bool PauseAt(IOperation operation, IMethodSymbol function, IInvocationOperation call, BasicBlock block, int index)
    {
        if (operation is not IAwaitOperation awaited || Completed(awaited.Operation))
        {
            return false;
        }

        pendingWork = true;
        Suspended = true;
        symbols[call.TargetMethod] = Origins.Empty.Add(new PendingCall(function, call));
        SaveFrame(function, call, block.Ordinal, index);
        return true;
    }

    private bool Completed(IOperation value)
    {
        return value switch
        {
            IPropertyReferenceOperation property => contracts.IsCompletedTask(property.Property),
            IInvocationOperation { TargetMethod.Name: nameof(Task.ConfigureAwait) } configured
                when contracts.IsAwaitable(configured.TargetMethod.ContainingType) => Completed(configured.Instance!),
            IInvocationOperation invocation => completedCalls.Contains(invocation) || contracts.IsFromResult(invocation.TargetMethod),
            _ => Slot(value) is { } slot && completedTasks.Contains(slot)
        };
    }

    internal IEnumerable<Origins?> AwaitedValues(Origins? task) => tuples.Elements(task);

    internal void AggregateResult(IOperation operation, IEnumerable<Origins?> values)
    {
        results[operation] = Allocate(operation, values);
    }

    internal IEnumerable<PageIteration> Pending(Origins? task)
    {
        var value = task ?? Origins.Empty;
        foreach (var (method, factory) in value.OfType<PendingCall>())
        {
            var pending = frames[(factory, method)];
            if (pending.IsEmpty)
            {
                yield return new PageIteration(method, factory, factory, (0, 0), PageConsumption.Cached);
            }

            foreach (var (block, offset) in pending.OfType<(int, int)>())
            {
                yield return new PageIteration(method, factory, factory, (block, offset), PageConsumption.Complete);
            }
        }
    }

    internal Origins? AwaitResult(PageIteration step)
    {
        if (step.Consumption == PageConsumption.Cached)
        {
            frames.TryGetValue((step.Factory, step.Method.ReturnType), out var completed);
            return completed;
        }

        var value = ReadSlot(step.Factory.TargetMethod);
        symbols.Remove(step.Factory.TargetMethod);
        return value;
    }

    internal Origins? FinishAwait(PageState result, List<(PageIteration Step, Origins? Value)> outcomes)
    {
        foreach (var (step, value) in outcomes)
        {
            Set(result.frames, (step.Factory, step.Method.ReturnType), value);
            result.frames[(step.Factory, step.Method)] = Origins.Empty;
        }

        Resume(result);
        return MergeValues(outcomes.Select(outcome => outcome.Value));
    }
}
