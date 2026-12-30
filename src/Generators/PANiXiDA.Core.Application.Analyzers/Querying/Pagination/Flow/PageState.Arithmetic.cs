using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private static bool CanThrowArithmeticException(IOperation operation)
    {
        return operation switch
        {
            IBinaryOperation binary => CanOverflow(binary.OperatorKind, binary.Type, binary.IsChecked),
            ICompoundAssignmentOperation compound => CanOverflow(compound.OperatorKind, compound.Type, compound.IsChecked),
            IIncrementOrDecrementOperation increment => increment.IsChecked || increment.Type?.SpecialType == SpecialType.System_Decimal,
            IUnaryOperation { OperatorKind: UnaryOperatorKind.Minus, IsChecked: true } => true,
            IConversionOperation { IsChecked: true } => true,
            _ => false
        };
    }

    private static bool CanOverflow(BinaryOperatorKind kind, ITypeSymbol? type, bool isChecked)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            type = nullable.TypeArguments[0];
        }

        return kind switch
        {
            BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder =>
                type?.SpecialType is not (SpecialType.System_Single or SpecialType.System_Double),
            BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply =>
                isChecked || type?.SpecialType == SpecialType.System_Decimal,
            _ => false
        };
    }
}
