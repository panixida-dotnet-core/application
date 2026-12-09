using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal sealed partial class ReadSideContracts
{
    internal bool IsByReferenceReadModelResult(ITypeSymbol type, CancellationToken cancellationToken)
    {
        var visited = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        for (ITypeSymbol? current = type; current is not null; current = ReadModelResultElement(current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (current.TypeKind == TypeKind.Error || IsReadModel(current))
            {
                return true;
            }

            if (ExpandsGenericType(current, visited) || !visited.Add(current))
            {
                return false;
            }
        }

        return false;
    }

    private bool IsReadModel(ITypeSymbol type)
    {
        return ApplicationSymbolFacts.Implements(type, symbols.ReadModel)
            || type is ITypeParameterSymbol parameter && parameter.ConstraintTypes.Any(IsReadModel);
    }

    private ITypeSymbol? ReadModelResultElement(ITypeSymbol type)
    {
        var element = type switch
        {
            IArrayTypeSymbol array => array.ElementType,
            IPointerTypeSymbol pointer => pointer.PointedAtType,
            _ => ApplicationSymbols.Contracts(type, _enumerable).FirstOrDefault()?.TypeArguments[0]
        };
        if (element is not null)
        {
            return element;
        }

        if (type is INamedTypeSymbol named
            && (ApplicationSymbolFacts.Same(named.OriginalDefinition, _enumerable) || IsResultWrapper(named.OriginalDefinition)))
        {
            return named.TypeArguments[0];
        }

        return null;
    }
}
