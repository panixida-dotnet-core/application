using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private const string TryGetResultValue = "TryGetValue";
    private const string GetAsyncEnumeratorMethod = "GetAsyncEnumerator";

    internal void Track(IOperation operation, PageCalls calls)
    {
        if (CanThrowArithmeticException(operation))
        {
            RecordException(this);
        }

        switch (operation)
        {
            case IInvocationOperation invocation:
                TrackInvocation(invocation, calls);
                break;
            case IObjectCreationOperation creation:
                TrackCreation(creation, calls);
                break;
            case IArgumentOperation { Parameter.RefKind: RefKind.None } argument:
                results[argument.Value] = StoreValue(argument.Value);
                if (Completed(argument.Value))
                {
                    completedArguments.Add(argument);
                }

                break;
            case IAwaitOperation awaited:
                calls.Await(awaited, awaited.Operation, this);
                RecordException(this);
                break;
            case IPropertyReferenceOperation { Property.Name: nameof(Task<>.Result) } result when contracts.IsAwaitable(result.Property.ContainingType):
                calls.Await(result, result.Instance, this);
                RecordException(this);
                break;
            case IConversionOperation { IsTryCast: false } conversion when CanThrowInvalidCast(conversion):
            case IPropertyReferenceOperation or IArrayElementReferenceOperation or IThrowOperation:
                RecordException(this);
                break;
            case ISpreadOperation spread:
                Expand(spread, calls);
                break;
            case IFlowCaptureOperation capture:
                captureTargets[capture.Id] = Origins.Empty.Add(capture.Value);
                Set(captures, capture.Id, CopyValue(capture.Value, Origin(capture.Value)));
                break;
            case IIsPatternOperation test:
                Bind(test.Pattern, Origin(test.Value));
                break;
            case ICompoundAssignmentOperation { Type.TypeKind: TypeKind.Delegate } update:
                Write(update.Target, PageDelegates.Compose(update, update.OperatorKind, Origin(update.Target), Origin(update.Value)));
                break;
            case IIncrementOrDecrementOperation increment:
                TrackGroupingWrite(increment.Target);
                break;
            case ICompoundAssignmentOperation compound:
                TrackGroupingWrite(compound.Target);
                break;
            case ISimpleAssignmentOperation { IsRef: true } assignment when BindReference(assignment):
                break;
            case ISimpleAssignmentOperation assignment:
                Assign(assignment);
                break;
            case IDeconstructionAssignmentOperation assignment:
                Deconstruct(assignment.Target, Origin(assignment.Value));
                break;
        }
    }

    private static bool CanThrowInvalidCast(IConversionOperation operation)
    {
        var conversion = operation.GetConversion();
        return conversion.IsUnboxing || conversion.IsExplicit && (conversion.IsReference || conversion.IsNullable);
    }

    private void TrackInvocation(IInvocationOperation call, PageCalls calls)
    {
        if (call.TargetMethod.Name == TryGetResultValue && contracts.IsResult(call.TargetMethod.ContainingType))
        {
            Deconstruct(call.Arguments[0].Value, Origin(call.Instance));
            return;
        }

        if (call.TargetMethod.Name is nameof(System.Collections.IEnumerable.GetEnumerator) or GetAsyncEnumeratorMethod && CreateCursor(call))
        {
            RecordException(this);
            return;
        }

        if (contracts.IsTaskRun(call.TargetMethod))
        {
            Schedule(call);
        }
        else if (contracts.IsWhenAll(call.TargetMethod))
        {
            ConsumeBatch(call, calls);
        }
        else if (!MutateCollection(call, calls))
        {
            if (calls.Apply(call, this))
            {
                return;
            }

            InvalidateArguments(call.Arguments);
        }

        RecordException(this);
    }

    private bool MutateCollection(IInvocationOperation call, PageCalls calls)
    {
        return SortCollection(call, calls) || CopyToArray(call) || UpdateArray(call) || MutateDictionary(call) || UpdateList(call, calls);
    }

    private void TrackCreation(IObjectCreationOperation creation, PageCalls calls)
    {
        if (IsList(creation.Type))
        {
            var elements = creation.Arguments.Where(argument => argument.Parameter!.Name == ParameterNames.Collection)
                .SelectMany(argument => Items(argument.Value, calls));
            results[creation] = AllocateStorage(creation, SequenceValues([.. elements]));
        }
        else if (creation.Arguments.Any(Writable))
        {
            results[creation] = Origin(creation);
            InvalidateArguments(creation.Arguments);
        }

        RecordException(this);
    }
}
