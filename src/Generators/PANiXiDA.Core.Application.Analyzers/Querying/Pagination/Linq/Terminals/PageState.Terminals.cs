using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private const string DisposeAsyncMethod = "DisposeAsync";
    private const string MoveNextAsyncMethod = "MoveNextAsync";

    internal static bool IsDeferredOperator(IMethodSymbol method)
    {
        return method.IsExtensionMethod && method.Name != nameof(Enumerable.ToLookup) && method.ContainingType.ToDisplayString() == typeof(Enumerable).FullName
            && method.ReturnType.TypeKind == TypeKind.Interface && method.ReturnType.AllInterfaces.Any(type => type.SpecialType == SpecialType.System_Collections_IEnumerable);
    }

    private static readonly HashSet<string> ShortTerminals =
        [nameof(Enumerable.First), nameof(Enumerable.FirstOrDefault), nameof(Enumerable.Any), nameof(Enumerable.All), nameof(Enumerable.Contains),
            nameof(Enumerable.ElementAt), nameof(Enumerable.ElementAtOrDefault)];

    private static readonly HashSet<string> Materializers =
        [
            nameof(Enumerable.ToArray), nameof(Enumerable.ToList), nameof(Enumerable.ToDictionary), nameof(Enumerable.ToLookup), LinqMethods.ToHashSet,
            nameof(Enumerable.Count), nameof(Enumerable.LongCount), nameof(Enumerable.Last), nameof(Enumerable.LastOrDefault),
            nameof(Enumerable.Single), nameof(Enumerable.SingleOrDefault), nameof(Enumerable.Sum), nameof(Enumerable.Average),
            nameof(Enumerable.Min), nameof(Enumerable.Max), LinqMethods.MinBy, LinqMethods.MaxBy, nameof(Enumerable.Aggregate)
        ];

    internal IEnumerable<PageIteration> Enumerated(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        var disposing = method.Name is nameof(IDisposable.Dispose) or DisposeAsyncMethod;
        if (disposing || method.Name is nameof(System.Collections.IEnumerator.MoveNext) or MoveNextAsyncMethod)
        {
            var consumption = disposing ? PageConsumption.Dispose : PageConsumption.Advance;
            foreach (var step in CursorSteps(Iterators(call.Instance), consumption))
            {
                yield return step;
            }
        }
        else if (SearchesList(call))
        {
            var predicate = Predicate(call);
            foreach (var (function, factory, _, order, pipeline) in InputAlternatives(call, call.Instance!))
            {
                yield return new PageIteration(function, factory, call, (0, 0), PageConsumption.First,
                    (order, method.Name != nameof(List<>.FindAll), predicate), pipeline);
            }
        }
        else if (method.ContainingType.ToDisplayString() == typeof(Enumerable).FullName)
        {
            foreach (var step in EnumerateSource(call))
            {
                yield return step;
            }
        }
    }

    private IEnumerable<PageIteration> EnumerateSource(IInvocationOperation call)
    {
        var name = call.TargetMethod.Name;
        var first = ShortTerminals.Contains(name);
        if (!first && !Materializers.Contains(name))
        {
            yield break;
        }

        var predicate = Predicate(call);
        foreach (var (function, factory, _, order, pipeline) in Inputs(call, call.Arguments.First(argument => argument.Parameter!.Ordinal == 0)))
        {
            yield return new PageIteration(function, factory, call, (0, 0), PageConsumption.First,
                (order, first, predicate), pipeline);
        }
    }
}
