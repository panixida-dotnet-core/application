using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq.Sequences;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private const int UnarySelectorArity = 2;

    private void Consume(PageIteration[] steps, PageState caller)
    {
        PageState? result = null;
        foreach (var alternative in PageIteration.Alternatives(steps))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!alternative.Any(step => step.Pipeline.Any(stage => stage.Call.TargetMethod.Name == nameof(Enumerable.Zip))))
            {
                Collect(ref result, ConsumeAlternative(alternative, caller, null));
                continue;
            }

            var paths = new PagePairings();
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                Collect(ref result, ConsumeAlternative(alternative, caller, paths));
            }
            while (paths.Next());
        }

        caller.Complete(steps[0].Cursor, result!);
    }

    private PageState ConsumeAlternative(PageIteration[] steps, PageState caller, PagePairings? paths)
    {
        var step = steps[0];
        var call = step.Cursor;
        var state = caller.Copy();
        state.Pairings = paths;
        if (call.TargetMethod.Name == nameof(Enumerable.Any) && step.Predicate is null && steps.All(HasCheapCount))
        {
            return state;
        }

        if (call.TargetMethod.Name == nameof(Enumerable.ToDictionary))
        {
            DictionaryResult(steps, state, caller);
            return state;
        }

        if (call.TargetMethod.Name == nameof(Enumerable.ToLookup))
        {
            LookupResult(steps, state);
            return state;
        }

        if (call.TargetMethod.Name == LinqMethods.ToHashSet)
        {
            MaterializeSet(steps, state);
            return state;
        }

        if (call.TargetMethod.Name == nameof(Enumerable.Aggregate))
        {
            Aggregate(steps, state, caller);
            return state;
        }

        if (call.TargetMethod.Name is nameof(Enumerable.Min) or nameof(Enumerable.Max) or LinqMethods.MinBy or LinqMethods.MaxBy)
        {
            Extremum(steps, state);
            return state;
        }

        if (call.TargetMethod.Name is nameof(Enumerable.ElementAt) or nameof(Enumerable.ElementAtOrDefault))
        {
            ElementAt(steps, state);
            return state;
        }

        return SelectResult(steps, caller, state);
    }

    private static bool HasCheapCount(PageIteration step)
    {
        if (step.ArraySource is not { } source)
        {
            return false;
        }

        var item = source.Site;
        while (item is IConversionOperation conversion)
        {
            item = conversion.Operand;
        }

        var known = item.Type is IArrayTypeSymbol || item.Type is INamedTypeSymbol named && named.MetadataName == typeof(List<>).Name
            || item is IInvocationOperation { TargetMethod.Name: nameof(Enumerable.Repeat) or nameof(Enumerable.Range) };
        return known && step.Pipeline.All(stage => stage.Call.TargetMethod.Name == nameof(Enumerable.Select)
            && ((INamedTypeSymbol)stage.Call.TargetMethod.Parameters[1].Type).Arity == UnarySelectorArity);
    }
}
