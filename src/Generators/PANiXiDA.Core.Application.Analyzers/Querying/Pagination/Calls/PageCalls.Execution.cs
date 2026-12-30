using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private PageState Run(IMethodSymbol function, IInvocationOperation call, PageState state, PageIteration? step = null,
        ImmutableHashSet<object>? receiver = null)
    {
        EnsureIndex();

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
        var result = step is { Consumption: PageConsumption.Dispose or PageConsumption.ResumeDispose }
            ? DisposeIterator(body, initial, step, disposal: call)
            : Execute(function, body, initial, state, call, step);
        result.ReturnsCompletedTask |= function.IsAsync;
        result.BindClosure(function, call);
        active.Remove(function);
        return result;
    }

    private PageState Execute(IMethodSymbol function, ControlFlowGraph body, PageState initial, PageState caller,
        IInvocationOperation call, PageIteration? step)
    {
        PageState? exit = null;
        var asyncPrefix = function.IsAsync && step is null or { Consumption: PageConsumption.Advance };
        var offset = step?.Offset ?? 0;
        new PageFlow(body, step?.Block ?? 0).Traverse(initial, (block, current) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var index = offset;
            offset = 0;
            foreach (var operation in PageInput.Operations(block).SelectMany(Evaluate).Skip(index))
            {
                if (asyncPrefix && current.PauseAt(operation, function, call, block, index, step))
                {
                    Collect(ref exit, current);
                    return true;
                }

                current.RestoreAwaitedTask(step, operation);
                current.Track(operation, this);
                index++;
                if (step is { Advance: true } && operation.Kind == OperationKind.YieldReturn)
                {
                    current.Suspend(step, block, index, ((IReturnOperation)operation).ReturnedValue);
                    Collect(ref exit, current);
                    return true;
                }
            }

            FinishBlock(block, current, call, step, ref exit);

            return true;
        }, caller, asyncPrefix ? fault => Collect(ref exit, fault) : null);

        return exit ?? caller.Copy();
    }

    private static void FinishBlock(BasicBlock block, PageState current, IInvocationOperation call, PageIteration? step, ref PageState? exit)
    {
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
    }

    private static bool IsIterator(ControlFlowGraph body)
    {
        var declaration = body.OriginalOperation.Syntax;
        return declaration.DescendantNodes(node => node == declaration || node is not LocalFunctionStatementSyntax)
            .OfType<YieldStatementSyntax>().Any();
    }

    private static IEnumerable<IOperation> EvaluationOrder(IOperation operation)
    {
        return operation.ChildOperations.SelectMany(Evaluate).Append(operation);
    }
}
