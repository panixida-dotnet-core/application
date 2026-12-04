using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;

public sealed partial class SortingValidatorGenerator
{
    private const char PropertyPathSeparator = '.';

    internal static IReadOnlyList<string> GetPaths(INamedTypeSymbol model, CancellationToken cancellationToken)
    {
        var paths = new List<string>();
        CollectPaths(model, string.Empty, new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default), paths, cancellationToken);
        return paths;
    }

    private static void CollectPaths(INamedTypeSymbol model, string prefix, HashSet<INamedTypeSymbol> ancestors,
        List<string> paths, CancellationToken cancellationToken)
    {
        var canDescend = ancestors.Add(model.OriginalDefinition);

        foreach (var property in GetProperties(model))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (property.IsStatic || property.IsIndexer || property.GetMethod?.DeclaredAccessibility != Accessibility.Public)
            {
                continue;
            }

            var type = property.Type;
            if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            {
                type = nullable.TypeArguments[0];
            }

            var path = prefix + property.Name;
            if (IsScalar(type))
            {
                paths.Add(path);
            }
            else if (type is INamedTypeSymbol nested)
            {
                var ns = nested.ContainingNamespace.ToDisplayString();
                if (canDescend && nested.SpecialType != SpecialType.System_Collections_IEnumerable
                    && !nested.AllInterfaces.Any(contract => contract.SpecialType == SpecialType.System_Collections_IEnumerable)
                    && ns != ApplicationMetadataNames.SystemNamespace
                    && !ns.StartsWith(ApplicationMetadataNames.SystemNamespacePrefix, StringComparison.Ordinal))
                {
                    CollectPaths(nested, path + PropertyPathSeparator, ancestors, paths, cancellationToken);
                }
            }
        }

        if (canDescend)
        {
            ancestors.Remove(model.OriginalDefinition);
        }
    }

    private static IEnumerable<IPropertySymbol> GetProperties(INamedTypeSymbol model)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var types = model.TypeKind == TypeKind.Interface ? new[] { model }.Concat(model.AllInterfaces) : GetBaseTypes(model);
        foreach (var type in types)
        {
            foreach (var member in type.GetMembers())
            {
                if (seen.Add(member.Name) && member is IPropertySymbol property)
                {
                    yield return property;
                }
            }
        }
    }

    private static IEnumerable<INamedTypeSymbol> GetBaseTypes(INamedTypeSymbol model)
    {
        for (var type = model; type is not null; type = type.BaseType)
        {
            yield return type;
        }
    }

    private static bool IsScalar(ITypeSymbol type)
    {
        return type.TypeKind == TypeKind.Enum
            || type.SpecialType is >= SpecialType.System_Boolean and <= SpecialType.System_Double
                or SpecialType.System_String or SpecialType.System_DateTime
            || type.ToDisplayString() is ApplicationMetadataNames.Guid or ApplicationMetadataNames.DateTimeOffset
                or ApplicationMetadataNames.DateOnly or ApplicationMetadataNames.TimeOnly or ApplicationMetadataNames.TimeSpan;
    }
}
