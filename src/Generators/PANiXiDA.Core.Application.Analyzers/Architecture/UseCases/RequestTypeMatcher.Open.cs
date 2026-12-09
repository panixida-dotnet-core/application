using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal static partial class RequestTypeMatcher
{
    internal static bool HasUnboundParameters(ITypeSymbol type)
    {
        return type switch
        {
            ITypeParameterSymbol => true,
            IArrayTypeSymbol array => HasUnboundParameters(array.ElementType),
            INamedTypeSymbol { TypeKind: not TypeKind.Error } named => named.TypeArguments.Any(HasUnboundParameters)
                || (named.ContainingType is { } containing && HasUnboundParameters(containing)),
            _ => false
        };
    }

    internal static bool MatchesOpen(CSharpCompilation compilation, INamedTypeSymbol validator, ITypeSymbol pattern, ITypeSymbol request)
    {
        var bindings = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
        return Match(pattern, request, bindings)
            && AllParametersInferred(validator, bindings)
            && bindings.All(binding => SatisfiesConstraints(compilation, binding.Key, binding.Value, bindings));
    }

    private static bool AllParametersInferred(INamedTypeSymbol validator, Dictionary<ITypeParameterSymbol, ITypeSymbol> bindings)
    {
        for (var current = validator; current is not null; current = current.ContainingType)
        {
            if (!current.TypeParameters.All(bindings.ContainsKey))
            {
                return false;
            }
        }

        return true;
    }
}
