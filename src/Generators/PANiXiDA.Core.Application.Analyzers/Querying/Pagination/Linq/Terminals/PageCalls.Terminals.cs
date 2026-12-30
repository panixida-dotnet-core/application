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
        foreach (var (alternative, branch) in Branches(steps, caller))
        {
            Collect(ref result, ConsumeAlternative(alternative, caller, branch));
        }

        caller.Complete(steps[0].Cursor, result!);
    }

    private IEnumerable<(PageIteration[] Steps, PageState State)> Branches(PageIteration[] steps, PageState caller)
    {
        foreach (var alternative in PageIteration.Alternatives(steps))
        {
            foreach (var state in SequenceBranches(alternative, caller))
            {
                yield return (alternative, state);
            }
        }
    }

    private IEnumerable<PageState> SequenceBranches(IEnumerable<PageIteration> steps, PageState caller)
    {
        var paths = new PageSequencePaths(steps.Any(step => step.Pipeline.Any(stage => stage.Call.TargetMethod.Name == nameof(Enumerable.Zip))));
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            var branch = caller.Copy();
            branch.SequencePaths = paths;
            yield return branch;
        }
        while (paths.Next());
    }

    private PageState ConsumeAlternative(PageIteration[] steps, PageState caller, PageState state)
    {
        var step = steps[0];
        var call = step.Cursor;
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
