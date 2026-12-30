using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls(ControlFlowGraph graph, CancellationToken cancellationToken, PageCapture? capture = null)
{
    private static readonly Func<IOperation, IEnumerable<IOperation>> Evaluate = EvaluationOrder;
    private readonly HashSet<object> completing = [];
    private readonly HashSet<IMethodSymbol> active = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<IMethodSymbol, ControlFlowGraph> functions = new(SymbolEqualityComparer.Default);

    internal bool Apply(IInvocationOperation call, PageState state)
    {
        if (call.TargetMethod.MethodKind is not (MethodKind.LocalFunction or MethodKind.DelegateInvoke))
        {
            if (state.WaitsForCompletion(call))
            {
                Await(call, call.Instance, state);
            }

            Enumerate(call, state);
            return false;
        }

        PageState? result = null;
        foreach (var targets in state.Targets(call))
        {
            var exit = state;
            foreach (var (target, factory, receiver) in targets)
            {
                var function = target.OriginalDefinition;
                var closure = exit.OpenClosure(function, factory);
                exit = Run(function, call, closure, receiver: receiver);
                exit.CloseClosure(function, factory);
            }

            Collect(ref result, exit);
        }

        if (result is null)
        {
            return false;
        }

        if (state.Exceptional is null)
        {
            state.RecordException(state);
        }

        state.Complete(call, result);
        return true;
    }

    private static void Collect(ref PageState? result, PageState exit)
    {
        if (result is null)
        {
            result = exit;
        }
        else
        {
            result.Merge(exit);
        }
    }

    private void EnsureIndex()
    {
        if (functions.Count == 0)
        {
            var root = graph;
            while (root.Parent is { } parent)
            {
                root = parent;
            }

            Index(root);
        }
    }

    private void Index(ControlFlowGraph parent)
    {
        foreach (var method in parent.LocalFunctions)
        {
            var body = parent.GetLocalFunctionControlFlowGraph(method, cancellationToken);
            functions.Add(method, body);
            Index(body);
        }

        foreach (var lambda in parent.Blocks.SelectMany(PageInput.Operations)
            .SelectMany(operation => operation.DescendantsAndSelf()).OfType<IFlowAnonymousFunctionOperation>())
        {
            var body = parent.GetAnonymousFunctionControlFlowGraph(lambda, cancellationToken);
            functions.Add(lambda.Symbol, body);
            Index(body);
        }
    }
}
