using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using PendingAdvance = (Microsoft.CodeAnalysis.IMethodSymbol Method, Microsoft.CodeAnalysis.Operations.IInvocationOperation Factory,
    Microsoft.CodeAnalysis.Operations.IInvocationOperation Cursor, int Block, int Offset, bool Disposing);
using PendingCall = (Microsoft.CodeAnalysis.IMethodSymbol Method, Microsoft.CodeAnalysis.Operations.IInvocationOperation Factory, object? Context);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private readonly HashSet<IArgumentOperation> completedArguments = [];
    private readonly HashSet<IInvocationOperation> completedCalls = [];
    private bool pendingWork;
    internal bool ReturnsCompletedTask { get; set; }
    private readonly HashSet<ISymbol> completedTasks = new(SymbolEqualityComparer.Default);

    private void Assign(ISimpleAssignmentOperation assignment)
    {
        var ready = Completed(assignment.Value);
        Write(assignment.Target, Origin(assignment.Value), assignment.IsRef, ready);
        if (ready && Slot(assignment.Target) is { } target)
        {
            completedTasks.Add(target);
        }
    }

    internal bool PauseAt(IOperation operation, IMethodSymbol function, IInvocationOperation call, BasicBlock block, int index, PageIteration? step)
    {
        if (operation is not IAwaitOperation awaited || Completed(awaited.Operation))
        {
            return false;
        }

        pendingWork = true;
        Suspended = true;
        object continuation = step is null
            ? new PendingCall(function, call, allocationContext)
            : new PendingAdvance(function, step.Factory, step.Cursor, block.Ordinal, index, step.Consumption == PageConsumption.Dispose);
        symbols[call.TargetMethod] = Origins.Empty.Add(continuation);
        var frame = step is null ? (call, allocationContext) : Identity(step.Cursor);
        SaveFrame(function, frame, block.Ordinal, index);
        Set(frames, (frame, function.ReturnType), Origin(awaited.Operation));
        return true;
    }

    internal void RestoreAwaitedTask(PageIteration? step, IOperation operation)
    {
        if (operation is not IAwaitOperation awaited || step is null)
        {
            return;
        }

        var frame = step.Consumption == PageConsumption.Complete ? step.TaskFrame : Identity(step.Cursor);
        var key = (frame, step.Method.ReturnType);
        if (frames.TryGetValue(key, out var task))
        {
            results[awaited.Operation] = task;
            frames.Remove(key);
        }
    }

    private bool Completed(IOperation value)
    {
        return value switch
        {
            IDefaultValueOperation => contracts.IsValueTask(value.Type!),
            IConversionOperation { Operand: IDefaultValueOperation } => contracts.IsValueTask(value.Type!),
            IConversionOperation conversion => Completed(conversion.Operand),
            IObjectCreationOperation creation when contracts.IsValueTask(creation.Type!) => CompletedValueTask(creation),
            IPropertyReferenceOperation property => contracts.IsCompletedTask(property.Property),
            IInvocationOperation { TargetMethod.Name: nameof(Task.ConfigureAwait) } configured
                when contracts.IsAwaitable(configured.TargetMethod.ContainingType) => Completed(configured.Instance!),
            IInvocationOperation invocation when contracts.IsWhenAll(invocation.TargetMethod)
                => completedCalls.Contains(invocation) || AllCompleted(invocation.Arguments[0].Value),
            IInvocationOperation invocation => completedCalls.Contains(invocation) || contracts.IsFromResult(invocation.TargetMethod),
            _ => Slot(value) is { } slot && completedTasks.Contains(slot)
        };
    }

    internal bool WaitsForCompletion(IInvocationOperation call)
    {
        if (call.TargetMethod.Name != nameof(Task.Wait))
        {
            return call.TargetMethod.Name == nameof(System.Runtime.CompilerServices.TaskAwaiter.GetResult)
                && contracts.IsAwaiter(call.TargetMethod.ContainingType);
        }

        if (!contracts.IsAwaitable(call.TargetMethod.ContainingType))
        {
            return false;
        }

        var timeout = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name is "millisecondsTimeout" or "timeout");
        return timeout is null || timeout.Value.ConstantValue.Value is Timeout.Infinite
            || timeout.Value is IFieldReferenceOperation { Field.Name: nameof(Timeout.InfiniteTimeSpan) };
    }

    private void Schedule(IInvocationOperation call)
    {
        var callback = call.Arguments.First(argument => argument.Parameter!.Ordinal == 0).Value;
        var work = Origins.Empty;
        foreach (var (method, factory, _) in PageDelegates.Targets(Origin(callback)).SelectMany(targets => targets))
        {
            object context = (allocationContext, method, factory);
            SaveFrame(method, (call, context), 0, 0);
            work = work.Add(new PendingCall(method, call, context));
        }

        results[call] = work.IsEmpty ? null : work;
    }

    private void ConsumeBatch(IInvocationOperation call, PageCalls calls)
    {
        var steps = Iterators(call.Arguments[0].Value).OrderBy(source => source.Order)
            .Select(source => new PageIteration(source.Method, source.Factory, call, (0, 0), PageConsumption.First,
                (source.Order, false, null), source.Pipeline)).ToArray();
        if (steps.Length == 0)
        {
            return;
        }

        if (calls.ConsumeTasks(steps, this))
        {
            completedCalls.Add(call);
        }
    }

    internal bool CompletedElement(IOperation? item) => Completed(item!);

    private bool AllCompleted(IOperation argument)
    {
        while (argument is IConversionOperation conversion)
        {
            argument = conversion.Operand;
        }

        if (argument is IInvocationOperation { TargetMethod.Name: nameof(Array.Empty) })
        {
            return true;
        }

        var batches = Allocations(Origin(argument)).ToArray();
        return batches.Length > 0 && batches.All(batch => PageTuple.Indices(arrays[batch]).All(index => completedSlots.Contains((batch, index))));
    }

    private bool CompletedValueTask(IObjectCreationOperation creation)
    {
        if (creation.Arguments.Length == 0)
        {
            return true;
        }

        var argument = creation.Arguments[0];
        return argument.Parameter!.Name == "result" || Completed(argument.Value);
    }

    internal IEnumerable<Origins?> Elements(Origins? values) => tuples.Elements(values);

    internal Origins Tuple(IEnumerable<Origins?> values) => tuples.Create(values);

    internal void AggregateResult(IOperation operation, IEnumerable<Origins?> values)
    {
        results[operation] = Allocate(operation, values);
    }

    internal IEnumerable<PageIteration> Pending(Origins? task)
    {
        var value = task ?? Origins.Empty;
        foreach (var (method, factory, cursor, block, offset, disposing) in value.OfType<PendingAdvance>())
        {
            yield return new PageIteration(method, factory, cursor, (block, offset), disposing ? PageConsumption.ResumeDispose : PageConsumption.Resume);
        }

        foreach (var taskCall in value.OfType<PendingCall>())
        {
            var pending = frames[((taskCall.Factory, taskCall.Context), taskCall.Method)];
            if (pending.IsEmpty)
            {
                yield return new PageIteration(taskCall, (0, 0), PageConsumption.Cached);
            }

            foreach (var (block, offset) in pending.OfType<(int, int)>())
            {
                yield return new PageIteration(taskCall, (block, offset), PageConsumption.Complete);
            }
        }
    }

    internal bool UnwrapsTask(PageIteration step)
    {
        var method = step.Factory.TargetMethod.OriginalDefinition;
        if (step.Consumption != PageConsumption.Complete || step.Method.IsAsync || !contracts.IsTaskRun(method))
        {
            return false;
        }

        var callback = (INamedTypeSymbol)method.Parameters[0].Type;
        return SymbolEqualityComparer.Default.Equals(callback.DelegateInvokeMethod!.ReturnType, method.ReturnType);
    }

    internal Origins? AwaitResult(PageIteration step)
    {
        if (step.Consumption == PageConsumption.Cached)
        {
            frames.TryGetValue((step.TaskFrame, step.Method.ReturnType), out var completed);
            return completed;
        }

        var value = ReadSlot(step.Factory.TargetMethod);
        symbols.Remove(step.Factory.TargetMethod);
        return value;
    }

    internal Origins? FinishAwait(PageState result, List<(PageIteration Step, Origins? Value)> outcomes)
    {
        foreach (var (step, value) in outcomes)
        {
            Set(result.frames, (step.TaskFrame, step.Method.ReturnType), value);
            result.frames[(step.TaskFrame, step.Method)] = Origins.Empty;
        }

        Resume(result);
        return outcomes.Count == 0 ? null : MergeValues(outcomes.Select(outcome => outcome.Value));
    }
}
