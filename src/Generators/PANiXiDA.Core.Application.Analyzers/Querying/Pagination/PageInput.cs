using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed class PageInput(IArgumentOperation argument, CancellationToken cancellationToken)
{
    internal bool IsForwarded(ControlFlowGraph graph, IMethodSymbol caller, INamedTypeSymbol? query)
    {
        var body = FindBody(graph, caller);
        var states = new PageState?[body.Blocks.Length];
        var pending = new Queue<BasicBlock>();
        var successors = body.Blocks.Where(block => block.IsReachable)
            .SelectMany(block => block.Predecessors)
            .ToLookup(edge => edge.Source.Ordinal, edge => edge.Destination!);
        states[0] = new PageState(caller, argument.Parameter!.Type, query);
        pending.Enqueue(body.Blocks[0]);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var block = pending.Dequeue();
            var state = states[block.Ordinal]!.Copy();
            if (!CheckBlock(block, state))
            {
                return false;
            }

            foreach (var next in successors[block.Ordinal])
            {
                if (states[next.Ordinal] is not { } existing)
                {
                    states[next.Ordinal] = state.Copy();
                    pending.Enqueue(next);
                }
                else if (existing.Merge(state))
                {
                    pending.Enqueue(next);
                }
            }
        }

        return true;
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
        return Operations(block).All(operation => Check(operation, state));
    }

    private bool Check(IOperation operation, PageState state)
    {
        foreach (var child in operation.ChildOperations)
        {
            if (!Check(child, state))
            {
                return false;
            }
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
