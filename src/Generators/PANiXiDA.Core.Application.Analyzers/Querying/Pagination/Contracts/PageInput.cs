using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;

internal sealed class PageInput(IArgumentOperation argument, PaginationContracts contracts, CancellationToken cancellationToken)
{
    internal bool IsForwarded(ControlFlowGraph graph, IMethodSymbol caller, INamedTypeSymbol? query)
    {
        var initial = new PageState(Parameters(caller), argument.Parameter!.Type, query, contracts);
        var (body, state) = FindBody(graph, caller, initial);
        var calls = new PageCalls(body, cancellationToken);
        return new PageFlow(body).Traverse(state, (block, current) => CheckBlock(block, current, calls));
    }

    internal static IEnumerable<IParameterSymbol> Parameters(IMethodSymbol method)
    {
        var inputs = method.Parameters.Where(parameter => parameter.RefKind != RefKind.Out);
        if (!method.IsStatic && method.MethodKind is MethodKind.LocalFunction or MethodKind.AnonymousFunction
            && method.ContainingSymbol is IMethodSymbol outer)
        {
            return inputs.Concat(Parameters(outer));
        }

        return inputs;
    }

    private (ControlFlowGraph Body, PageState State) FindBody(ControlFlowGraph graph, IMethodSymbol method, PageState initial)
    {
        if (method.MethodKind is not (MethodKind.AnonymousFunction or MethodKind.LocalFunction))
        {
            return (graph, initial);
        }

        var (parent, state) = method.ContainingSymbol is IMethodSymbol outer ? FindBody(graph, outer, initial) : (graph, initial);
        var closure = new PageCapture(method, cancellationToken).AtReferences(parent, state);
        if (method.MethodKind == MethodKind.LocalFunction)
        {
            return (parent.GetLocalFunctionControlFlowGraph(method, cancellationToken), closure);
        }

        var lambda = parent.Blocks.SelectMany(Operations).SelectMany(operation => operation.DescendantsAndSelf())
            .OfType<IFlowAnonymousFunctionOperation>()
            .First(item => SymbolEqualityComparer.Default.Equals(item.Symbol, method));
        return (parent.GetAnonymousFunctionControlFlowGraph(lambda, cancellationToken), closure);
    }

    private bool CheckBlock(BasicBlock block, PageState state, PageCalls calls)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Operations(block).All(operation => Check(operation, state, calls));
    }

    private bool Check(IOperation operation, PageState state, PageCalls calls)
    {
        if (operation.ChildOperations.Any(child => !Check(child, state, calls)))
        {
            return false;
        }

        if (operation is IArgumentOperation current && current.Syntax.Span == argument.Syntax.Span
            && SymbolEqualityComparer.Default.Equals(current.Parameter, argument.Parameter))
        {
            return state.IsInput(current.Value);
        }

        state.Track(operation, calls);
        return true;
    }

    internal static IEnumerable<IOperation> Operations(BasicBlock block)
    {
        return block.BranchValue is { } branch ? block.Operations.Add(branch) : block.Operations;
    }
}
