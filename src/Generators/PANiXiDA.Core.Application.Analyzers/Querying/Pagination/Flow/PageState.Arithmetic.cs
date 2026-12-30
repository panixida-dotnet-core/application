using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private static bool CanThrowArithmeticException(IOperation operation)
    {
        if (operation.Type is not { } type)
        {
            return false;
        }

        return operation switch
        {
            IBinaryOperation binary => CanOverflow(binary.OperatorKind, type, binary.IsChecked),
            ICompoundAssignmentOperation compound => CanOverflow(compound.OperatorKind, type, compound.IsChecked),
            IIncrementOrDecrementOperation increment => CanOverflow(BinaryOperatorKind.Add, type, increment.IsChecked),
            IUnaryOperation { OperatorKind: UnaryOperatorKind.Minus, IsChecked: true } => true,
            IConversionOperation { IsChecked: true } => true,
            _ => false
        };
    }

    private static bool CanOverflow(BinaryOperatorKind kind, ITypeSymbol type, bool isChecked)
    {
        if (type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            type = ((INamedTypeSymbol)type).TypeArguments[0];
        }

        return kind switch
        {
            BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder =>
                type.SpecialType is not (SpecialType.System_Single or SpecialType.System_Double),
            BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply =>
                isChecked || type.SpecialType == SpecialType.System_Decimal,
            _ => false
        };
    }
}
