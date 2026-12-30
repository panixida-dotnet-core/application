using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Collections;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private static bool IsGenerator(IMethodSymbol method)
    {
        return method.Name == nameof(Array.Empty) && method.ContainingType.SpecialType == SpecialType.System_Array
            || method.Name is nameof(Enumerable.Range) or nameof(Enumerable.Repeat) or nameof(Enumerable.Empty)
                && method.ContainingType.ToDisplayString() == typeof(Enumerable).FullName;
    }

    private Origins Generator(IInvocationOperation call)
    {
        if (call.TargetMethod.Name == nameof(Enumerable.Empty))
        {
            return Allocate(call, []);
        }

        var count = call.Arguments.First(argument => argument.Parameter!.Name == ParameterNames.Count).Value;
        var value = call.TargetMethod.Name == nameof(Enumerable.Repeat)
            ? Origin(call.Arguments.First(argument => argument.Parameter!.Ordinal == 0).Value) : null;
        if (count.ConstantValue.Value is not int length)
        {
            return Allocate(count, []).Union(AllocateUnknown(call, value));
        }

        var items = Enumerable.Repeat(value, Math.Max(0, Math.Min(SequenceStorage.MaximumTrackedLength, length)));
        return AllocateStorage(call, tuples.Create(items, length > SequenceStorage.MaximumTrackedLength ? length : null));
    }

    internal long GeneratorLength(Allocation site) => arrays[site].OfType<long>().FirstOrDefault();

    private Origins AllocateUnknown(IOperation site, Origins? value)
    {
        return AllocateStorage(site, SequenceValues([(value, false), (value, true)]).Add(SequenceStorage.UnknownLength));
    }
}
