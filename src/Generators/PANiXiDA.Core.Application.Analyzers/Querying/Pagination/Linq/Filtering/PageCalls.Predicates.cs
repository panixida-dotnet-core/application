using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

using Positions = System.Collections.Generic.Dictionary<(Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Key), int>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private const int IndexedCallbackParameterCount = 2;

    private bool? ApplyStage(object predicate, IInvocationOperation call, PageState state, ref IOperation? item,
        Positions counts)
    {
        var index = NextIndex(call, predicate, counts);
        if (call.TargetMethod.Name == nameof(Enumerable.SkipWhile))
        {
            if (counts.ContainsKey((call, null)))
            {
                return true;
            }

            var skip = Matches(predicate, call, state, item, index);
            if (skip == false)
            {
                counts[(call, null)] = 1;
            }

            return !skip;
        }

        var expression = Callback(predicate, call, state, item);
        if (call.TargetMethod.Name is nameof(Enumerable.Where) or nameof(Enumerable.TakeWhile))
        {
            return EvaluatePredicate(expression, item, predicate, index);
        }

        if (call.TargetMethod.Name == nameof(Enumerable.Select))
        {
            item = expression;
        }

        return true;
    }

    private static int? NextIndex(IInvocationOperation call, object predicate, Positions counts)
    {
        var callback = call.TargetMethod.OriginalDefinition.Parameters.First(parameter => parameter.Type.TypeKind == TypeKind.Delegate);
        var type = (INamedTypeSymbol)callback.Type;
        if (type.DelegateInvokeMethod!.Parameters.Length != IndexedCallbackParameterCount)
        {
            return null;
        }

        counts.TryGetValue((call, predicate), out var index);
        if (index < 0)
        {
            return null;
        }

        counts[(call, predicate)] = index + 1;
        return index;
    }

    private bool? Matches(object predicate, IInvocationOperation call, PageState state, IOperation? item, int? index = null)
    {
        return EvaluatePredicate(Callback(predicate, call, state, item), item, predicate, index);
    }

    private static bool? EvaluatePredicate(IOperation? expression, IOperation? item, object predicate, int? index)
    {
        if (expression is ILiteralOperation { ConstantValue.Value: bool known })
        {
            return known;
        }

        if (expression is not IBinaryOperation { LeftOperand: IParameterReferenceOperation parameter, RightOperand: ILiteralOperation } comparison)
        {
            return null;
        }

        var function = PageDelegates.InvocationList(predicate).Last().Method.OriginalDefinition;
        if (!SymbolEqualityComparer.Default.Equals(parameter.Parameter.ContainingSymbol, function))
        {
            return null;
        }

        var expected = comparison.RightOperand.ConstantValue.Value;
        if (parameter.Parameter.Ordinal == 1)
        {
            return index.HasValue ? Compare(comparison.OperatorKind, index.Value, expected) : null;
        }

        return item is ILiteralOperation literal ? Compare(comparison.OperatorKind, literal.ConstantValue.Value, expected) : null;
    }

    private static bool? Compare(BinaryOperatorKind kind, object? value, object? expected)
    {
        return kind switch
        {
            BinaryOperatorKind.Equals => Equals(value, expected),
            BinaryOperatorKind.NotEquals => !Equals(value, expected),
            _ => null
        };
    }
}
