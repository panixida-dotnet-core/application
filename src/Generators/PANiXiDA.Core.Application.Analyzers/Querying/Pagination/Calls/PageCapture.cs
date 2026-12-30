using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed class PageCapture(IMethodSymbol function, CancellationToken cancellationToken)
{
    private PageState? declared;
    private PageState? captured;

    internal PageState AtReferences(ControlFlowGraph graph, PageState initial)
    {
        var calls = new PageCalls(graph, cancellationToken, this);
        new PageFlow(graph).Traverse(initial, (block, state) => Visit(block, state, calls));
        var closure = captured ?? declared ?? initial;
        closure.InitializeNestedInputs(function);
        return closure;
    }

    internal void Enter(IMethodSymbol target, PageState state)
    {
        if (SymbolEqualityComparer.Default.Equals(target, function))
        {
            captured = Collect(captured, state);
        }
    }

    private bool Visit(BasicBlock block, PageState state, PageCalls calls)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var operation in PageInput.Operations(block))
        {
            Track(operation, state, calls);
        }

        if (block.FallThroughSuccessor is { Semantics: ControlFlowBranchSemantics.Return }
            && state.References(block.BranchValue, function))
        {
            captured = Collect(captured, state);
        }

        return true;
    }

    private void Track(IOperation operation, PageState state, PageCalls calls)
    {
        foreach (var child in operation.ChildOperations)
        {
            Track(child, state, calls);
        }

        if (operation is IFlowAnonymousFunctionOperation or IMethodReferenceOperation && state.References(operation, function))
        {
            declared = Collect(declared, state);
        }

        if (operation is IArgumentOperation argument && state.References(argument.Value, function)
            && (argument.Parent is not IInvocationOperation invocation || !PageState.IsDeferredOperator(invocation.TargetMethod)))
        {
            captured = Collect(captured, state);
        }

        state.Track(operation, calls);
    }

    private static PageState Collect(PageState? previous, PageState state)
    {
        if (previous is null)
        {
            return state.Capture();
        }

        previous.Merge(state);
        return previous;
    }
}
