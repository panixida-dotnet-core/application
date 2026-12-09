using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Querying;

internal static class QueryProperties
{
    internal static IEnumerable<IPropertySymbol> GetPublicProperties(INamedTypeSymbol type)
    {
        var signatures = new List<IPropertySymbol>();
        var overrides = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        for (var current = type; current is not null; current = current.BaseType)
        {
            var inherited = !ApplicationSymbolFacts.Same(current, type);
            foreach (var property in current.GetMembers().OfType<IPropertySymbol>())
            {
                if (inherited && property.DeclaredAccessibility == Accessibility.Private)
                {
                    continue;
                }

                if (AddIfUnshadowed(property, signatures, overrides)
                    && property.DeclaredAccessibility == Accessibility.Public && (!inherited || !property.IsStatic))
                {
                    yield return property;
                }
            }
        }
    }

    private static bool AddIfUnshadowed(IPropertySymbol property, List<IPropertySymbol> signatures, HashSet<ISymbol> overrides)
    {
        if (property.OverriddenProperty is { } overridden)
        {
            overrides.Add(overridden);
        }

        if (overrides.Contains(property) || signatures.Any(candidate => HasSameSignature(candidate, property)))
        {
            return false;
        }

        signatures.Add(property);
        return true;
    }

    private static bool HasSameSignature(IPropertySymbol first, IPropertySymbol second)
    {
        first = first.OriginalDefinition;
        second = second.OriginalDefinition;
        return first.MetadataName == second.MetadataName
            && first.IsStatic == second.IsStatic
            && first.RefKind == second.RefKind
            && SameSignatureType(first.Type, second.Type)
            && first.Parameters.Length == second.Parameters.Length
            && first.Parameters.Zip(second.Parameters, static (left, right) => SameSignatureType(left.Type, right.Type)).All(static same => same);
    }

    private static bool SameSignatureType(ITypeSymbol first, ITypeSymbol second)
    {
        return first is ITypeParameterSymbol left && second is ITypeParameterSymbol right
            ? left.Ordinal == right.Ordinal
            : ApplicationSymbolFacts.Same(first, second);
    }
}
