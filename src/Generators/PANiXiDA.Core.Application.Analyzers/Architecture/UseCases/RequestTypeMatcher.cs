using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal static partial class RequestTypeMatcher
{
    internal static bool Matches(CSharpCompilation compilation, ITypeSymbol pattern, ITypeSymbol request)
    {
        if (ApplicationSymbolFacts.Same(pattern, request))
        {
            return true;
        }

        var bindings = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
        return Match(pattern, request, bindings)
            && bindings.All(binding => SatisfiesConstraints(compilation, binding.Key, binding.Value, bindings));
    }

    private static bool Match(ITypeSymbol pattern, ITypeSymbol actual,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> bindings)
    {
        if (pattern is ITypeParameterSymbol parameter)
        {
            return BindArgument(parameter, actual, bindings);
        }

        if (pattern is IArrayTypeSymbol array)
        {
            return actual is IArrayTypeSymbol matched && array.Rank == matched.Rank
                && Match(array.ElementType, matched.ElementType, bindings);
        }

        if (pattern is INamedTypeSymbol named && actual is INamedTypeSymbol match)
        {
            return ApplicationSymbolFacts.Same(named.OriginalDefinition, match.OriginalDefinition)
                && (named.ContainingType is not { } containing
                    || Match(containing, match.ContainingType!, bindings))
                && named.TypeArguments.Zip(match.TypeArguments, (expected, found) => Match(expected, found, bindings))
                    .All(matches => matches);
        }

        return ApplicationSymbolFacts.Same(pattern, actual);
    }

    private static bool BindArgument(ITypeParameterSymbol parameter, ITypeSymbol actual,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> bindings)
    {
        var argument = parameter.NullableAnnotation == NullableAnnotation.Annotated && actual.NullableAnnotation == NullableAnnotation.Annotated
            ? actual.WithNullableAnnotation(NullableAnnotation.NotAnnotated)
            : actual;
        if (bindings.TryGetValue(parameter, out var bound) && !ApplicationSymbolFacts.Same(bound, argument))
        {
            return false;
        }

        if (bound is null || argument.NullableAnnotation == NullableAnnotation.Annotated)
        {
            bindings[parameter] = argument;
        }

        return true;
    }
}
