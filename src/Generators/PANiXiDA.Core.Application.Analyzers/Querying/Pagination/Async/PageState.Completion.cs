using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Storage;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private const string MillisecondsTimeoutParameter = "millisecondsTimeout";
    private const string TimeoutParameter = "timeout";
    private const string ResultParameter = "result";

    private bool Completed(IOperation value)
    {
        return value switch
        {
            IDefaultValueOperation => contracts.IsValueTask(value.Type!),
            IConversionOperation { Operand: IDefaultValueOperation } => contracts.IsValueTask(value.Type!),
            IConversionOperation conversion => Completed(conversion.Operand),
            IObjectCreationOperation creation when contracts.IsValueTask(creation.Type!) => CompletedValueTask(creation),
            IPropertyReferenceOperation property => contracts.IsCompletedTask(property.Property),
            IInvocationOperation { TargetMethod.Name: nameof(ValueTask<>.AsTask) } adapter
                when contracts.IsValueTask(adapter.TargetMethod.ContainingType) => Completed(adapter.Instance!),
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

        var timeout = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name is MillisecondsTimeoutParameter or TimeoutParameter);
        return timeout is null || timeout.Value.ConstantValue.Value is Timeout.Infinite
            || timeout.Value is IFieldReferenceOperation { Field.Name: nameof(Timeout.InfiniteTimeSpan) };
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
        return argument.Parameter!.Name == ResultParameter || Completed(argument.Value);
    }
}
