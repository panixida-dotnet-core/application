using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal sealed partial class ReadSideContracts(Compilation compilation, ApplicationSymbols symbols)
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
}
