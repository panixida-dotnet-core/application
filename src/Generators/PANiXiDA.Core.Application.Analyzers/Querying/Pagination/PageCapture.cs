using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed class PageCapture(IMethodSymbol function, CancellationToken cancellationToken)
{
    private PageState? captured;

    internal PageState AtReferences(ControlFlowGraph graph, PageState initial)
    {
        new PageFlow(graph).Traverse(initial, Visit);
        return captured ?? initial;
    }

    private bool Visit(BasicBlock block, PageState state)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var operation in PageInput.Operations(block))
        {
            Track(operation, state);
        }

        return true;
    }

    private void Track(IOperation operation, PageState state)
    {
        foreach (var child in operation.ChildOperations)
        {
            Track(child, state);
        }

        var target = operation switch
        {
            IFlowAnonymousFunctionOperation lambda => lambda.Symbol,
            IInvocationOperation invocation => invocation.TargetMethod,
            IMethodReferenceOperation reference => reference.Method,
            _ => null
        };
        if (SymbolEqualityComparer.Default.Equals(target, function))
        {
            if (captured is null)
            {
                captured = state.Capture();
            }
            else
            {
                captured.Merge(state);
            }
        }

        state.Track(operation);
    }
}
