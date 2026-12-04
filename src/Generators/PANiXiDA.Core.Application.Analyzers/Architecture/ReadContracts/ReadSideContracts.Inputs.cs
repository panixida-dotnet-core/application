using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal sealed partial class ReadSideContracts
{
    internal bool IsRepositoryIdentifier(ITypeSymbol type)
    {
        return !IsDomainType(type) && IsPrimitive(type);
    }

    internal ITypeSymbol? InvalidInput(ITypeSymbol type, CancellationToken cancellationToken)
    {
        return InvalidInput(type, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default), cancellationToken);
    }

    private ITypeSymbol? InvalidInput(ITypeSymbol type, HashSet<ITypeSymbol> ancestors, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (type.TypeKind == TypeKind.Error || ancestors.Contains(type))
        {
            return null;
        }

        if (IsDomainType(type) || ApplicationSymbolFacts.Implements(type, symbols.ReadModel))
        {
            return type;
        }

        if (IsPrimitive(type) || ApplicationSymbolFacts.Same(type, _cancellationToken))
        {
            return null;
        }

        if (ExpandsGenericType(type, ancestors))
        {
            return type;
        }

        ancestors.Add(type);
        try
        {
            var underlying = UnwrapNullable(type);
            if (!ApplicationSymbolFacts.Same(type, underlying))
            {
                return InvalidInput(underlying, ancestors, cancellationToken);
            }

            return InvalidInputState(type, ancestors, cancellationToken);
        }
        finally
        {
            ancestors.Remove(type);
        }
    }

    private ITypeSymbol? InvalidInputState(ITypeSymbol type, HashSet<ITypeSymbol> ancestors, CancellationToken cancellationToken)
    {
        var elements = Elements(type).ToArray();
        var invalidElement = elements.Select(element => InvalidInput(element, ancestors, cancellationToken))
            .FirstOrDefault(invalid => invalid is not null);
        if (invalidElement is not null)
        {
            return invalidElement;
        }

        if (type is not INamedTypeSymbol model || !ApplicationConventions.IsApplication(model.ContainingAssembly))
        {
            return elements.Length > 0 ? null : type;
        }

        var state = GetPublicState(model).Distinct<ITypeSymbol>(SymbolEqualityComparer.Default).ToArray();
        if (state.Length == 0)
        {
            var ns = type.ContainingNamespace.ToDisplayString();
            var allowed = elements.Length > 0 || (SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, _coreQuerying?.ContainingAssembly)
                && (ns == ApplicationMetadataNames.QueryingNamespace
                    || ns.StartsWith(ApplicationMetadataNames.QueryingNamespace + ApplicationMetadataNames.NamespaceSeparator, StringComparison.Ordinal)));
            return allowed ? null : type;
        }

        return state.Select(member => InvalidInput(member, ancestors, cancellationToken))
            .FirstOrDefault(invalid => invalid is not null);
    }

    private static IEnumerable<ITypeSymbol> GetPublicState(INamedTypeSymbol model)
    {
        var names = new HashSet<(string Name, ITypeSymbol Type)>();
        var types = model.TypeKind == TypeKind.Interface ? model.AllInterfaces.Prepend(model) : ApplicationSymbolFacts.BaseTypes(model);
        foreach (var type in types)
        {
            foreach (var member in type.GetMembers().Where(member => !member.IsStatic && member.DeclaredAccessibility == Accessibility.Public))
            {
                if (member is IFieldSymbol field)
                {
                    yield return field.Type;
                }
                else if (member is IPropertySymbol { IsIndexer: false } property && names.Add((property.Name, property.Type)))
                {
                    yield return property.Type;
                }
            }
        }
    }
}
