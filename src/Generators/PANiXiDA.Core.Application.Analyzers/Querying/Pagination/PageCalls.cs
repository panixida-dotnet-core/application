using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls(ControlFlowGraph graph, CancellationToken cancellationToken, PageCapture? capture = null)
{
    private readonly HashSet<IMethodSymbol> active = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<IMethodSymbol, ControlFlowGraph> functions = new(SymbolEqualityComparer.Default);

    internal bool Apply(IInvocationOperation call, PageState state)
    {
        if (call.TargetMethod.MethodKind is not (MethodKind.LocalFunction or MethodKind.DelegateInvoke))
        {
            PageState? advanced = null;
            foreach (var step in state.Enumerated(call))
            {
                Collect(ref advanced, Run(step.Method, step.Factory, state, step));
            }

            if (advanced is not null)
            {
                state.Complete(call, advanced);
            }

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

    private PageState Run(IMethodSymbol function, IInvocationOperation call, PageState state, PageIteration? step = null,
        ImmutableHashSet<object>? receiver = null)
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

        if (!functions.TryGetValue(function, out var body) || !active.Add(function))
        {
            var fallback = state.Copy();
            fallback.InvalidateArguments(call.Arguments);
            state.RecordException(fallback);
            fallback.ReturnFromMethod(call, receiver);
            return fallback;
        }

        var initial = step is null ? state.Enter(function, call) : state.ResumeIterator(step);
        if (step is null && IsIterator(body))
        {
            active.Remove(function);
            initial.Defer(function, call);
            return initial;
        }

        capture?.Enter(function, initial);
        var result = step is { Disposing: true }
            ? DisposeIterator(body, initial, step)
            : Execute(body, initial, state, call, step);
        result.BindClosure(function, call);
        active.Remove(function);
        return result;
    }

    private PageState Execute(ControlFlowGraph body, PageState initial, PageState caller, IInvocationOperation call, PageIteration? step)
    {
        PageState? exit = null;
        var offset = step?.Offset ?? 0;
        new PageFlow(body, step?.Block ?? 0).Traverse(initial, (block, current) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var index = offset;
            offset = 0;
            foreach (var operation in PageInput.Operations(block).Skip(index))
            {
                Track(operation, current);
                index++;
                if (step is { Advance: true } && operation.Kind == OperationKind.YieldReturn)
                {
                    current.Suspend(step, block, index);
                    Collect(ref exit, current);
                    return true;
                }
            }

            if (block.FallThroughSuccessor is { Semantics: ControlFlowBranchSemantics.Return })
            {
                current.Return(call, block.BranchValue!);
            }

            if (block.Kind == BasicBlockKind.Exit)
            {
                if (step is { Advance: true })
                {
                    current.Suspend(step, block, 0);
                }

                Collect(ref exit, current);
            }

            return true;
        }, caller);

        return exit ?? caller.Copy();
    }

    private static bool IsIterator(ControlFlowGraph body)
    {
        var declaration = body.OriginalOperation.Syntax;
        return declaration.DescendantNodes(node => node == declaration || node is not LocalFunctionStatementSyntax)
            .OfType<YieldStatementSyntax>().Any();
    }

    private void Track(IOperation operation, PageState state)
    {
        foreach (var child in operation.ChildOperations)
        {
            Track(child, state);
        }

        state.Track(operation, this);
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
