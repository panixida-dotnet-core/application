using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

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
            if (WaitsForCompletion(call))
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

    private static bool WaitsForCompletion(IInvocationOperation call)
    {
        if (call.TargetMethod.Name != nameof(Task.Wait))
        {
            return call.TargetMethod.Name == "GetResult";
        }

        var timeout = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name is "millisecondsTimeout" or "timeout");
        return timeout is null || timeout.Value.ConstantValue.Value is Timeout.Infinite
            || timeout.Value is IFieldReferenceOperation { Field.Name: nameof(Timeout.InfiniteTimeSpan) };
    }

    private void Enumerate(IInvocationOperation call, PageState state)
    {
        if (call.TargetMethod.Name == nameof(Enumerable.SequenceEqual) && call.TargetMethod.ContainingType.ToDisplayString() == typeof(Enumerable).FullName)
        {
            CompareSequences(call, state);
            return;
        }

        var steps = state.Enumerated(call).OrderBy(step => step.Order).ToArray();
        if (steps.Length == 0)
        {
            return;
        }

        if (steps[0].Consumption == PageConsumption.First)
        {
            Consume(steps, state);
            return;
        }

        foreach (var group in steps.GroupBy(step => step.Order))
        {
            PageState? advanced = null;
            var elements = new List<(PageIteration Step, IOperation? Item, ImmutableHashSet<object>? Value)>();
            foreach (var step in group)
            {
                Collect(ref advanced, MoveCursor(call, step, state, steps, elements));
            }

            state.Complete(call, advanced!);
            state.SetCurrent(elements);

            if (elements.Count > 0)
            {
                break;
            }
        }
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

    internal void Await(IOperation operation, IOperation? task, PageState state)
    {
        var origin = state.Element(task);
        if (PageTuple.IsTuple(origin))
        {
            var values = state.Elements(origin).Select(value => CompleteTask(value, state)).ToArray();
            state.AggregateResult(operation, values);
        }
        else
        {
            state.RecordValue(operation, CompleteTask(origin, state));
        }
    }

    private ImmutableHashSet<object>? CompleteTask(ImmutableHashSet<object>? task, PageState state)
    {
        PageState? completed = null;
        var outcomes = new List<(PageIteration Step, ImmutableHashSet<object>? Value)>();
        foreach (var step in state.Pending(task))
        {
            var result = step.Consumption == PageConsumption.Cached
                ? state.Copy()
                : Run(step.Method, step.Factory, state, step);
            if (step.Consumption == PageConsumption.Resume)
            {
                result.SetCurrent([(step, result.Yielded?.Value, result.Element(result.Yielded?.Value))]);
            }
            else if (step.Consumption != PageConsumption.ResumeDispose)
            {
                outcomes.Add((step, CompletedValue(step, result)));
            }

            Collect(ref completed, result);
        }

        return completed is null ? task : state.FinishAwait(completed, outcomes);
    }

    private ImmutableHashSet<object>? CompletedValue(PageIteration step, PageState result)
    {
        var value = result.AwaitResult(step);
        if (!result.UnwrapsTask(step))
        {
            return value;
        }

        if (!completing.Add(step.TaskFrame))
        {
            return null;
        }

        try
        {
            return CompleteTask(value, result);
        }
        finally
        {
            completing.Remove(step.TaskFrame);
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
