using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed class PageInput(IArgumentOperation argument, CancellationToken cancellationToken)
{
    internal bool IsForwarded(ControlFlowGraph graph, IMethodSymbol caller, INamedTypeSymbol? query)
    {
        var flow = new PageFlow(FindBody(graph, caller));
        return flow.Traverse(new PageState(Parameters(caller), argument.Parameter!.Type, query), CheckBlock);
    }

    internal static IEnumerable<IParameterSymbol> Parameters(IMethodSymbol method)
    {
        if (!method.IsStatic && method.MethodKind is MethodKind.LocalFunction or MethodKind.AnonymousFunction
            && method.ContainingSymbol is IMethodSymbol outer)
        {
            return method.Parameters.Concat(Parameters(outer));
        }

        return method.Parameters;
    }

    private ControlFlowGraph FindBody(ControlFlowGraph graph, IMethodSymbol method)
    {
        if (method.MethodKind is not (MethodKind.AnonymousFunction or MethodKind.LocalFunction))
        {
            return graph;
        }

        var parent = method.ContainingSymbol is IMethodSymbol outer ? FindBody(graph, outer) : graph;
        if (method.MethodKind == MethodKind.LocalFunction)
        {
            return parent.GetLocalFunctionControlFlowGraph(method, cancellationToken);
        }

        var lambda = parent.Blocks.SelectMany(Operations).SelectMany(operation => operation.DescendantsAndSelf())
            .OfType<IFlowAnonymousFunctionOperation>()
            .First(item => SymbolEqualityComparer.Default.Equals(item.Symbol, method));
        return parent.GetAnonymousFunctionControlFlowGraph(lambda, cancellationToken);
    }

    private bool CheckBlock(BasicBlock block, PageState state)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Operations(block).All(operation => Check(operation, state));
    }

    private bool Check(IOperation operation, PageState state)
    {
        if (operation.ChildOperations.Any(child => !Check(child, state)))
        {
            return false;
        }

        if (operation is IArgumentOperation current && current.Syntax.Span == argument.Syntax.Span
            && SymbolEqualityComparer.Default.Equals(current.Parameter, argument.Parameter))
        {
            return state.IsInput(current.Value);
        }

        state.Track(operation);
        return true;
    }

    private static IEnumerable<IOperation> Operations(BasicBlock block)
    {
        return block.BranchValue is { } branch ? block.Operations.Add(branch) : block.Operations;
    }
}
