using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal sealed partial class ReadSideContracts
{
    internal ITypeSymbol? InvalidRepositoryResult(ITypeSymbol type, IReadOnlyList<ITypeSymbol> identifiers,
        CancellationToken cancellationToken)
    {
        var unwrapped = ApplicationSymbolFacts.Same(type.OriginalDefinition, _task) && type is INamedTypeSymbol task
            ? task.TypeArguments[0]
            : type;
        if (unwrapped.SpecialType == SpecialType.System_Boolean
            || (!IsDomainType(unwrapped) && identifiers.Count > 0 && identifiers.All(identifier =>
                IsRepositoryIdentifier(identifier) && IsIdentifierResult(unwrapped, identifier))))
        {
            return null;
        }

        return InvalidResult(type, allowCoreTypes: false, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default), cancellationToken);
    }

    internal ITypeSymbol? InvalidQueryResult(ITypeSymbol type, CancellationToken cancellationToken)
    {
        return InvalidResult(type, allowCoreTypes: true, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default), cancellationToken);
    }

    private ITypeSymbol? InvalidResult(ITypeSymbol type, bool allowCoreTypes, HashSet<ITypeSymbol> ancestors,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (type.TypeKind == TypeKind.Error)
        {
            return null;
        }

        if (IsDomainType(type))
        {
            return type;
        }

        if (ApplicationSymbolFacts.Implements(type, symbols.ReadModel))
        {
            return null;
        }

        if (ancestors.Contains(type) || ExpandsGenericType(type, ancestors))
        {
            return type;
        }

        ancestors.Add(type);
        try
        {
            if (type is INamedTypeSymbol named && IsResultWrapper(named.OriginalDefinition))
            {
                return InvalidResult(named.TypeArguments[0], allowCoreTypes, ancestors, cancellationToken);
            }

            if (allowCoreTypes && type is INamedTypeSymbol core
                && SymbolEqualityComparer.Default.Equals(core.ContainingAssembly, _coreQuerying?.ContainingAssembly))
            {
                return core.TypeArguments.Select(argument => InvalidResult(argument, allowCoreTypes, ancestors, cancellationToken))
                    .FirstOrDefault(invalid => invalid is not null);
            }

            if (type.SpecialType == SpecialType.System_String)
            {
                return type;
            }

            var elements = Elements(type).ToArray();
            return elements.Length == 0 ? type : elements.FirstOrDefault(IsDomainType) ?? elements
                .Select(element => InvalidResult(element, allowCoreTypes, ancestors, cancellationToken))
                .FirstOrDefault(invalid => invalid is not null);
        }
        finally
        {
            ancestors.Remove(type);
        }
    }

    private bool IsIdentifierResult(ITypeSymbol type, ITypeSymbol identifier)
    {
        if (ApplicationSymbolFacts.Same(UnwrapNullable(type), identifier))
        {
            return true;
        }

        var elements = CollectionElements(type).ToArray();
        return elements.Length > 0 && elements.All(element => ApplicationSymbolFacts.Same(UnwrapNullable(element), identifier));
    }

    private bool IsResultWrapper(INamedTypeSymbol type)
    {
        return ApplicationSymbolFacts.Same(type, _task) || ApplicationSymbolFacts.Same(type, _valueTask)
            || ApplicationSymbolFacts.Same(type, _result) || ApplicationSymbolFacts.Same(type, _pagination)
            || ApplicationSymbolFacts.Same(type, _cursorPagination);
    }
}
