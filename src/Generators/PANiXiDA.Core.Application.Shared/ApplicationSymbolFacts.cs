using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Application.Shared;

internal static class ApplicationSymbolFacts
{
    internal static bool Same(ITypeSymbol? left, ITypeSymbol? right)
    {
        return left is not null && SymbolEqualityComparer.Default.Equals(left, right);
    }

    internal static bool Implements(ITypeSymbol type, INamedTypeSymbol? contract)
    {
        return Same(type.OriginalDefinition, contract) || type.AllInterfaces.Any(candidate => Same(candidate.OriginalDefinition, contract));
    }

    internal static IEnumerable<INamedTypeSymbol> BaseTypes(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            yield return current;
        }
    }

    internal static IEnumerable<INamedTypeSymbol> Types(INamespaceOrTypeSymbol container, CancellationToken cancellationToken)
    {
        foreach (var member in container.GetMembers())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (member is INamedTypeSymbol type)
            {
                yield return type;
            }

            if (member is INamespaceOrTypeSymbol child)
            {
                foreach (var nested in Types(child, cancellationToken))
                {
                    yield return nested;
                }
            }
        }
    }
}
