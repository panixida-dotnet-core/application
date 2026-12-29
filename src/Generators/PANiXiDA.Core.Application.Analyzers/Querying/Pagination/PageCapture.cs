using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed class PageCapture(IMethodSymbol function, CancellationToken cancellationToken)
{
    private PageState? declared;
    private PageState? captured;

    internal PageState AtReferences(ControlFlowGraph graph, PageState initial)
    {
        var calls = new PageCalls(graph, cancellationToken);
        new PageFlow(graph).Traverse(initial, (block, state) => Visit(block, state, calls));
        return captured ?? declared ?? initial;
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

        if (IsExecution(operation, state))
        {
            captured = Collect(captured, state);
        }

        state.Track(operation, calls);
    }

    private bool IsExecution(IOperation operation, PageState state)
    {
        return operation switch
        {
            IInvocationOperation invocation => SymbolEqualityComparer.Default.Equals(invocation.TargetMethod, function)
                || state.References(invocation.Instance, function),
            IArgumentOperation argument => state.References(argument.Value, function),
            _ => false
        };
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
