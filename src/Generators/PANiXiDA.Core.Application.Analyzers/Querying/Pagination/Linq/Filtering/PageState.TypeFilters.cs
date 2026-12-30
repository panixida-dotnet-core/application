using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    internal bool? MatchesType(IOperation? item, ITypeSymbol target)
    {
        while (item is IConversionOperation conversion && PaginationContracts.PreservesRuntimeType(conversion))
        {
            item = conversion.Operand;
        }

        if (item?.ConstantValue is { HasValue: true, Value: null })
        {
            return false;
        }

        if (item?.Type is not { } type)
        {
            return null;
        }

        if (type is INamedTypeSymbol nullable && nullable.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            return contracts.IsRuntimeCompatible(nullable.TypeArguments[0], target) ? null : false;
        }

        if (contracts.IsRuntimeCompatible(type, target))
        {
            return MayBeNull(item, type) ? null : true;
        }

        if (type.TypeKind == TypeKind.Array)
        {
            return contracts.CanNarrowArray(type, target) ? null : false;
        }

        return type.IsSealed ? false : null;
    }

    private static bool MayBeNull(IOperation item, ITypeSymbol type)
    {
        return type.IsReferenceType && type.NullableAnnotation != NullableAnnotation.NotAnnotated
            && item is not (IObjectCreationOperation or IArrayCreationOperation or ILiteralOperation);
    }
}
