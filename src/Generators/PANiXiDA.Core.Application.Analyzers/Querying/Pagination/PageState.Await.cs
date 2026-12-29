using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using PendingCall = (Microsoft.CodeAnalysis.IMethodSymbol Method, Microsoft.CodeAnalysis.Operations.IInvocationOperation Factory);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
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
            IPropertyReferenceOperation property => property.Property.Name == nameof(Task.CompletedTask),
            IInvocationOperation invocation => contracts.IsFromResult(invocation.TargetMethod),
            _ => false
        };
    }

    internal IEnumerable<PageIteration> Pending(IAwaitOperation awaited)
    {
        var value = Origin(awaited.Operation) ?? Origins.Empty;
        foreach (var (method, factory) in value.OfType<PendingCall>())
        {
            foreach (var (block, offset) in frames[(factory, method)].OfType<(int, int)>())
            {
                yield return new PageIteration(method, factory, factory, block, offset, false);
            }
        }
    }

    internal void FinishAwait(IAwaitOperation operation, PageIteration step, PageState result)
    {
        results[operation] = result.ReadSlot(step.Factory.TargetMethod);
        result.symbols.Remove(step.Factory.TargetMethod);
        result.frames[(step.Factory, step.Method)] = Origins.Empty;
        Resume(result);
    }
}
