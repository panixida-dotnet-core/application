using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal sealed class ReadSideContracts(Compilation compilation, ApplicationSymbols symbols)
{
    private readonly INamedTypeSymbol? _task = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
    private readonly INamedTypeSymbol? _valueTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");
    private readonly INamedTypeSymbol? _result = compilation.GetTypeByMetadataName("PANiXiDA.Core.ResultPattern.Result`1");
    private readonly INamedTypeSymbol? _pagination = compilation.GetTypeByMetadataName(ApplicationConventions.CoreAssembly + ".Querying.Pagination.PaginationResult`1");
    private readonly INamedTypeSymbol? _cursorPagination = compilation.GetTypeByMetadataName(ApplicationConventions.CoreAssembly + ".Querying.Cursor.CursorPaginationResult`1");
    private readonly INamedTypeSymbol? _cancellationToken = compilation.GetTypeByMetadataName("System.Threading.CancellationToken");
    private readonly INamedTypeSymbol _enumerable = compilation.GetSpecialType(SpecialType.System_Collections_Generic_IEnumerable_T);
    private readonly INamedTypeSymbol? _coreQuerying = symbols.ReadModel;

    private readonly INamedTypeSymbol?[] _scalars =
    [
        compilation.GetTypeByMetadataName("System.Guid"),
        compilation.GetTypeByMetadataName("System.DateTimeOffset"),
        compilation.GetTypeByMetadataName("System.DateOnly"),
        compilation.GetTypeByMetadataName("System.TimeOnly"),
        compilation.GetTypeByMetadataName("System.TimeSpan")
    ];

    internal bool IsRepositoryIdentifier(ITypeSymbol type)
    {
        return !IsDomainType(type) && IsPrimitive(type);
    }

    internal ITypeSymbol? InvalidInput(ITypeSymbol type, CancellationToken cancellationToken)
    {
        return InvalidInput(type, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default), cancellationToken);
    }

    internal ITypeSymbol? InvalidRepositoryResult(ITypeSymbol type, IReadOnlyList<ITypeSymbol> identifiers,
        CancellationToken cancellationToken)
    {
        var unwrapped = ApplicationSymbols.Same(type.OriginalDefinition, _task) && type is INamedTypeSymbol task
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

    private ITypeSymbol? InvalidInput(ITypeSymbol type, HashSet<ITypeSymbol> ancestors, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (type.TypeKind == TypeKind.Error || ancestors.Contains(type))
        {
            return null;
        }

        if (IsDomainType(type) || ApplicationSymbols.Implements(type, symbols.ReadModel))
        {
            return type;
        }

        if (IsPrimitive(type) || ApplicationSymbols.Same(type, _cancellationToken))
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
            if (!ApplicationSymbols.Same(type, underlying))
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

        if (type is not INamedTypeSymbol model || !ApplicationSymbols.IsApplication(model.ContainingAssembly))
        {
            return elements.Length > 0 ? null : type;
        }

        var state = GetPublicState(model).Distinct<ITypeSymbol>(SymbolEqualityComparer.Default).ToArray();
        if (state.Length == 0)
        {
            var ns = type.ContainingNamespace.ToDisplayString();
            const string queryingNamespace = ApplicationConventions.CoreAssembly + ".Querying";
            var allowed = elements.Length > 0 || (SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, _coreQuerying?.ContainingAssembly)
                && (ns == queryingNamespace || ns.StartsWith(queryingNamespace + ".", StringComparison.Ordinal)));
            return allowed ? null : type;
        }

        return state.Select(member => InvalidInput(member, ancestors, cancellationToken))
            .FirstOrDefault(invalid => invalid is not null);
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

        if (ApplicationSymbols.Implements(type, symbols.ReadModel))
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

    private static bool ExpandsGenericType(ITypeSymbol type, HashSet<ITypeSymbol> ancestors)
    {
        return type is INamedTypeSymbol { IsGenericType: true }
            && ancestors.Any(ancestor => ApplicationSymbols.Same(ancestor.OriginalDefinition, type.OriginalDefinition))
            && ancestors.Count >= 32;
    }

    private static bool IsDomainType(ITypeSymbol type)
    {
        return UnwrapNullable(type).ContainingAssembly?.Name.EndsWith(".Domain", StringComparison.Ordinal) == true;
    }

    private bool IsPrimitive(ITypeSymbol type)
    {
        type = UnwrapNullable(type);
        var specialType = type.SpecialType;
        return type.TypeKind == TypeKind.Enum
            || (specialType >= SpecialType.System_Boolean && specialType <= SpecialType.System_Double)
            || specialType is SpecialType.System_String or SpecialType.System_DateTime or SpecialType.System_IntPtr or SpecialType.System_UIntPtr
            || _scalars.Any(scalar => ApplicationSymbols.Same(type, scalar));
    }

    private bool IsIdentifierResult(ITypeSymbol type, ITypeSymbol identifier)
    {
        if (ApplicationSymbols.Same(UnwrapNullable(type), identifier))
        {
            return true;
        }

        var elements = CollectionElements(type).ToArray();
        return elements.Length > 0 && elements.All(element => ApplicationSymbols.Same(UnwrapNullable(element), identifier));
    }

    private bool IsResultWrapper(INamedTypeSymbol type)
    {
        return ApplicationSymbols.Same(type, _task) || ApplicationSymbols.Same(type, _valueTask)
            || ApplicationSymbols.Same(type, _result) || ApplicationSymbols.Same(type, _pagination)
            || ApplicationSymbols.Same(type, _cursorPagination);
    }

    private IEnumerable<ITypeSymbol> Elements(ITypeSymbol type)
    {
        return type switch
        {
            IArrayTypeSymbol array => [array.ElementType],
            IPointerTypeSymbol pointer => [pointer.PointedAtType],
            _ => CollectionElements(type)
        };
    }

    private IEnumerable<ITypeSymbol> CollectionElements(ITypeSymbol type)
    {
        if (ApplicationSymbols.Same(type.OriginalDefinition, _enumerable) && type is INamedTypeSymbol enumerable)
        {
            return [enumerable.TypeArguments[0]];
        }

        return ApplicationSymbols.Contracts(type, _enumerable).Select(contract => contract.TypeArguments[0]);
    }

    private static ITypeSymbol UnwrapNullable(ITypeSymbol type)
    {
        return type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
            ? nullable.TypeArguments[0]
            : type;
    }

    private static IEnumerable<ITypeSymbol> GetPublicState(INamedTypeSymbol model)
    {
        var names = new HashSet<(string Name, ITypeSymbol Type)>();
        var types = model.TypeKind == TypeKind.Interface ? model.AllInterfaces.Prepend(model) : ApplicationSymbols.BaseTypes(model);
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
