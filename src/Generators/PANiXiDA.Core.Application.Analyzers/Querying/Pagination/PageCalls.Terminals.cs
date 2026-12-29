using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private PageState Consume(PageIteration step, PageState state, ref bool found)
    {
        var visited = new HashSet<(int Block, int Offset)>();
        PageState? exit = null;
        var current = step;
        var remaining = step.Limit;
        while (true)
        {
            state = Run(current.Method, current.Factory, state, current);
            if (state.Yielded is not { } item)
            {
                Collect(ref exit, state);
                break;
            }

            var match = Matches(step.Predicate, item.Value);
            var stop = --remaining == 0 || match == true || !visited.Add((item.Block.Ordinal, item.Offset));
            if (stop || match is null)
            {
                var disposed = DisposeIterator(functions[step.Method], state.Copy(), step, item.Block);
                Collect(ref exit, disposed);
            }

            if (stop)
            {
                found = true;
                break;
            }

            current = new PageIteration(step.Method, step.Factory, step.Cursor, (item.Block.Ordinal, item.Offset), PageConsumption.Advance);
        }

        return exit!;
    }

    private bool? Matches(IMethodSymbol? predicate, IOperation? item)
    {
        if (predicate is null)
        {
            return false;
        }

        if (!functions.TryGetValue(predicate, out var body))
        {
            return null;
        }

        var returns = body.Blocks.Where(block => block.FallThroughSuccessor is { Semantics: ControlFlowBranchSemantics.Return })
            .Select(block => block.BranchValue).ToArray();
        if (returns.Length != 1)
        {
            return null;
        }

        var expression = returns[0];
        if (expression is ILiteralOperation { ConstantValue.Value: bool known })
        {
            return known;
        }

        if (expression is IBinaryOperation { LeftOperand: IParameterReferenceOperation, RightOperand: ILiteralOperation } comparison
            && item is ILiteralOperation literal)
        {
            return Compare(comparison.OperatorKind, literal.ConstantValue.Value, comparison.RightOperand.ConstantValue.Value);
        }

        return null;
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
