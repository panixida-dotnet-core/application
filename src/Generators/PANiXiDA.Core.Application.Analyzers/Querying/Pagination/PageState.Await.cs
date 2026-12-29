using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using PendingCall = (Microsoft.CodeAnalysis.IMethodSymbol Method, Microsoft.CodeAnalysis.Operations.IInvocationOperation Factory);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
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
            IInvocationOperation invocation => contracts.IsFromResult(invocation.TargetMethod),
            _ => Slot(value) is { } slot && completedTasks.Contains(slot)
        };
    }

    internal IEnumerable<PageIteration> Pending(IAwaitOperation awaited)
    {
        var value = Origin(awaited.Operation) ?? Origins.Empty;
        foreach (var (method, factory) in value.OfType<PendingCall>())
        {
            var pending = frames[(factory, method)];
            if (pending.IsEmpty)
            {
                frames.TryGetValue((factory, method.ReturnType), out var completed);
                results[awaited] = completed;
            }

            foreach (var (block, offset) in pending.OfType<(int, int)>())
            {
                yield return new PageIteration(method, factory, factory, (block, offset), PageConsumption.Complete);
            }
        }
    }

    internal void FinishAwait(IAwaitOperation operation, PageIteration step, PageState result)
    {
        var returned = result.ReadSlot(step.Factory.TargetMethod);
        results[operation] = returned;
        Set(result.frames, (step.Factory, step.Method.ReturnType), returned);
        result.symbols.Remove(step.Factory.TargetMethod);
        result.frames[(step.Factory, step.Method)] = Origins.Empty;
        Resume(result);
    }
}
