using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq.Sets;

internal static class SequenceKeys
{
    internal static readonly object Unknown = new();

    internal static object? DistinctKey(IInvocationOperation call, object? value, PageState state)
    {
        var identity = ComparisonKey(call, value);
        if (identity != Unknown)
        {
            return identity;
        }

        state.MaySkip = true;
        return value;
    }

    internal static object? StorageKey(IInvocationOperation call, object? value)
    {
        var key = ComparisonKey(call, value);
        return key == Unknown ? null : key ?? call;
    }

    internal static object? ComparisonKey(IInvocationOperation call, object? value)
    {
        var comparer = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == ParameterNames.Comparer)?.Value;
        if (comparer is null || comparer.ConstantValue is { HasValue: true, Value: null })
        {
            return value;
        }

        while (comparer is IConversionOperation conversion)
        {
            comparer = conversion.Operand;
        }

        if (value is string text && comparer is IPropertyReferenceOperation property
            && property.Property.ContainingType.ToDisplayString() == typeof(StringComparer).FullName)
        {
            return property.Property.Name switch
            {
                nameof(StringComparer.Ordinal) => text,
                nameof(StringComparer.OrdinalIgnoreCase) => text.ToUpperInvariant(),
                _ => Unknown
            };
        }

        return Unknown;
    }
}
