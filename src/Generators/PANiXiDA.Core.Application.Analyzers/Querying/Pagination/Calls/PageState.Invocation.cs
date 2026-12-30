using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Async;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Collections.Dictionaries;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private Origins? Invoke(IInvocationOperation call, Origins? receiver = null)
    {
        if (call.TargetMethod.Name == nameof(Comparer<>.Create) && call.TargetMethod.ContainingType.MetadataName == typeof(Comparer<>).Name)
        {
            return Origin(call.Arguments[0].Value);
        }

        if (call.TargetMethod.Name == DictionaryMembers.GetValueOrDefault && call.TargetMethod.ContainingType.ToDisplayString() == DictionaryMembers.ExtensionsType)
        {
            return ReadDictionary(call);
        }

        if (contracts.IsWhenAll(call.TargetMethod))
        {
            return PageTaskBatch.Mark(ArrayContents(Origin(call.Arguments[0].Value)));
        }

        if (contracts.IsFromResult(call.TargetMethod) || contracts.IsSuccess(call.TargetMethod))
        {
            return StoreValue(call.Arguments[0].Value);
        }

        if (contracts.PreservesTask(call.TargetMethod))
        {
            return Origin(call.Instance);
        }

        if (IsGenerator(call.TargetMethod))
        {
            return Generator(call);
        }

        if (IsDeferredOperator(call.TargetMethod))
        {
            return Pipeline(call);
        }

        return ForwardedResult(call, receiver is not null && IsValid(receiver));
    }
}
